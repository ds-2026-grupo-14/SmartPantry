using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using SmartPantry.Localization;

namespace SmartPantry.ExternalProductCatalog;

public class SearchExternalProductsDto : IValidatableObject
{
    [Required]
    [StringLength(ExternalCatalogConsts.MaxSearchQueryLength, MinimumLength = ExternalCatalogConsts.MinSearchQueryLength)]
    public string Query { get; set; } = string.Empty;

    [Range(0, int.MaxValue)]
    public int SkipCount { get; set; } = 0;

    [Range(ExternalCatalogConsts.MinSearchMaxResultCount, ExternalCatalogConsts.MaxSearchMaxResultCount)]
    public int MaxResultCount { get; set; } = ExternalCatalogConsts.DefaultSearchMaxResultCount;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var trimmedLength = Query?.Trim().Length ?? 0;
        if (trimmedLength < ExternalCatalogConsts.MinSearchQueryLength)
        {
            var localizer = validationContext?.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Catalog:Validation:QueryMinLength"].Value
                ?? $"Enter at least {ExternalCatalogConsts.MinSearchQueryLength} characters to search.";
            yield return new ValidationResult(message, [nameof(Query)]);
        }
        else if (trimmedLength > ExternalCatalogConsts.MaxSearchQueryLength)
        {
            var localizer = validationContext?.GetService(typeof(IStringLocalizer<SmartPantryResource>))
                as IStringLocalizer<SmartPantryResource>;
            var message = localizer?["Catalog:Validation:QueryMaxLength"].Value
                ?? $"Search term cannot exceed {ExternalCatalogConsts.MaxSearchQueryLength} characters.";
            yield return new ValidationResult(message, [nameof(Query)]);
        }
    }
}
