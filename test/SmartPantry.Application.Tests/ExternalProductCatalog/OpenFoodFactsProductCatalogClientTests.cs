using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SmartPantry.OpenFoodFacts;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Xunit;

namespace SmartPantry.ExternalProductCatalog;

public class OpenFoodFactsProductCatalogClientTests
{
    private static OpenFoodFactsProductCatalogClient CreateClient(
        StubHttpMessageHandler handler,
        OpenFoodFactsOptions? options = null,
        IExternalApiCallLogger? callLogger = null)
    {
        var effectiveOptions = options ?? new OpenFoodFactsOptions
        {
            BaseUrl = "https://world.openfoodfacts.org/",
            SearchBaseUrl = "https://search.openfoodfacts.org/",
            UserAgent = "SmartPantry/1.0 (test)",
            TimeoutSeconds = 35
        };

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(effectiveOptions.BaseUrl)
        };

        return new OpenFoodFactsProductCatalogClient(
            httpClient,
            Options.Create(effectiveOptions),
            callLogger ?? Substitute.For<IExternalApiCallLogger>(),
            NullLogger<OpenFoodFactsProductCatalogClient>.Instance);
    }

    [Fact]
    public async Task Should_Map_200_Product_Truncate_Long_Fields_And_Convert_Blank_To_Null()
    {
        // Arrange
        var longBarcode = new string('7', ProductConsts.MaxBarcodeLength + 10);
        var longName = "  " + new string('N', ProductConsts.MaxNameLength + 25) + "  ";
        var longBrand = new string('B', ProductConsts.MaxBrandLength + 20);
        var longCategories = new string('C', ProductConsts.MaxExternalCategoriesLength + 30);
        var longQuantity = new string('Q', ProductConsts.MaxQuantityLength + 15);
        var longIngredients = new string('I', ProductConsts.MaxIngredientsLength + 50);
        var longAllergens = new string('A', ProductConsts.MaxAllergensLength + 40);

        var payload = JsonSerializer.Serialize(new
        {
            code = longBarcode,
            status = "success",
            product = new
            {
                code = longBarcode,
                product_name = longName,
                brands = longBrand,
                categories = longCategories,
                quantity = longQuantity,
                ingredients_text = longIngredients,
                allergens = longAllergens,
                image_front_url = "https://images.openfoodfacts.org/front.jpg",
                nutriscore_grade = "b",
                nova_group = "4"
            }
        });

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        // Act
        var result = await client.GetByBarcodeAsync("7790895000997");

        // Assert
        result.ShouldNotBeNull();
        result.Barcode.Length.ShouldBe(ProductConsts.MaxBarcodeLength);
        result.Name.ShouldNotBeNull();
        result.Name.Length.ShouldBe(ProductConsts.MaxNameLength);
        result.Brand.ShouldNotBeNull();
        result.Brand.Length.ShouldBe(ProductConsts.MaxBrandLength);
        result.Category.ShouldNotBeNull();
        result.Category.Length.ShouldBe(ProductConsts.MaxExternalCategoriesLength);
        result.Quantity.ShouldNotBeNull();
        result.Quantity.Length.ShouldBe(ProductConsts.MaxQuantityLength);
        result.Ingredients.ShouldNotBeNull();
        result.Ingredients.Length.ShouldBe(ProductConsts.MaxIngredientsLength);
        result.Allergens.ShouldNotBeNull();
        result.Allergens.Length.ShouldBe(ProductConsts.MaxAllergensLength);
        result.ImageUrl.ShouldBe("https://images.openfoodfacts.org/front.jpg");
        result.NutriScore.ShouldBe("B");
        result.NovaGroup.ShouldBe(4);
        result.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
    }

    [Fact]
    public async Task Should_Map_Blank_Optional_Fields_To_Null_Per_BR002()
    {
        // Arrange
        const string payload = """
            {
              "code": "7790895000997",
              "status": 1,
              "product": {
                "code": "7790895000997",
                "product_name": "   ",
                "brands": "",
                "categories": [],
                "quantity": "  ",
                "ingredients_text": "",
                "allergens": "   ",
                "image_front_url": "http://insecure.example.com/img.jpg",
                "nutriscore_grade": "unknown",
                "nova_group": 9
              }
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        // Act
        var result = await client.GetByBarcodeAsync("7790895000997");

        // Assert
        result.ShouldNotBeNull();
        result.Barcode.ShouldBe("7790895000997");
        result.Name.ShouldBeNull();
        result.Brand.ShouldBeNull();
        result.Category.ShouldBeNull();
        result.Quantity.ShouldBeNull();
        result.Ingredients.ShouldBeNull();
        result.Allergens.ShouldBeNull();
        result.ImageUrl.ShouldBeNull();
        result.NutriScore.ShouldBeNull();
        result.NovaGroup.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Return_Null_On_404_For_GetByBarcodeAsync()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var client = CreateClient(handler);

        // Act
        var result = await client.GetByBarcodeAsync("7790895000997");

        // Assert
        result.ShouldBeNull();
        handler.CallCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("""{"code":"7790895000997","status":"failure","product":{"code":"7790895000997","product_name":"Partial"}}""")]
    [InlineData("""{"code":"7790895000997","status":"FAILURE","product":{"code":"7790895000997","product_name":"Partial"}}""")]
    [InlineData("""{"code":"7790895000997","status":0,"product":{"code":"7790895000997","product_name":"Partial"}}""")]
    [InlineData("""{"code":"7790895000997","status":"0","product":{"code":"7790895000997","product_name":"Partial"}}""")]
    public async Task Should_Return_Null_When_Response_Status_Indicates_Failure(string payload)
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        // Act
        var result = await client.GetByBarcodeAsync("7790895000997");

        // Assert
        result.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Throw_RateLimitExceededException_Without_Retry_On_429()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<RateLimitExceededException>(
            () => client.GetByBarcodeAsync("7790895000997"));

        handler.CallCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Should_Throw_ServiceUnavailableException_On_5xx(HttpStatusCode statusCode)
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<ServiceUnavailableException>(
            () => client.GetByBarcodeAsync("7790895000997"));
    }

    [Fact]
    public async Task Should_Throw_ServiceUnavailableException_On_Malformed_Json()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{invalid-json", Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<ServiceUnavailableException>(
            () => client.GetByBarcodeAsync("7790895000997"));
    }

    [Fact]
    public async Task Should_Throw_ServiceUnavailableException_On_200_NonJson_ContentType()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><body>Maintenance</body></html>", Encoding.UTF8, "text/html")
            }));

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<ServiceUnavailableException>(
            () => client.GetByBarcodeAsync("7790895000997"));
    }

    [Fact]
    public async Task Should_Throw_ServiceUnavailableException_On_HttpClient_Timeout()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("Simulated HttpClient timeout", new TimeoutException()));

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<ServiceUnavailableException>(
            () => client.GetByBarcodeAsync("7790895000997", CancellationToken.None));
    }

    [Fact]
    public async Task Should_Propagate_Caller_Cancellation_Instead_Of_Wrapping_As_ServiceUnavailable()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        CancellationToken observedToken = default;

        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            observedToken = ct;
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(
            () => client.GetByBarcodeAsync("7790895000997", cts.Token));

        observedToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task Should_Propagate_CancellationToken_And_Map_SearchByTextAsync_Results()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var capturedRequests = new List<HttpRequestMessage>();
        CancellationToken observedToken = default;

        var longBrand = new string('M', ProductConsts.MaxBrandLength + 10);
        var payload = JsonSerializer.Serialize(new
        {
            count = 15,
            hits = new[]
            {
                new
                {
                    code = "7791337601015",
                    product_name = "Natural Yogurt",
                    brands = new[] { longBrand },
                    categories = new[] { "Dairy", "Yogurts" },
                    quantity = "190 g",
                    ingredients_text = "Pasteurized milk",
                    allergens = "",
                    image_front_url = "https://images.openfoodfacts.org/yogurt.jpg",
                    nutriscore_grade = "a",
                    nova_group = 1
                }
            }
        });

        string? capturedRequestBody = null;
        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            capturedRequests.Add(request);
            observedToken = ct;
            if (request.Content is not null)
            {
                capturedRequestBody = await request.Content.ReadAsStringAsync(ct);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(handler);

        // Act
        var result = await client.SearchByTextAsync("yogurt", 10, 10, cts.Token);

        // Assert
        observedToken.CanBeCanceled.ShouldBeTrue();
        capturedRequests.Count.ShouldBe(1);
        capturedRequests[0].Method.ShouldBe(HttpMethod.Post);
        capturedRequests[0].RequestUri.ShouldBe(new Uri("https://search.openfoodfacts.org/search"));

        capturedRequestBody.ShouldNotBeNullOrWhiteSpace();
        using (var requestJson = JsonDocument.Parse(capturedRequestBody!))
        {
            var root = requestJson.RootElement;
            root.GetProperty("q").GetString().ShouldBe("yogurt");
            root.GetProperty("page").GetInt32().ShouldBe(2);
            root.GetProperty("page_size").GetInt32().ShouldBe(10);
            var fields = root.GetProperty("fields").EnumerateArray().Select(x => x.GetString()).ToList();
            fields.ShouldContain("code");
            fields.ShouldContain("product_name");
            fields.ShouldContain("image_front_url");
            fields.ShouldContain("nutriscore_grade");
            fields.ShouldContain("nova_group");
        }

        result.TotalCount.ShouldBe(15);
        result.Items.Count.ShouldBe(1);
        result.Items[0].Barcode.ShouldBe("7791337601015");
        result.Items[0].Brand.ShouldNotBeNull();
        result.Items[0].Brand!.Length.ShouldBe(ProductConsts.MaxBrandLength);
        result.Items[0].Category.ShouldBe("Dairy, Yogurts");
        result.Items[0].Allergens.ShouldBeNull();
        result.Items[0].NutriScore.ShouldBe("A");
        result.Items[0].NovaGroup.ShouldBe(1);
    }

    [Fact]
    public async Task Should_Propagate_Caller_Cancellation_On_SearchByTextAsync()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        CancellationToken observedToken = default;

        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            observedToken = ct;
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var client = CreateClient(handler);

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(
            () => client.SearchByTextAsync("yogurt", 0, 10, cts.Token));

        observedToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://world.openfoodfacts.org/", true)]
    [InlineData("http://localhost:8080/", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("/relative/path", false)]
    [InlineData("ftp://openfoodfacts.org/", false)]
    public void Should_Validate_OpenFoodFacts_Absolute_Http_Uris(string uri, bool expectedValid)
    {
        OpenFoodFactsOptions.IsValidAbsoluteHttpUri(uri).ShouldBe(expectedValid);
    }

    [Fact]
    public async Task Should_Log_Telemetry_For_BarcodeLookup_Found_And_NotFound()
    {
        var callLogger = Substitute.For<IExternalApiCallLogger>();
        const string okPayload = """{"code":"7790895000997","status":"success","product":{"code":"7790895000997","product_name":"Galletitas"}}""";

        var okClient = CreateClient(
            new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okPayload, Encoding.UTF8, "application/json")
            })),
            callLogger: callLogger);

        var notFoundClient = CreateClient(
            new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))),
            callLogger: callLogger);

        (await okClient.GetByBarcodeAsync("7790895000997")).ShouldNotBeNull();
        (await notFoundClient.GetByBarcodeAsync("0000000000000")).ShouldBeNull();

        await callLogger.Received(1).LogCallAsync(
            ExternalApiConsts.Operations.BarcodeLookup,
            ExternalApiConsts.Outcomes.Found,
            200,
            Arg.Is<int>(ms => ms >= 0),
            13);

        await callLogger.Received(1).LogCallAsync(
            ExternalApiConsts.Operations.BarcodeLookup,
            ExternalApiConsts.Outcomes.NotFound,
            404,
            Arg.Is<int>(ms => ms >= 0),
            13);
    }

    [Fact]
    public async Task Should_Log_Telemetry_For_TextSearch_Found_RateLimit_And_Timeout()
    {
        var callLogger = Substitute.For<IExternalApiCallLogger>();
        const string searchPayload = """{"count":1,"hits":[{"code":"7791337601015","product_name":"Yogur"}]}""";

        var okClient = CreateClient(
            new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(searchPayload, Encoding.UTF8, "application/json")
            })),
            callLogger: callLogger);

        var rateLimitedClient = CreateClient(
            new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests))),
            callLogger: callLogger);

        var timeoutClient = CreateClient(
            new StubHttpMessageHandler((_, _) => throw new TaskCanceledException("Simulated timeout")),
            callLogger: callLogger);

        var searchResult = await okClient.SearchByTextAsync("yogur", 0, 10);
        searchResult.TotalCount.ShouldBe(1);

        await Should.ThrowAsync<RateLimitExceededException>(() => rateLimitedClient.SearchByTextAsync("leche", 0, 10));
        await Should.ThrowAsync<ServiceUnavailableException>(() => timeoutClient.SearchByTextAsync("arroz", 0, 10));

        await callLogger.Received(1).LogCallAsync(
            ExternalApiConsts.Operations.TextSearch,
            ExternalApiConsts.Outcomes.Found,
            200,
            Arg.Is<int>(ms => ms >= 0),
            5);

        await callLogger.Received(1).LogCallAsync(
            ExternalApiConsts.Operations.TextSearch,
            ExternalApiConsts.Outcomes.RateLimitExceeded,
            429,
            Arg.Is<int>(ms => ms >= 0),
            5);

        await callLogger.Received(1).LogCallAsync(
            ExternalApiConsts.Operations.TextSearch,
            ExternalApiConsts.Outcomes.ServiceUnavailable,
            null,
            Arg.Is<int>(ms => ms >= 0),
            5);
    }

    [Fact]
    public async Task Should_Not_Mask_Response_When_Telemetry_Logger_Throws()
    {
        var callLogger = Substitute.For<IExternalApiCallLogger>();
        callLogger
            .LogCallAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<int>(), Arg.Any<int>())
            .Throws(new InvalidOperationException("DB unavailable"));

        const string okPayload = """{"code":"7790895000997","status":"success","product":{"code":"7790895000997","product_name":"Galletitas"}}""";
        var client = CreateClient(
            new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okPayload, Encoding.UTF8, "application/json")
            })),
            callLogger: callLogger);

        var product = await client.GetByBarcodeAsync("7790895000997");

        product.ShouldNotBeNull();
        product.Barcode.ShouldBe("7790895000997");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public int CallCount { get; private set; }

        public StubHttpMessageHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return _handler(request, cancellationToken);
        }
    }
}
