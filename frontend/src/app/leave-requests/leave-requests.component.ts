import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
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
    this.loading.set(true);
    this.service
      .getAll()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((data) => {
        this.requests.set(data);
        this.loading.set(false);
      });
  }

  // Wired up by the candidate as part of the assignment.
  approve(id: number): void {
    // TODO (candidate): call POST /api/leave-requests/{id}/approve
    // and handle loading / error / success without a generic alert.
    this.service
      .approve(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.load();
      });
  }

  typeLabel(type: LeaveType): string {
    return TYPE_LABELS[type];
  }

  statusLabel(status: LeaveStatus): string {
    return STATUS_LABELS[status];
  }
}
