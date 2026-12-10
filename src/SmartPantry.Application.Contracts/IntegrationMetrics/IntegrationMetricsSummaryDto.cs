using System;
using System.Collections.Generic;

namespace SmartPantry.IntegrationMetrics;

public class IntegrationMetricsSummaryDto
{
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }
    public int TotalCalls { get; set; }
    public int SuccessfulCalls { get; set; }
    public int NotFoundCalls { get; set; }
    public int RateLimitedCalls { get; set; }
    public int ServiceUnavailableCalls { get; set; }
    public double AverageDurationMs { get; set; }
    public int MaxDurationMs { get; set; }
    public List<OperationMetricSummaryDto> ByOperation { get; set; } = new();
}
