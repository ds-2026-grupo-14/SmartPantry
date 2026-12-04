using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SmartPantry.Pantry;

public class UpdatePantryItemDto : IValidatableObject
{
    [Range(PantryConsts.MinPositiveQuantity, double.MaxValue)]
    public decimal? Quantity { get; set; }

    [StringLength(PantryConsts.MaxUnitLength)]
    public string? Unit { get; set; }

    public DateTime? ExpirationDate { get; set; }

    [StringLength(PantryConsts.MaxPrivateNotesLength)]
    public string? PrivateNotes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ExpirationDate.HasValue && (ExpirationDate.Value.Year < PantryConsts.MinCalendarYear || ExpirationDate.Value.Year > PantryConsts.MaxCalendarYear))
        {
            yield return new ValidationResult("La fecha de vencimiento debe ser una fecha válida del calendario.", new[] { nameof(ExpirationDate) });
        }
    }
}
