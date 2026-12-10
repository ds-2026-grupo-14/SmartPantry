using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;
using Volo.Abp.Timing;

namespace SmartPantry.Pantry;

public class ConsumePantryItemDto : IValidatableObject
{
    [DisableDateTimeNormalization]
    public DateTime? ConsumedDate { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ConsumedDate.HasValue &&
            (ConsumedDate.Value.Year < PantryConsts.MinCalendarYear ||
             ConsumedDate.Value.Year > PantryConsts.MaxCalendarYear))
        {
            var localizer = validationContext.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Pantry:Validation:InvalidConsumedDate"].Value
                ?? "Enter a valid consumption date.";
            yield return new ValidationResult(message, new[] { nameof(ConsumedDate) });
        }
    }
}
