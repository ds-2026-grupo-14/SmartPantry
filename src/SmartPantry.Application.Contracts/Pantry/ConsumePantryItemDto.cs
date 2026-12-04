using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SmartPantry.Pantry;

public class ConsumePantryItemDto : IValidatableObject
{
    [Required]
    public DateTime? ConsumedDate { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ConsumedDate.HasValue &&
            (ConsumedDate.Value.Year < PantryConsts.MinCalendarYear ||
             ConsumedDate.Value.Year > PantryConsts.MaxCalendarYear))
        {
            yield return new ValidationResult(
                "La fecha de consumo debe ser una fecha válida del calendario.",
                new[] { nameof(ConsumedDate) });
        }
    }
}
