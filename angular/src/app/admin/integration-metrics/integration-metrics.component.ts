import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
} from '@angular/forms';
import { LocalizationPipe } from '@abp/ng.core';
import { Subject, catchError, of, switchMap, tap } from 'rxjs';
import {
  GetIntegrationMetricsInput,
  IntegrationMetricsService,
  IntegrationMetricsSummaryDto,
} from '../../proxy/integration-metrics';

export type MetricsViewStatus = 'loading' | 'error' | 'empty' | 'results';
export type DateRangePreset = '24h' | '7d' | '30d' | 'custom';

const MIN_YEAR = 1900;
const MAX_YEAR = 2100;

function isValidCalendarDateString(value: string): boolean {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) {
    return false;
  }

  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const parsed = new Date(year, month - 1, day);
  return (
    year >= MIN_YEAR &&
    year <= MAX_YEAR &&
    parsed.getFullYear() === year &&
    parsed.getMonth() === month - 1 &&
    parsed.getDate() === day
  );
}

export function dateRangeValidator(group: AbstractControl): ValidationErrors | null {
  const from = group.get('fromDate')?.value as string | null | undefined;
  const to = group.get('toDate')?.value as string | null | undefined;
  if ((from && !isValidCalendarDateString(from)) || (to && !isValidCalendarDateString(to))) {
    return { invalidDateRange: true };
  }
  if (from && to && from > to) {
    return { invalidDateRange: true };
  }
  return null;
}

function formatDateInput(date: Date): string {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

@Component({
  selector: 'app-integration-metrics',
  templateUrl: './integration-metrics.component.html',
  styleUrl: './integration-metrics.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, LocalizationPipe, DatePipe, DecimalPipe],
})
export class IntegrationMetricsComponent {
  private readonly metricsService = inject(IntegrationMetricsService);
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadTrigger$ = new Subject<GetIntegrationMetricsInput>();

  viewStatus = signal<MetricsViewStatus>('loading');
  summary = signal<IntegrationMetricsSummaryDto | null>(null);
  activePreset = signal<DateRangePreset>('7d');

  readonly filterForm = this.fb.group(
    {
      fromDate: [''],
      toDate: [''],
    },
    { validators: [dateRangeValidator] },
  );

  private lastQuery: GetIntegrationMetricsInput = {};

  constructor() {
    this.loadTrigger$
      .pipe(
        tap(() => this.viewStatus.set('loading')),
        switchMap(input =>
          this.metricsService.getSummary(input, { skipHandleError: true }).pipe(
            tap(result => {
              this.summary.set(result);
              this.viewStatus.set((result.totalCalls ?? 0) > 0 ? 'results' : 'empty');
            }),
            catchError(() => {
              this.viewStatus.set('error');
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.selectPreset('7d');
  }

  selectPreset(preset: Exclude<DateRangePreset, 'custom'>): void {
    this.activePreset.set(preset);

    const now = new Date();
    const from = new Date(now);
    if (preset === '24h') {
      from.setHours(from.getHours() - 24);
    } else if (preset === '7d') {
      from.setDate(from.getDate() - 7);
    } else {
      from.setDate(from.getDate() - 30);
    }

    this.filterForm.patchValue(
      {
        fromDate: formatDateInput(from),
        toDate: formatDateInput(now),
      },
      { emitEvent: false },
    );

    this.triggerLoad({
      fromUtc: from.toISOString(),
      toUtc: now.toISOString(),
    });
  }

  applyCustomRange(): void {
    if (this.filterForm.invalid) {
      this.filterForm.markAllAsTouched();
      return;
    }

    const fromValue = this.filterForm.controls.fromDate.value;
    const toValue = this.filterForm.controls.toDate.value;

    const fromDate = fromValue ? new Date(`${fromValue}T00:00:00`) : null;
    const toDate = toValue ? new Date(`${toValue}T23:59:59.999`) : null;
    if (
      (fromDate && Number.isNaN(fromDate.getTime())) ||
      (toDate && Number.isNaN(toDate.getTime()))
    ) {
      return;
    }

    const fromUtc = fromDate ? fromDate.toISOString() : null;
    const toUtc = toDate ? toDate.toISOString() : null;

    this.activePreset.set('custom');
    this.triggerLoad({ fromUtc, toUtc });
  }

  refresh(): void {
    const preset = this.activePreset();
    if (preset !== 'custom') {
      this.selectPreset(preset);
      return;
    }

    this.triggerLoad(this.lastQuery);
  }

  retry(): void {
    this.refresh();
  }

  operationLabelKey(operationType: string | undefined): string {
    if (operationType === 'BarcodeLookup') {
      return '::Metrics:Operation:BarcodeLookup';
    }
    if (operationType === 'TextSearch') {
      return '::Metrics:Operation:TextSearch';
    }
    return operationType ?? '';
  }

  errorRateBadgeClass(errorRatePercent: number | undefined): string {
    const rate = errorRatePercent ?? 0;
    if (rate === 0) {
      return 'bg-success';
    }
    if (rate <= 10) {
      return 'bg-warning text-dark';
    }
    return 'bg-danger';
  }

  private triggerLoad(input: GetIntegrationMetricsInput): void {
    this.lastQuery = input;
    this.loadTrigger$.next(input);
  }
}
