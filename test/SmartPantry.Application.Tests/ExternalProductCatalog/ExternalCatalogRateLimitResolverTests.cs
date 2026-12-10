using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using NSubstitute;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Localization;
using Xunit;

namespace SmartPantry.RateLimiting;

public class ExternalCatalogRateLimitResolverTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/api/app/pantry")]
    [InlineData("/api/app/integration-metrics/summary")]
    [InlineData("/api/app/external-product-catalog-other")]
    public void Should_Not_Rate_Limit_Non_External_Catalog_Paths(string? path)
    {
        var decision = ExternalCatalogRateLimitResolver.Resolve(path, "user-1", "127.0.0.1");

        decision.IsRateLimited.ShouldBeFalse();
        decision.PartitionKey.ShouldBe("unlimited");
    }

    [Fact]
    public void Should_Apply_Barcode_Limit_Partitioned_By_User()
    {
        var decision = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/by-barcode",
            "user-123",
            "127.0.0.1");

        decision.IsRateLimited.ShouldBeTrue();
        decision.PartitionKey.ShouldBe("user-123:barcode");
        decision.PermitLimit.ShouldBe(ExternalCatalogRateLimitConsts.DefaultBarcodePermitLimit);
        decision.WindowSeconds.ShouldBe(ExternalCatalogRateLimitConsts.DefaultWindowSeconds);
    }

    [Fact]
    public void Should_Apply_TextSearch_Limit_Partitioned_By_User()
    {
        var decision = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/search",
            "user-123",
            "127.0.0.1");

        decision.IsRateLimited.ShouldBeTrue();
        decision.PartitionKey.ShouldBe("user-123:text-search");
        decision.PermitLimit.ShouldBe(ExternalCatalogRateLimitConsts.DefaultTextSearchPermitLimit);
        decision.WindowSeconds.ShouldBe(ExternalCatalogRateLimitConsts.DefaultWindowSeconds);
    }

    [Fact]
    public void Should_Isolate_Partitions_Between_Different_Users()
    {
        var userADecision = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/by-barcode",
            "user-a",
            "10.0.0.1");

        var userBDecision = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/by-barcode",
            "user-b",
            "10.0.0.1");

        userADecision.PartitionKey.ShouldNotBe(userBDecision.PartitionKey);
    }

    [Fact]
    public void Should_Fallback_To_Ip_Or_Anonymous_When_User_Is_Missing()
    {
        var withIp = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/by-barcode",
            userId: null,
            remoteIp: "192.168.1.50");

        var anonymous = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/by-barcode",
            userId: null,
            remoteIp: null);

        withIp.PartitionKey.ShouldBe("192.168.1.50:barcode");
        anonymous.PartitionKey.ShouldBe("anonymous:barcode");
    }

    [Fact]
    public void Should_Clamp_Non_Positive_Limits_And_Window_To_One()
    {
        var decision = ExternalCatalogRateLimitResolver.Resolve(
            "/api/app/external-product-catalog/search",
            userId: "user-1",
            remoteIp: null,
            barcodePermitLimit: 0,
            textSearchPermitLimit: -5,
            windowSeconds: 0);

        decision.PermitLimit.ShouldBe(1);
        decision.WindowSeconds.ShouldBe(1);
    }

    [Fact]
    public void Should_Decorate_ExternalProductCatalogController_With_ExternalCatalogPolicy()
    {
        var attr = typeof(ExternalProductCatalogController).GetCustomAttribute<EnableRateLimitingAttribute>();

        attr.ShouldNotBeNull();
        attr.PolicyName.ShouldBe(ExternalCatalogRateLimitConsts.PolicyName);
    }

    [Fact]
    public async Task Should_Write_Localized_429_Response_With_Invariant_RetryAfter_Header()
    {
        var localizer = Substitute.For<IStringLocalizer<SmartPantryResource>>();
        localizer[ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode].Returns(
            new LocalizedString(
                ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode,
                "Rate limit exceeded localized message",
                resourceNotFound: false));

        var services = new ServiceCollection();
        services.AddSingleton(localizer);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider()
        };
        httpContext.Request.Path = "/api/app/external-product-catalog/by-barcode";
        await using var responseStream = new MemoryStream();
        httpContext.Response.Body = responseStream;

        var lease = new FakeRejectedLease(TimeSpan.FromSeconds(42.2));
        var rejectedContext = new OnRejectedContext
        {
            HttpContext = httpContext,
            Lease = lease
        };

        await ExternalCatalogRateLimitPolicy.WriteRejectedResponseAsync(rejectedContext, CancellationToken.None);

        httpContext.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        httpContext.Response.Headers.RetryAfter.ToString().ShouldBe("43");

        responseStream.Position = 0;
        using var jsonDoc = await JsonDocument.ParseAsync(responseStream);
        var errorNode = jsonDoc.RootElement.GetProperty("error");
        errorNode.GetProperty("code").GetString().ShouldBe(ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode);
        errorNode.GetProperty("message").GetString().ShouldBe("Rate limit exceeded localized message");
    }

    private sealed class FakeRejectedLease : RateLimitLease
    {
        private readonly TimeSpan _retryAfter;

        public FakeRejectedLease(TimeSpan retryAfter)
        {
            _retryAfter = retryAfter;
        }

        public override bool IsAcquired => false;

        public override System.Collections.Generic.IEnumerable<string> MetadataNames =>
            new[] { MetadataName.RetryAfter.Name };

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (metadataName == MetadataName.RetryAfter.Name)
            {
                metadata = _retryAfter;
                return true;
            }

            metadata = null;
            return false;
        }
    }
}
