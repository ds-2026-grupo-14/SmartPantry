using System;

namespace SmartPantry.IntegrationMetrics;

public class GetIntegrationMetricsInput
{
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
}
