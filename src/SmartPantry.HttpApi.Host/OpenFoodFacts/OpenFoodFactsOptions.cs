using System;

namespace SmartPantry.OpenFoodFacts;

public class OpenFoodFactsOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string SearchBaseUrl { get; set; } = "https://search.openfoodfacts.org/";
    public string UserAgent { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 35;

    public static bool IsValidAbsoluteHttpUri(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
