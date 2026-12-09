using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;

namespace SmartPantry.Products;

public class CreateManualProductDto : IValidatableObject
{
    private static readonly Regex NumericBarcodeRegex =
        new($"^[0-9]{{1,{ProductConsts.MaxBarcodeLength}}}$", RegexOptions.Compiled);

    [StringLength(ProductConsts.MaxBarcodeLength)]
    public string? Barcode { get; set; }

    [Required]
    [StringLength(ProductConsts.MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [Range((int)ItemCategory.Dairy, (int)ItemCategory.Pasta)]
    public ItemCategory Category { get; set; }

    [StringLength(ProductConsts.MaxBrandLength)]
    public string? Brand { get; set; }

    [StringLength(ProductConsts.MaxQuantityLength)]
    public string? Quantity { get; set; }

    [StringLength(ProductConsts.MaxIngredientsLength)]
    public string? Ingredients { get; set; }

    [StringLength(ProductConsts.MaxAllergensLength)]
    public string? Allergens { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Barcode))
        {
            yield break;
        }

        var normalizedBarcode = Barcode.Trim();
        if (!NumericBarcodeRegex.IsMatch(normalizedBarcode))
        {
            var localizer = validationContext.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Catalog:Validation:BarcodeFormat"].Value
                ?? "Barcode must contain only numeric digits (up to 32 characters).";

            yield return new ValidationResult(
                message,
                new[] { nameof(Barcode) });
        }
    }
}
