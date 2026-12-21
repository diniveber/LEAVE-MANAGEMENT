import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';

import { EmployeeService } from './employee.service';
import { LeaveRequestService } from './leave-request.service';
import { countDays, dateRangeValidator, extractErrorMessage } from './leave-request-form.utils';
import { Employee, LeaveRequest, LeaveStatus, LeaveType } from '../models/leave-request.model';

const TYPE_LABELS: Record<LeaveType, string> = {
  [LeaveType.Vacation]: 'Vacation',
  [LeaveType.Sick]: 'Sick',
  [LeaveType.Unpaid]: 'Unpaid'
};

const STATUS_LABELS: Record<LeaveStatus, string> = {
  [LeaveStatus.Pending]: 'Pending',
  [LeaveStatus.Approved]: 'Approved',
  [LeaveStatus.Rejected]: 'Rejected'
};

const SUCCESS_MESSAGE_MS = 3000;

@Component({
  selector: 'app-leave-requests',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule],
  templateUrl: './leave-requests.component.html',
  styleUrls: ['./leave-requests.component.css']
})
export class LeaveRequestsComponent implements OnInit {
  private readonly service = inject(LeaveRequestService);
  private readonly employeeService = inject(EmployeeService);
  private readonly destroyRef = inject(DestroyRef);

  readonly requests = signal<LeaveRequest[]>([]);
  readonly loading = signal(false);
  readonly employees = signal<Employee[]>([]);
  readonly submitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly employeesError = signal<string | null>(null);

  // Per-row approve state, keyed by request id.
  readonly approvingIds = signal<ReadonlySet<number>>(new Set());
  readonly rowErrors = signal<Record<number, string>>({});
  // Rows the server says were already handled (409); they can't be approved from this view any more.
  readonly staleIds = signal<ReadonlySet<number>>(new Set());
  readonly successMessage = signal<string | null>(null);
  private successTimer: ReturnType<typeof setTimeout> | undefined;

  readonly leaveTypes = Object.values(LeaveType)
    .filter((v): v is LeaveType => typeof v === 'number')
    .map((value) => ({ value, label: TYPE_LABELS[value] }));

  readonly form = new FormGroup(
    {
      employeeId: new FormControl<number | null>(null, Validators.required),
      type: new FormControl<LeaveType | null>(null, Validators.required),
      startDate: new FormControl<string>('', { nonNullable: true, validators: Validators.required }),
      endDate: new FormControl<string>('', { nonNullable: true, validators: Validators.required })
    },
    { validators: dateRangeValidator }
  );

  // Exposed so the template can compare against the enum instead of a magic number.
  protected readonly LeaveStatus = LeaveStatus;

  constructor() {
    this.destroyRef.onDestroy(() => clearTimeout(this.successTimer));
  }

  ngOnInit(): void {
    this.load();
    this.loadEmployees();
  }

  private loadEmployees(): void {
    this.employeeService
      .getAll()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => this.employees.set(data),
        error: (err) => this.employeesError.set(extractErrorMessage(err))
      });
  }

  // Number of calendar days the form currently covers, or null while the dates are incomplete / out of order.
  get days(): number | null {
    const { startDate, endDate } = this.form.getRawValue();
    return countDays(startDate, endDate);
  }

  // Show a field's error only after the user has interacted with it.
  showError(name: 'employeeId' | 'type' | 'startDate' | 'endDate', error: string): boolean {
    const c = this.form.controls[name];
    return c.touched && c.hasError(error);
  }

  get showRangeError(): boolean {
    const { startDate, endDate } = this.form.controls;
    return this.form.hasError('dateRange') && (startDate.touched || endDate.touched);
  }

  submit(): void {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const { employeeId, type, startDate, endDate } = this.form.getRawValue();
    this.submitting.set(true);
    this.submitError.set(null);

    this.service
      .create({ employeeId: employeeId!, type: type!, startDate, endDate })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe({
        next: (created) => {
          // Keep the list's StartDate-descending order (as the API returns it) without a reload.
          this.requests.update((list) => {
            const next = [...list, created];
            return next.sort((a, b) => b.startDate.localeCompare(a.startDate));
          });
          this.form.reset();
        },
        error: (err) => this.submitError.set(extractErrorMessage(err))
      });
  }

  load(): void {
    // A fresh list supersedes any per-row error / stale marker.
    this.rowErrors.set({});
    this.staleIds.set(new Set());
    this.loading.set(true);
    this.service
      .getAll()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((data) => {
        this.requests.set(data);
        this.loading.set(false);
      });
  }

  approve(id: number): void {
    if (this.approvingIds().has(id)) return;

    this.setApproving(id, true);
    this.clearRowError(id);

    this.service
      .approve(id)
      .pipe(
        finalize(() => this.setApproving(id, false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe({
        next: (updated) => {
          // Patch only this row. The approve response is the full DTO; keep the existing
          // employee in case a response ever omits it.
          this.requests.update((list) => list.map((r) => (r.id === id ? { ...r, ...updated } : r)));
          this.showSuccess(`Request #${id} approved.`);
        },
        error: (err) => {
          this.rowErrors.update((errors) => ({ ...errors, [id]: extractErrorMessage(err) }));
          // 409: someone else already handled it, so what we show for this row is out of date.
          if (err instanceof HttpErrorResponse && err.status === 409) {
            this.staleIds.update((ids) => new Set(ids).add(id));
          }
        }
      });
  }

  private setApproving(id: number, on: boolean): void {
    this.approvingIds.update((ids) => {
      const next = new Set(ids);
      if (on) next.add(id);
      else next.delete(id);
      return next;
    });
  }

  private clearRowError(id: number): void {
    this.rowErrors.update(({ [id]: _removed, ...rest }) => rest);
  }

  private showSuccess(message: string): void {
    clearTimeout(this.successTimer);
    this.successMessage.set(message);
    this.successTimer = setTimeout(() => this.successMessage.set(null), SUCCESS_MESSAGE_MS);
  }

  typeLabel(type: LeaveType): string {
    return TYPE_LABELS[type];
  }

  statusLabel(status: LeaveStatus): string {
    return STATUS_LABELS[status];
  }
}
