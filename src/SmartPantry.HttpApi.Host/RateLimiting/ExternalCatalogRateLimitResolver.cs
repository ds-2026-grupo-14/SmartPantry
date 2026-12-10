using System;

namespace SmartPantry.RateLimiting;

public readonly record struct ExternalCatalogRateLimitDecision(
    bool IsRateLimited,
    string PartitionKey,
    int PermitLimit,
    int WindowSeconds,
    string GlobalPartitionKey = "unlimited",
    int GlobalPermitLimit = 0,
    int SegmentsPerWindow = ExternalCatalogRateLimitOptions.DefaultSegmentsPerWindow);

public static class ExternalCatalogRateLimitResolver
{
    public static ExternalCatalogRateLimitDecision Resolve(
        string? requestPath,
        string? userId,
        string? remoteIp,
        int barcodePermitLimit = ExternalCatalogRateLimitConsts.DefaultBarcodePermitLimit,
        int textSearchPermitLimit = ExternalCatalogRateLimitConsts.DefaultTextSearchPermitLimit,
        int windowSeconds = ExternalCatalogRateLimitConsts.DefaultWindowSeconds,
        int globalBarcodePermitLimit = ExternalCatalogRateLimitOptions.DefaultGlobalBarcodePermitLimit,
        int globalTextSearchPermitLimit = ExternalCatalogRateLimitOptions.DefaultGlobalTextSearchPermitLimit,
        int segmentsPerWindow = ExternalCatalogRateLimitOptions.DefaultSegmentsPerWindow)
    {
        if (string.IsNullOrWhiteSpace(requestPath) || !IsExternalCatalogPath(requestPath))
        {
            return new ExternalCatalogRateLimitDecision(false, "unlimited", 0, 0);
        }

        var normalizedWindow = Math.Max(1, windowSeconds);
        var normalizedSegments = Math.Clamp(segmentsPerWindow, 1, 60);
        var isTextSearch = requestPath.Contains(
            ExternalCatalogRateLimitConsts.SearchPathSegment,
            StringComparison.OrdinalIgnoreCase);

        var bucket = isTextSearch ? "text-search" : "barcode";
        var permitLimit = Math.Max(1, isTextSearch ? textSearchPermitLimit : barcodePermitLimit);
        var globalPermitLimit = Math.Max(1, isTextSearch ? globalTextSearchPermitLimit : globalBarcodePermitLimit);
        var identity = !string.IsNullOrWhiteSpace(userId)
            ? userId.Trim()
            : (!string.IsNullOrWhiteSpace(remoteIp) ? remoteIp.Trim() : "anonymous");

        return new ExternalCatalogRateLimitDecision(
            true,
            $"{identity}:{bucket}",
            permitLimit,
            normalizedWindow,
            $"global:{bucket}",
            globalPermitLimit,
            normalizedSegments);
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
