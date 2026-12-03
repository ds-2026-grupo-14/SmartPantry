using SmartPantry.ExternalProductCatalog;

namespace SmartPantry.RateLimiting;

public class ExternalCatalogRateLimitOptions
{
    public const string SectionName = "RateLimiting:ExternalCatalog";

    public int BarcodePermitLimit { get; set; } = ExternalCatalogRateLimitConsts.DefaultBarcodePermitLimit;
    public int TextSearchPermitLimit { get; set; } = ExternalCatalogRateLimitConsts.DefaultTextSearchPermitLimit;
    public int WindowSeconds { get; set; } = ExternalCatalogRateLimitConsts.DefaultWindowSeconds;
}
