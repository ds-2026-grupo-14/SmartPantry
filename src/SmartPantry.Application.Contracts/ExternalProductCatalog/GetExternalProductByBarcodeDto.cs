using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;
using SmartPantry.Products;

namespace SmartPantry.ExternalProductCatalog;

public class GetExternalProductByBarcodeDto : IValidatableObject
{
    private static readonly Regex NumericBarcodeRegex = new("^[0-9]+$", RegexOptions.Compiled);

    [Required]
    public string Barcode { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var trimmed = Barcode?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            var localizer = validationContext?.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Catalog:Validation:BarcodeRequired"].Value
                ?? "Barcode is required.";
            yield return new ValidationResult(message, [nameof(Barcode)]);
            yield break;
        }

        if (trimmed.Length > ProductConsts.MaxBarcodeLength || !NumericBarcodeRegex.IsMatch(trimmed))
        {
            var localizer = validationContext?.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Catalog:Validation:BarcodeFormat"].Value
                ?? $"Barcode must contain only numeric digits (up to {ProductConsts.MaxBarcodeLength} characters).";
            yield return new ValidationResult(message, [nameof(Barcode)]);
        }
    }
}

