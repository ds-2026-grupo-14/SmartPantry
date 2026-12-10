using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;
using Volo.Abp.Timing;

namespace SmartPantry.Pantry;

public class CreatePantryItemDto : IValidatableObject
{
    [Required]
    public Guid ProductId { get; set; }

    [Range(PantryConsts.MinPositiveQuantity, PantryConsts.MaxQuantity)]
    public decimal? Quantity { get; set; }

    [StringLength(PantryConsts.MaxUnitLength)]
    public string? Unit { get; set; }

    [DisableDateTimeNormalization]
    public DateTime? ExpirationDate { get; set; }

    [StringLength(PantryConsts.MaxPrivateNotesLength)]
    public string? PrivateNotes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var localizer = validationContext.GetService(typeof(IStringLocalizer<SmartPantryResource>))
            as IStringLocalizer<SmartPantryResource>;

        if (ProductId == Guid.Empty)
        {
            var message = localizer?["Pantry:Validation:ProductRequired"].Value
                ?? "You must select a product.";
            yield return new ValidationResult(message, new[] { nameof(ProductId) });
        }

        if (ExpirationDate.HasValue &&
            (ExpirationDate.Value.Year < PantryConsts.MinCalendarYear ||
             ExpirationDate.Value.Year > PantryConsts.MaxCalendarYear))
        {
            var message = localizer?["Pantry:Validation:InvalidExpirationDate"].Value
                ?? "Enter a valid calendar date.";
            yield return new ValidationResult(message, new[] { nameof(ExpirationDate) });
        }
    }
}
