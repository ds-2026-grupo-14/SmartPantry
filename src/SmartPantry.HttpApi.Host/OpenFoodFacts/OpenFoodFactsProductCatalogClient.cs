using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp.Application.Dtos;

namespace SmartPantry.OpenFoodFacts;

public class OpenFoodFactsProductCatalogClient : IExternalProductCatalogClient
{
    private static readonly string[] RequestedFields =
    [
        "code",
        "product_name",
        "brands",
        "categories",
        "quantity",
        "ingredients_text",
        "allergens",
        "image_front_url",
        "nutriscore_grade",
        "nova_group"
    ];

    private readonly HttpClient _httpClient;
    private readonly OpenFoodFactsOptions _options;
    private readonly IExternalApiCallLogger _callLogger;
    private readonly ILogger<OpenFoodFactsProductCatalogClient> _logger;

    public OpenFoodFactsProductCatalogClient(
        HttpClient httpClient,
        IOptions<OpenFoodFactsOptions> options,
        IExternalApiCallLogger callLogger,
        ILogger<OpenFoodFactsProductCatalogClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _callLogger = callLogger;
        _logger = logger;
    }

    public async Task<ExternalProductDto?> GetByBarcodeAsync(
        string barcode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        var normalizedBarcode = barcode.Trim();
        var fieldsQuery = string.Join(",", RequestedFields);
        var url = $"api/v3/product/{Uri.EscapeDataString(normalizedBarcode)}?fields={fieldsQuery}";

        var jsonResult = await SendAndReadAsync<OpenFoodFactsResponse>(
            ExternalApiConsts.Operations.BarcodeLookup,
            normalizedBarcode.Length,
            ct => _httpClient.GetAsync(url, ct),
            allowNotFound: true,
            isFoundPredicate: res => res is not null && !IsFailureStatus(res.Status) && res.Product is not null,
            cancellationToken);

        if (jsonResult is null || IsFailureStatus(jsonResult.Status) || jsonResult.Product is null)
        {
            return null;
        }

        return MapToExternalProductDto(jsonResult.Product, normalizedBarcode);
    }

    public async Task<PagedResultDto<ExternalProductDto>> SearchByTextAsync(
        string query,
        int skipCount,
        int maxResultCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new PagedResultDto<ExternalProductDto>(0, []);
        }

        var trimmedQuery = query.Trim();
        var safeMaxResultCount = Math.Clamp(
            maxResultCount <= 0 ? ExternalCatalogConsts.DefaultSearchMaxResultCount : maxResultCount,
            ExternalCatalogConsts.MinSearchMaxResultCount,
            ExternalCatalogConsts.MaxSearchMaxResultCount);
        var safeSkipCount = skipCount < 0 ? 0 : skipCount;
        var page = (int)Math.Min(((long)safeSkipCount / safeMaxResultCount) + 1L, int.MaxValue);

        var searchBaseUrl = string.IsNullOrWhiteSpace(_options.SearchBaseUrl)
            ? "https://search.openfoodfacts.org/"
            : _options.SearchBaseUrl.Trim();
        var normalizedBaseUrl = searchBaseUrl.EndsWith('/') ? searchBaseUrl : $"{searchBaseUrl}/";
        var searchUri = new Uri(new Uri(normalizedBaseUrl), "search");

        var request = new OpenFoodFactsSearchRequest
        {
            Query = trimmedQuery,
            Page = page,
            PageSize = safeMaxResultCount,
            Fields = RequestedFields
        };

        var jsonResult = await SendAndReadAsync<OpenFoodFactsSearchResponse>(
            ExternalApiConsts.Operations.TextSearch,
            trimmedQuery.Length,
            ct => _httpClient.PostAsJsonAsync(searchUri, request, ct),
            allowNotFound: false,
            isFoundPredicate: res => HasValidHit(res?.Hits),
            cancellationToken);

        if (jsonResult?.Hits is null || jsonResult.Hits.Count == 0)
        {
            return new PagedResultDto<ExternalProductDto>(0, []);
        }

        var items = new List<ExternalProductDto>(jsonResult.Hits.Count);
        foreach (var hit in jsonResult.Hits)
        {
            var mapped = MapToExternalProductDto(hit, fallbackBarcode: null);
            if (mapped is not null)
            {
                items.Add(mapped);
            }
        }

        if (items.Count == 0)
        {
            return new PagedResultDto<ExternalProductDto>(0, []);
        }

        return new PagedResultDto<ExternalProductDto>(Math.Max(jsonResult.Count, items.Count), items);
    }

    private async Task<TResponse?> SendAndReadAsync<TResponse>(
        string operationType,
        int queryTermLength,
        Func<CancellationToken, Task<HttpResponseMessage>> sendAsync,
        bool allowNotFound,
        Func<TResponse?, bool> isFoundPredicate,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
        int? httpStatusCode = null;
        var shouldLog = true;

        try
        {
            using var response = await sendAsync(cancellationToken);
            httpStatusCode = (int)response.StatusCode;

            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.NotFound;
                return default;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.RateLimitExceeded;
                throw new RateLimitExceededException();
            }

            if ((int)response.StatusCode >= 500)
            {
                outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
                throw new ServiceUnavailableException();
            }

            response.EnsureSuccessStatusCode();

            var parsed = await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken);
            outcomeStatus = isFoundPredicate(parsed)
                ? ExternalApiConsts.Outcomes.Found
                : ExternalApiConsts.Outcomes.NotFound;

            return parsed;
        }
        catch (RateLimitExceededException)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.RateLimitExceeded;
            throw;
        }
        catch (ServiceUnavailableException)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            shouldLog = false;
            throw;
        }
        catch (OperationCanceledException ex)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            _logger.LogWarning(ex, "Open Food Facts request timed out ({OperationType}).", operationType);
            throw new ServiceUnavailableException();
        }
        catch (HttpRequestException ex)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            _logger.LogWarning(ex, "Open Food Facts HTTP request failed ({OperationType}, Status={StatusCode}).", operationType, httpStatusCode);
            throw new ServiceUnavailableException();
        }
        catch (JsonException ex)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            _logger.LogWarning(ex, "Open Food Facts returned malformed JSON ({OperationType}).", operationType);
            throw new ServiceUnavailableException();
        }
        catch (NotSupportedException ex)
        {
            outcomeStatus = ExternalApiConsts.Outcomes.ServiceUnavailable;
            _logger.LogWarning(ex, "Open Food Facts returned unsupported content type ({OperationType}).", operationType);
            throw new ServiceUnavailableException();
        }
        finally
        {
            stopwatch.Stop();
            if (shouldLog)
            {
                await SafeLogCallAsync(
                    operationType,
                    outcomeStatus,
                    httpStatusCode,
                    (int)Math.Min(stopwatch.ElapsedMilliseconds, int.MaxValue),
                    queryTermLength);
            }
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

    private static bool HasValidHit(IReadOnlyList<OpenFoodFactsProduct>? hits)
    {
        if (hits is null || hits.Count == 0)
        {
            return false;
        }

        foreach (var hit in hits)
        {
            if (!string.IsNullOrWhiteSpace(hit.Code))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFailureStatus(JsonElement? status)
    {
        if (!status.HasValue || status.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return false;
        }

        var value = status.Value;
        if (value.ValueKind == JsonValueKind.False)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetInt32(out var numericStatus) && numericStatus == 0;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var textStatus = value.GetString()?.Trim();
            return string.Equals(textStatus, "failure", StringComparison.OrdinalIgnoreCase)
                || string.Equals(textStatus, "failure_with_errors", StringComparison.OrdinalIgnoreCase)
                || string.Equals(textStatus, "error", StringComparison.OrdinalIgnoreCase)
                || string.Equals(textStatus, "product_not_found", StringComparison.OrdinalIgnoreCase)
                || string.Equals(textStatus, "0", StringComparison.Ordinal);
        }

        return false;
    }

    private static ExternalProductDto? MapToExternalProductDto(
        OpenFoodFactsProduct source,
        string? fallbackBarcode)
    {
        var barcode = NormalizeBarcode(source.Code, fallbackBarcode);
        if (barcode is null)
        {
            return null;
        }

        var rawIngredients = ExtractOptionalText(source.IngredientsText);
        var rawAllergens = ExtractOptionalText(source.Allergens);
        var isIngredientsTruncated = !string.IsNullOrEmpty(rawIngredients) && rawIngredients.Length > ProductConsts.MaxIngredientsLength;
        var isAllergensTruncated = !string.IsNullOrEmpty(rawAllergens) && rawAllergens.Length > ProductConsts.MaxAllergensLength;

        return new ExternalProductDto
        {
            Barcode = barcode,
            Name = Truncate(ExtractOptionalText(source.ProductName), ProductConsts.MaxNameLength),
            Brand = Truncate(ExtractOptionalText(source.Brands), ProductConsts.MaxBrandLength),
            Category = Truncate(ExtractOptionalText(source.Categories), ProductConsts.MaxExternalCategoriesLength),
            Quantity = Truncate(ExtractOptionalText(source.Quantity), ProductConsts.MaxQuantityLength),
            Ingredients = Truncate(rawIngredients, ProductConsts.MaxIngredientsLength),
            Allergens = Truncate(rawAllergens, ProductConsts.MaxAllergensLength),
            HasTruncatedCompositionData = isIngredientsTruncated || isAllergensTruncated,
            ImageUrl = NormalizeImageUrl(source.ImageFrontUrl, source.ImageUrl),
            NutriScore = NormalizeNutriScore(source.NutriScoreGrade),
            NovaGroup = ParseNovaGroup(source.NovaGroup),
            InternalProductId = null,
            DietaryEvaluation = new DietaryEvaluationDto
            {
                VerificationStatus = DietaryVerificationStatus.NotConfigured
            }
        };
    }

    private static string? NormalizeBarcode(string? code, string? fallbackBarcode)
    {
        var candidate = string.IsNullOrWhiteSpace(code) ? fallbackBarcode : code;
        var trimmed = candidate?.Trim();
        return Truncate(trimmed, ProductConsts.MaxBarcodeLength);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length > maxLength ? value[..maxLength] : value;
    }

    private static string? ExtractOptionalText(JsonElement? element)
    {
        if (!element.HasValue || element.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var value = element.Value;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var text = value.GetString()?.Trim();
                return string.IsNullOrEmpty(text) ? null : text;

            case JsonValueKind.Array:
                var parts = new List<string>();
                foreach (var item in value.EnumerateArray())
                {
                    var part = item.ValueKind == JsonValueKind.String
                        ? item.GetString()?.Trim()
                        : item.ToString().Trim();
                    if (!string.IsNullOrEmpty(part))
                    {
                        parts.Add(part);
                    }
                }

                return parts.Count == 0 ? null : string.Join(", ", parts);

            default:
                var fallback = value.ToString().Trim();
                return string.IsNullOrEmpty(fallback) ? null : fallback;
        }
    }

    private static string? NormalizeImageUrl(string? imageFrontUrl, string? imageUrlFallback)
    {
        return TryNormalizeHttpsUrl(imageFrontUrl) ?? TryNormalizeHttpsUrl(imageUrlFallback);
    }

    private static string? TryNormalizeHttpsUrl(string? candidate)
    {
        var trimmed = candidate?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > ProductConsts.MaxImageUrlLength)
        {
            return null;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return trimmed;
    }

    private static string? NormalizeNutriScore(string? nutriScore)
    {
        var normalized = nutriScore?.Trim().ToUpperInvariant();
        return normalized is ("A" or "B" or "C" or "D" or "E") ? normalized : null;
    }

    private static int? ParseNovaGroup(JsonElement? element)
    {
        if (!element.HasValue || element.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        int parsed;
        if (element.Value.ValueKind == JsonValueKind.Number)
        {
            if (!element.Value.TryGetInt32(out parsed))
            {
                return null;
            }
        }
        else if (element.Value.ValueKind == JsonValueKind.String)
        {
            if (!int.TryParse(element.Value.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return null;
            }
        }
        else
        {
            return null;
        }

        return parsed >= ProductConsts.MinNovaGroup && parsed <= ProductConsts.MaxNovaGroup
            ? parsed
            : null;
    }
}
