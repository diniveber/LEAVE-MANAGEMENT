import { HttpErrorResponse } from '@angular/common/http';
import { AbstractControl, ValidationErrors } from '@angular/forms';

const MS_PER_DAY = 24 * 60 * 60 * 1000;

// Parses the 'yyyy-MM-dd' value of <input type="date"> to a UTC timestamp.
// UTC keeps the day arithmetic immune to DST changes.
function parseDate(value: string | null | undefined): number | null {
  if (!value) return null;
  const [y, m, d] = value.split('-').map(Number);
  if (!y || !m || !d) return null;
  return Date.UTC(y, m - 1, d);
}

// Inclusive number of calendar days, same rule as the backend. Null until both dates are valid and ordered.
export function countDays(start: string | null | undefined, end: string | null | undefined): number | null {
  const s = parseDate(start);
  const e = parseDate(end);
  if (s === null || e === null || e < s) return null;
  return Math.round((e - s) / MS_PER_DAY) + 1;
}

// Cross-field validator for a group with startDate / endDate controls.
export function dateRangeValidator(group: AbstractControl): ValidationErrors | null {
  const s = parseDate(group.get('startDate')?.value);
  const e = parseDate(group.get('endDate')?.value);
  return s !== null && e !== null && s > e ? { dateRange: true } : null;
}

// Pulls a human-readable message out of a failed HTTP call.
// Handles ProblemDetails (detail / title), ValidationProblemDetails (errors),
// and the plain string the API currently returns for BadRequest / NotFound.
export function extractErrorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Cannot reach the server. Please try again.';

    const body = err.error;
    if (typeof body === 'string' && body.trim()) return body;

    if (body && typeof body === 'object') {
      if (body.errors && typeof body.errors === 'object') {
        const messages = (Object.values(body.errors) as unknown[]).flat().filter((m) => typeof m === 'string');
        if (messages.length) return messages.join(' ');
      }
      if (typeof body.detail === 'string' && body.detail) return body.detail;
      if (typeof body.title === 'string' && body.title) return body.title;
    }
  }
  return 'Something went wrong. Please try again.';
}
