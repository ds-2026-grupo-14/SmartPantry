using System.ComponentModel.DataAnnotations;
using SmartPantry.Products;

namespace SmartPantry.Preferences;

public class EvaluateProductDietaryDto
{
    [StringLength(ProductConsts.MaxIngredientsLength)]
    public string? Ingredients { get; set; }

    [StringLength(ProductConsts.MaxAllergensLength)]
    public string? Allergens { get; set; }
}
