namespace SmartPantry.IntegrationMetrics;

public class OperationMetricSummaryDto
{
    public string OperationType { get; set; } = string.Empty;
    public int TotalCalls { get; set; }
    public double ErrorRatePercent { get; set; }
    public double AverageDurationMs { get; set; }
}
