namespace SmartPantry.ExternalProductCatalog;

public static class ExternalApiConsts
{
    public const int MaxOperationTypeLength = 32;
    public const int MaxOutcomeStatusLength = 32;

    public static class Operations
    {
        public const string BarcodeLookup = "BarcodeLookup";
        public const string TextSearch = "TextSearch";
    }

    public static class Outcomes
    {
        public const string Found = "Found";
        public const string NotFound = "NotFound";
        public const string RateLimitExceeded = "RateLimitExceeded";
        public const string ServiceUnavailable = "ServiceUnavailable";
    }
}
