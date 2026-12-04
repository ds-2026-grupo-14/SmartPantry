using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;

namespace SmartPantry.Pantry;

public class CreatePantryItemDto : IValidatableObject
{
    [Required]
    public Guid ProductId { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? Quantity { get; set; }

    [StringLength(PantryConsts.MaxUnitLength)]
    public string? Unit { get; set; }

    public DateTime? ExpirationDate { get; set; }

    [StringLength(PantryConsts.MaxPrivateNotesLength)]
    public string? PrivateNotes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var localizer = validationContext?.GetService(typeof(IStringLocalizer<SmartPantryResource>))
            as IStringLocalizer<SmartPantryResource>;

        if (ProductId == Guid.Empty)
        {
            var message = localizer?["Pantry:Validation:ProductIdRequired"].Value
                ?? "Product is required.";
            yield return new ValidationResult(message, new[] { nameof(ProductId) });
        }

        if (ExpirationDate.HasValue &&
            (ExpirationDate.Value.Year < PantryConsts.MinExpirationYear ||
             ExpirationDate.Value.Year > PantryConsts.MaxExpirationYear))
        {
            var message = localizer?["Pantry:Validation:InvalidExpirationDate"].Value
                ?? "Enter a valid calendar date.";
            yield return new ValidationResult(message, new[] { nameof(ExpirationDate) });
        }
    }
}
