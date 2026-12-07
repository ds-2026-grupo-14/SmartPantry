import { Pipe, PipeTransform } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LocalizationPipe } from '@abp/ng.core';
import { Subject, of, throwError } from 'rxjs';
import {
  IntegrationMetricsService,
  IntegrationMetricsSummaryDto,
} from '../../proxy/integration-metrics';
import { IntegrationMetricsComponent } from './integration-metrics.component';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined): string {
    return key ?? '';
  }
}

describe('IntegrationMetricsComponent', () => {
  let fixture: ComponentFixture<IntegrationMetricsComponent>;
  let component: IntegrationMetricsComponent;
  let metricsServiceMock: {
    getSummary: ReturnType<typeof vi.fn>;
  };
  let summarySubject: Subject<IntegrationMetricsSummaryDto>;

  const sampleSummary: IntegrationMetricsSummaryDto = {
    fromUtc: '2026-11-26T00:00:00Z',
    toUtc: '2026-12-03T23:59:59Z',
    totalCalls: 184,
    successfulCalls: 169,
    notFoundCalls: 21,
    rateLimitedCalls: 3,
    serviceUnavailableCalls: 12,
    averageDurationMs: 412.6,
    maxDurationMs: 4890,
    byOperation: [
      {
        operationType: 'BarcodeLookup',
        totalCalls: 74,
        errorRatePercent: 5.4,
        averageDurationMs: 318.2,
      },
      {
        operationType: 'TextSearch',
        totalCalls: 110,
        errorRatePercent: 10.0,
        averageDurationMs: 476.1,
      },
    ],
  };

  beforeEach(async () => {
    summarySubject = new Subject<IntegrationMetricsSummaryDto>();
    metricsServiceMock = {
      getSummary: vi.fn().mockImplementation(() => summarySubject.asObservable()),
    };

    await TestBed.configureTestingModule({
      imports: [IntegrationMetricsComponent],
      providers: [{ provide: IntegrationMetricsService, useValue: metricsServiceMock }],
    })
      .overrideComponent(IntegrationMetricsComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(IntegrationMetricsComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should show loading state initially while metrics request is pending', () => {
    expect(component.viewStatus()).toBe('loading');
    expect(metricsServiceMock.getSummary).toHaveBeenCalledTimes(1);
    const loadingText = fixture.nativeElement.textContent as string;
    expect(loadingText).toContain('::Metrics:Loading');
  });

  it('should render KPI cards and operation breakdown when metrics are returned', () => {
    summarySubject.next(sampleSummary);
    summarySubject.complete();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[data-testid="kpi-total-calls"]')?.textContent?.trim()).toBe('184');
    expect(root.querySelector('[data-testid="kpi-successful-calls"]')?.textContent?.trim()).toBe('169');
    expect(root.querySelector('[data-testid="kpi-not-found-calls"]')?.textContent).toContain('21');
    expect(root.querySelector('[data-testid="kpi-rate-limited-calls"]')?.textContent?.trim()).toBe('3');
    expect(root.querySelector('[data-testid="kpi-unavailable-calls"]')?.textContent?.trim()).toBe('12');
    expect(root.querySelector('[data-testid="kpi-avg-latency"]')?.textContent).toContain('412.6');
    expect(root.querySelector('[data-testid="kpi-max-latency"]')?.textContent).toContain('4890');

    const rows = root.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('::Metrics:Operation:BarcodeLookup');
    expect(rows[1].textContent).toContain('::Metrics:Operation:TextSearch');
  });

  it('should render empty state when totalCalls is zero', () => {
    summarySubject.next({
      fromUtc: '2026-11-26T00:00:00Z',
      toUtc: '2026-12-03T23:59:59Z',
      totalCalls: 0,
      successfulCalls: 0,
      notFoundCalls: 0,
      rateLimitedCalls: 0,
      serviceUnavailableCalls: 0,
      averageDurationMs: 0,
      maxDurationMs: 0,
      byOperation: [],
    });
    summarySubject.complete();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('empty');
    expect(fixture.nativeElement.textContent).toContain('::Metrics:EmptyState');
  });

  it('should show error state on failure and recover when retry() is called', () => {
    metricsServiceMock.getSummary.mockReturnValueOnce(throwError(() => new Error('HTTP 500')));

    component.selectPreset('24h');
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(fixture.nativeElement.textContent).toContain('::Metrics:ErrorState');

    metricsServiceMock.getSummary.mockReturnValueOnce(of(sampleSummary));
    component.retry();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.summary()?.totalCalls).toBe(184);
  });

  it('should reload metrics when changing preset or applying custom date range', () => {
    metricsServiceMock.getSummary.mockReturnValue(of(sampleSummary));

    component.selectPreset('30d');
    expect(component.activePreset()).toBe('30d');
    expect(metricsServiceMock.getSummary).toHaveBeenCalledTimes(2);

    component.filterForm.setValue({
      fromDate: '2026-11-01',
      toDate: '2026-11-30',
    });
    component.applyCustomRange();

    expect(component.activePreset()).toBe('custom');
    expect(metricsServiceMock.getSummary).toHaveBeenCalledTimes(3);
  });

  it('should block submission and not call backend when fromDate is after toDate', () => {
    metricsServiceMock.getSummary.mockClear();

    component.filterForm.setValue({
      fromDate: '2026-12-10',
      toDate: '2026-12-01',
    });
    fixture.detectChanges();

    expect(component.filterForm.invalid).toBe(true);
    expect(component.filterForm.hasError('invalidDateRange')).toBe(true);

    component.applyCustomRange();
    expect(metricsServiceMock.getSummary).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('::Metrics:Validation:InvalidRange');
  });

  it('should recalculate preset window when refresh() is called in preset mode', () => {
    vi.useFakeTimers();
    try {
      metricsServiceMock.getSummary.mockReturnValue(of(sampleSummary));
      metricsServiceMock.getSummary.mockClear();

      vi.setSystemTime(new Date('2026-12-07T12:00:00.000Z'));
      component.selectPreset('24h');
      const firstInput = metricsServiceMock.getSummary.mock.calls[0][0] as {
        fromUtc?: string;
        toUtc?: string;
      };

      vi.setSystemTime(new Date('2026-12-07T12:05:00.000Z'));
      component.refresh();
      const secondInput = metricsServiceMock.getSummary.mock.calls[1][0] as {
        fromUtc?: string;
        toUtc?: string;
      };

      expect(component.activePreset()).toBe('24h');
      expect(firstInput.toUtc).toBe('2026-12-07T12:00:00.000Z');
      expect(secondInput.toUtc).toBe('2026-12-07T12:05:00.000Z');
      expect(secondInput.fromUtc).toBe('2026-12-06T12:05:00.000Z');
    } finally {
      vi.useRealTimers();
    }
  });

  it('should reuse lastQuery when refresh() is called in custom range mode', () => {
    vi.useFakeTimers();
    try {
      metricsServiceMock.getSummary.mockReturnValue(of(sampleSummary));
      metricsServiceMock.getSummary.mockClear();

      vi.setSystemTime(new Date('2026-12-07T12:00:00.000Z'));
      component.filterForm.setValue({
        fromDate: '2026-11-01',
        toDate: '2026-11-30',
      });
      component.applyCustomRange();
      const customInput = metricsServiceMock.getSummary.mock.calls[0][0];

      vi.setSystemTime(new Date('2026-12-07T12:15:00.000Z'));
      component.refresh();
      const refreshedInput = metricsServiceMock.getSummary.mock.calls[1][0];

      expect(component.activePreset()).toBe('custom');
      expect(refreshedInput).toEqual(customInput);
    } finally {
      vi.useRealTimers();
    }
  });
});
