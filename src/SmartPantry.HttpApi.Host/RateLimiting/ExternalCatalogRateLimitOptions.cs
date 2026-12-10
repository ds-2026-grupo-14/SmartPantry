namespace SmartPantry.RateLimiting;

public class ExternalCatalogRateLimitOptions
{
    public const string SectionName = "RateLimiting:ExternalCatalog";

    public const int DefaultGlobalBarcodePermitLimit = 100;
    public const int DefaultGlobalTextSearchPermitLimit = 10;
    public const int DefaultSegmentsPerWindow = 4;

    public int BarcodePermitLimit { get; set; } = ExternalCatalogRateLimitConsts.DefaultBarcodePermitLimit;
    public int TextSearchPermitLimit { get; set; } = ExternalCatalogRateLimitConsts.DefaultTextSearchPermitLimit;
    public int GlobalBarcodePermitLimit { get; set; } = DefaultGlobalBarcodePermitLimit;
    public int GlobalTextSearchPermitLimit { get; set; } = DefaultGlobalTextSearchPermitLimit;
    public int WindowSeconds { get; set; } = ExternalCatalogRateLimitConsts.DefaultWindowSeconds;
    public int SegmentsPerWindow { get; set; } = DefaultSegmentsPerWindow;
}
