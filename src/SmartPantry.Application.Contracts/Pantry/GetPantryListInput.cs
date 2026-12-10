using SmartPantry.Products;
using Volo.Abp.Application.Dtos;

namespace SmartPantry.Pantry;

public class GetPantryListInput : PagedAndSortedResultRequestDto
{
    public ItemCategory? Category { get; set; }
    public PantryItemState? State { get; set; }
    public bool? IsExpired { get; set; }
}
