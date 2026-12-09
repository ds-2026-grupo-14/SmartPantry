using System;
using System.Collections.Generic;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Timing;

namespace SmartPantry.Pantry;

public class PantryItemDto : AuditedEntityDto<Guid>
{
    public Guid UserId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal? Quantity { get; set; }
    public string? Unit { get; set; }

    [DisableDateTimeNormalization]
    public DateTime? ExpirationDate { get; set; }

    [DisableDateTimeNormalization]
    public DateTime? ConsumedDate { get; set; }
    public PantryItemState State { get; set; }
    public string? PrivateNotes { get; set; }
    public bool IsExpired { get; set; }
    public bool IsExpiringSoon { get; set; }
    public List<PantryWarningDto> ActiveWarnings { get; set; } = new();
}
