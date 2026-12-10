
export interface GetIntegrationMetricsInput {
  fromUtc?: string | null;
  toUtc?: string | null;
}

export interface IntegrationMetricsSummaryDto {
  fromUtc?: string;
  toUtc?: string;
  totalCalls?: number;
  successfulCalls?: number;
  notFoundCalls?: number;
  rateLimitedCalls?: number;
  serviceUnavailableCalls?: number;
  averageDurationMs?: number;
  maxDurationMs?: number;
  byOperation?: OperationMetricSummaryDto[];
}

export interface OperationMetricSummaryDto {
  operationType?: string;
  totalCalls?: number;
  errorRatePercent?: number;
  averageDurationMs?: number;
}
