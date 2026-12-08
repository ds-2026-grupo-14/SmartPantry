using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;

namespace SmartPantry.Preferences;

public class UpdateDietaryPreferenceDto : IValidatableObject
{
    private const int MaxRawWatchedTermsInputCount = 100;
    private const int MaxRawTermInputLength = 512;

    public List<string> WatchedTerms { get; set; } = new();

    public bool ShowAlertsOnScreen { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (WatchedTerms is null)
        {
            yield break;
        }

        var localizer = validationContext.GetService(typeof(IStringLocalizer<SmartPantryResource>))
            as IStringLocalizer<SmartPantryResource>;

        if (WatchedTerms.Count > MaxRawWatchedTermsInputCount)
        {
            yield return new ValidationResult(
                Localize(
                    localizer,
                    "Preferences:Validation:TooManyWatchedTerms",
                    "You cannot configure more than {0} watched terms.",
                    PreferenceConsts.MaxWatchedTermsCount),
                new[] { nameof(WatchedTerms) });
            yield break;
        }

        var uniqueNormalizedTerms = new HashSet<string>(StringComparer.Ordinal);
        var totalSerializedLength = 0;
        var hasTooShortError = false;
        var hasTooLongError = false;

        foreach (var rawTerm in WatchedTerms)
        {
            if (string.IsNullOrWhiteSpace(rawTerm))
            {
                continue;
            }

            if (rawTerm.Length > MaxRawTermInputLength)
            {
                if (!hasTooLongError)
                {
                    hasTooLongError = true;
                    yield return new ValidationResult(
                        Localize(
                            localizer,
                            "Preferences:Validation:TermTooLong",
                            "Each watched term cannot exceed {0} characters.",
                            PreferenceConsts.MaxTermLength),
                        new[] { nameof(WatchedTerms) });
                }

                continue;
            }

            var normalized = DietaryTermNormalizer.NormalizeTerm(rawTerm);

            if (normalized.Length < PreferenceConsts.MinTermLength)
            {
                if (!hasTooShortError)
                {
                    hasTooShortError = true;
                    yield return new ValidationResult(
                        Localize(
                            localizer,
                            "Preferences:Validation:TermTooShort",
                            "Each watched term must be at least {0} characters long.",
                            PreferenceConsts.MinTermLength),
                        new[] { nameof(WatchedTerms) });
                }
            }
            else if (normalized.Length > PreferenceConsts.MaxTermLength)
            {
                if (!hasTooLongError)
                {
                    hasTooLongError = true;
                    yield return new ValidationResult(
                        Localize(
                            localizer,
                            "Preferences:Validation:TermTooLong",
                            "Each watched term cannot exceed {0} characters.",
                            PreferenceConsts.MaxTermLength),
                        new[] { nameof(WatchedTerms) });
                }
            }

            if (!string.IsNullOrEmpty(normalized) && uniqueNormalizedTerms.Add(normalized))
            {
                totalSerializedLength += (uniqueNormalizedTerms.Count > 1 ? 1 : 0) + normalized.Length;
            }
        }

        if (uniqueNormalizedTerms.Count > PreferenceConsts.MaxWatchedTermsCount)
        {
            yield return new ValidationResult(
                Localize(
                    localizer,
                    "Preferences:Validation:TooManyWatchedTerms",
                    "You cannot configure more than {0} watched terms.",
                    PreferenceConsts.MaxWatchedTermsCount),
                new[] { nameof(WatchedTerms) });
        }

        if (totalSerializedLength > PreferenceConsts.MaxSerializedWatchedTermsLength)
        {
            yield return new ValidationResult(
                Localize(
                    localizer,
                    "Preferences:Validation:WatchedTermsOverflow",
                    "The watched terms list exceeds the maximum limit of {0} characters.",
                    PreferenceConsts.MaxSerializedWatchedTermsLength),
                new[] { nameof(WatchedTerms) });
        }
    }

    private static string Localize(
        IStringLocalizer<SmartPantryResource>? localizer,
        string key,
        string fallback,
        params object[] args)
    {
        return localizer is not null
            ? localizer[key, args].Value
            : string.Format(CultureInfo.InvariantCulture, fallback, args);
    }
}
