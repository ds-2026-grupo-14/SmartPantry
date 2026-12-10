using System.Globalization;
using System.Text;

namespace SmartPantry.Preferences;

public static class DietaryTermNormalizer
{
    public static string NormalizeTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var withoutSeparator = value.Replace(PreferenceConsts.TermSeparator.ToString(), string.Empty);
        return NormalizeText(withoutSeparator);
    }

    public static string NormalizeForComparison(string? value)
    {
        return NormalizeText(value);
    }

    private static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var previousWasWhitespace = false;

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasWhitespace && builder.Length > 0)
                {
                    builder.Append(' ');
                    previousWasWhitespace = true;
                }

                continue;
            }

            builder.Append(char.ToLowerInvariant(ch));
            previousWasWhitespace = false;
        }

        return builder.ToString().Trim().Normalize(NormalizationForm.FormC);
    }
}
