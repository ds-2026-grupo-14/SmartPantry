namespace SmartPantry.Preferences;

public static class PreferenceConsts
{
    public const int MaxWatchedTermsCount = 30;

    public const int MinTermLength = 2;

    public const int MaxTermLength = 64;

    public const int MaxSerializedWatchedTermsLength = 1024;

    public const int MaxRawWatchedTermsInputCount = 100;

    public const int MaxRawTermInputLength = 512;

    public const char TermSeparator = ';';

    public const string DietaryPreferenceWarningType = "DietaryPreference";
}
