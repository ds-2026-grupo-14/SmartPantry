namespace SmartPantry.RateLimiting;

public static class ExternalCatalogRateLimitConsts
{
    public const string PolicyName = "ExternalCatalogPolicy";
    public const string EndpointPrefix = "/api/app/external-product-catalog";
    public const string SearchPathSegment = "/search";
    public const string RateLimitExceededErrorCode = "SmartPantry:ExternalCatalog:RateLimitExceeded";

    public const int DefaultBarcodePermitLimit = 30;
    public const int DefaultTextSearchPermitLimit = 10;
    public const int DefaultWindowSeconds = 60;
}
