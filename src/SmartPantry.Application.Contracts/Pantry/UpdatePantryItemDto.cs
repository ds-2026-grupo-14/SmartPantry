using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;
using Volo.Abp.Timing;

namespace SmartPantry.Pantry;

public class UpdatePantryItemDto : IValidatableObject
{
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
        if (ExpirationDate.HasValue &&
            (ExpirationDate.Value.Year < PantryConsts.MinCalendarYear ||
             ExpirationDate.Value.Year > PantryConsts.MaxCalendarYear))
        {
            var localizer = validationContext.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Pantry:Validation:InvalidExpirationDate"].Value
                ?? "Enter a valid calendar date.";
            yield return new ValidationResult(message, new[] { nameof(ExpirationDate) });
        }
    }
}
