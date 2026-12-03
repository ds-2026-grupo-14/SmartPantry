using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SmartPantry.ExternalProductCatalog;

namespace SmartPantry.OpenFoodFacts;

public class OpenFoodFactsProductCatalogClient : IExternalProductCatalogClient
{
    private readonly HttpClient _httpClient;
    private readonly IExternalApiCallLogger _callLogger;
    private readonly ILogger<OpenFoodFactsProductCatalogClient> _logger;

    public OpenFoodFactsProductCatalogClient(
        HttpClient httpClient,
        IExternalApiCallLogger callLogger,
        ILogger<OpenFoodFactsProductCatalogClient> logger)
    {
        _httpClient = httpClient;
        _callLogger = callLogger;
        _logger = logger;
    }

    public async Task<ExternalProductDto?> GetByBarcodeAsync(string barcode)
    {
        var stopwatch = Stopwatch.StartNew();
        var outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
        int? httpStatusCode = null;
        var queryTermLength = barcode?.Trim().Length ?? 0;

        try
        {
            var url = $"api/v3/product/{barcode}?fields=code,product_name,brands,categories,quantity,ingredients_text,allergens";
            var response = await _httpClient.GetAsync(url);
            httpStatusCode = (int)response.StatusCode;

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.NotFound;
                return null;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.RateLimitExceeded;
                throw new RateLimitExceededException();
            }

            if (response.StatusCode == HttpStatusCode.ServiceUnavailable ||
                response.StatusCode == HttpStatusCode.InternalServerError ||
                (int)response.StatusCode >= 500)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
                throw new ServiceUnavailableException();
            }

            response.EnsureSuccessStatusCode();

            var jsonResult = await response.Content.ReadFromJsonAsync<OpenFoodFactsResponse>();

            if (jsonResult?.Product == null)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.NotFound;
                return null;
            }

            outcomeStatus = ExternalApiConsts.Outcomes.Found;

            return new ExternalProductDto
            {
                Barcode = barcode!,
                Name = jsonResult.Product.ProductName,
                Brand = jsonResult.Product.Brands,
                Category = jsonResult.Product.Categories,
                Quantity = jsonResult.Product.Quantity,
                Ingredients = jsonResult.Product.IngredientsText,
                Allergens = jsonResult.Product.Allergens
            };
        }
        catch (HttpRequestException)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            throw new ServiceUnavailableException();
        }
        catch (TaskCanceledException)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            throw new ServiceUnavailableException();
        }
        finally
        {
            stopwatch.Stop();
            await SafeLogCallAsync(
                ExternalApiConsts.Operations.BarcodeLookup,
                outcomeStatus,
                httpStatusCode,
                (int)Math.Min(stopwatch.ElapsedMilliseconds, int.MaxValue),
                queryTermLength);
        }
    }

    private async Task SafeLogCallAsync(
        string operationType,
        string outcomeStatus,
        int? httpStatusCode,
        int durationMs,
        int queryTermLength)
    {
        try
        {
            await _callLogger.LogCallAsync(
                operationType,
                outcomeStatus,
                httpStatusCode,
                durationMs,
                queryTermLength);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "No se pudo persistir la métrica de llamada externa ({OperationType}, {OutcomeStatus}).",
                operationType,
                outcomeStatus);
        }
    }
}
