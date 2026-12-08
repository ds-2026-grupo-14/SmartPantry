using System;
using System.Globalization;
using System.Security.Claims;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using SmartPantry.Localization;
using Volo.Abp.Security.Claims;

namespace SmartPantry.RateLimiting;

public static class ExternalCatalogRateLimitPolicy
{
    public static RateLimitPartition<string> ResolvePartition(
        HttpContext httpContext,
        ExternalCatalogRateLimitOptions options)
    {
        var decision = ResolveDecision(httpContext, options);
        if (!decision.IsRateLimited)
        {
            return RateLimitPartition.GetNoLimiter(decision.PartitionKey);
        }

        return RateLimitPartition.GetSlidingWindowLimiter(
            decision.PartitionKey,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = decision.PermitLimit,
                Window = TimeSpan.FromSeconds(decision.WindowSeconds),
                SegmentsPerWindow = decision.SegmentsPerWindow,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    public static PartitionedRateLimiter<HttpContext> CreateGlobalExternalCatalogLimiter(
        ExternalCatalogRateLimitOptions options)
    {
        return PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            var decision = ResolveDecision(httpContext, options);
            if (!decision.IsRateLimited)
            {
                return RateLimitPartition.GetNoLimiter(decision.GlobalPartitionKey);
            }

            return RateLimitPartition.GetSlidingWindowLimiter(
                decision.GlobalPartitionKey,
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = decision.GlobalPermitLimit,
                    Window = TimeSpan.FromSeconds(decision.WindowSeconds),
                    SegmentsPerWindow = decision.SegmentsPerWindow,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }

    private static ExternalCatalogRateLimitDecision ResolveDecision(
        HttpContext httpContext,
        ExternalCatalogRateLimitOptions options)
    {
        var userId = httpContext.User.FindFirst(AbpClaimTypes.UserId)?.Value
            ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();

        return ExternalCatalogRateLimitResolver.Resolve(
            httpContext.Request.Path.Value,
            userId,
            remoteIp,
            options.BarcodePermitLimit,
            options.TextSearchPermitLimit,
            options.WindowSeconds,
            options.GlobalBarcodePermitLimit,
            options.GlobalTextSearchPermitLimit,
            options.SegmentsPerWindow);
    }

    public static async ValueTask WriteRejectedResponseAsync(
        OnRejectedContext context,
        CancellationToken cancellationToken)
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/json";

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds).ToString("0", CultureInfo.InvariantCulture);
        }

        var localizer = context.HttpContext.RequestServices?.GetService<IStringLocalizer<SmartPantryResource>>();
        var localizedMessage = localizer?[ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode];
        var message = localizedMessage != null && !localizedMessage.ResourceNotFound
            ? localizedMessage.Value
            : "External catalog rate limit exceeded. Please try again in a few seconds.";

        var logger = context.HttpContext.RequestServices?.GetService<ILogger<ExternalCatalogRateLimitOptions>>();
        logger?.LogWarning(
            "Rate limit exceeded (429) for path {Path}.",
            context.HttpContext.Request.Path.Value);

        await context.HttpContext.Response.WriteAsJsonAsync(
            new
            {
                error = new
                {
                    code = ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode,
                    message
                }
            },
            cancellationToken);
    }
}
