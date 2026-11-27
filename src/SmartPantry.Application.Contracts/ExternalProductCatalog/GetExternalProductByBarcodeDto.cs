using System.ComponentModel.DataAnnotations;
using SmartPantry.Products;

namespace SmartPantry.ExternalProductCatalog;

public class GetExternalProductByBarcodeDto
{
    [Required]
    [StringLength(ProductConsts.MaxBarcodeLength)]
    [RegularExpression("^[0-9]{1,32}$")]
    public string Barcode { get; set; } = string.Empty;
}

