using Shouldly;
using Xunit;

namespace SmartPantry.ExternalProductCatalog;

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
}
