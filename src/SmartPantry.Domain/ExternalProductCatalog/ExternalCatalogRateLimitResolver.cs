using System;

namespace SmartPantry.ExternalProductCatalog;

public readonly record struct ExternalCatalogRateLimitDecision(
    bool IsRateLimited,
    string PartitionKey,
    int PermitLimit,
    int WindowSeconds);

public static class ExternalCatalogRateLimitResolver
{
    public static ExternalCatalogRateLimitDecision Resolve(
        string? requestPath,
        string? userId,
        string? remoteIp,
        int barcodePermitLimit = ExternalCatalogRateLimitConsts.DefaultBarcodePermitLimit,
        int textSearchPermitLimit = ExternalCatalogRateLimitConsts.DefaultTextSearchPermitLimit,
        int windowSeconds = ExternalCatalogRateLimitConsts.DefaultWindowSeconds)
    {
        if (string.IsNullOrWhiteSpace(requestPath) || !IsExternalCatalogPath(requestPath))
        {
            return new ExternalCatalogRateLimitDecision(false, "unlimited", 0, 0);
        }

        var normalizedWindow = Math.Max(1, windowSeconds);
        var isTextSearch = requestPath.Contains(
            ExternalCatalogRateLimitConsts.SearchPathSegment,
            StringComparison.OrdinalIgnoreCase);

        var bucket = isTextSearch ? "text-search" : "barcode";
        var permitLimit = Math.Max(1, isTextSearch ? textSearchPermitLimit : barcodePermitLimit);
        var identity = !string.IsNullOrWhiteSpace(userId)
            ? userId.Trim()
            : (!string.IsNullOrWhiteSpace(remoteIp) ? remoteIp.Trim() : "anonymous");

        return new ExternalCatalogRateLimitDecision(
            true,
            $"{identity}:{bucket}",
            permitLimit,
            normalizedWindow);
    }

    private static bool IsExternalCatalogPath(string requestPath)
    {
        var prefix = ExternalCatalogRateLimitConsts.EndpointPrefix;
        if (!requestPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return requestPath.Length == prefix.Length || requestPath[prefix.Length] == '/';
    }
}
