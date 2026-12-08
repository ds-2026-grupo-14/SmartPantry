using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;
using Volo.Abp.Timing;

namespace SmartPantry.Pantry;

public class PantryItem : AuditedAggregateRoot<Guid>
{
    public Guid UserId { get; private set; }
    public Guid ProductId { get; private set; }
    public PantryItemState State { get; private set; }

    [DisableDateTimeNormalization]
    public DateTime? ExpirationDate { get; private set; }

    public decimal? Quantity { get; private set; }
    public string? Unit { get; private set; }
    public string? PrivateNotes { get; private set; }

    [DisableDateTimeNormalization]
    public DateTime? ConsumedDate { get; private set; }

    // Constructor sin parámetros requerido por Entity Framework Core
    protected PantryItem()
    {
    }

    public PantryItem(
        Guid id,
        Guid userId,
        Guid productId,
        DateTime? expirationDate = null,
        PantryItemState state = PantryItemState.Active,
        decimal? quantity = null,
        string? unit = null,
        string? privateNotes = null,
        DateTime? consumedDate = null) : base(id)
    {
        if (userId == Guid.Empty)
        {
            throw new BusinessException("SmartPantry:PantryItem:InvalidUserId", "El UserId no puede ser vacío.");
        }

        if (productId == Guid.Empty)
        {
            throw new BusinessException("SmartPantry:PantryItem:InvalidProductId", "El ProductId no puede ser vacío.");
        }

        if (!Enum.IsDefined(typeof(PantryItemState), state))
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.InvalidPantryItemState, "El estado del ítem de despensa no es válido.");
        }

        UserId = userId;
        ProductId = productId;
        SetExpirationDate(expirationDate);
        State = state;
        SetQuantity(quantity);
        SetUnit(unit);
        SetPrivateNotes(privateNotes);
        if (state == PantryItemState.Consumed && consumedDate.HasValue)
        {
            ValidateConsumedDate(consumedDate.Value);
            ConsumedDate = consumedDate.Value.Date;
        }
    }

    public void UpdateDetails(
        decimal? quantity,
        string? unit,
        DateTime? expirationDate,
        string? privateNotes)
    {
        ValidateQuantity(quantity);

        var normalizedUnit = unit?.Trim();
        if (!string.IsNullOrEmpty(normalizedUnit) && normalizedUnit.Length > PantryConsts.MaxUnitLength)
        {
            throw new BusinessException("SmartPantry:PantryItem:UnitTooLong", $"La unidad no puede superar los {PantryConsts.MaxUnitLength} caracteres.");
        }

        if (expirationDate.HasValue)
        {
            ValidateCalendarYear(
                expirationDate.Value,
                "SmartPantry:PantryItem:InvalidExpirationDate",
                "La fecha de vencimiento debe ser una fecha válida del calendario.");
        }

        var normalizedNotes = privateNotes?.Trim();
        if (!string.IsNullOrEmpty(normalizedNotes) && normalizedNotes.Length > PantryConsts.MaxPrivateNotesLength)
        {
            throw new BusinessException("SmartPantry:PantryItem:NotesTooLong", $"La nota privada no puede superar los {PantryConsts.MaxPrivateNotesLength} caracteres.");
        }

        Quantity = quantity;
        Unit = string.IsNullOrEmpty(normalizedUnit) ? null : normalizedUnit;
        ExpirationDate = expirationDate?.Date;
        PrivateNotes = string.IsNullOrEmpty(normalizedNotes) ? null : normalizedNotes;
    }

    public void SetExpirationDate(DateTime? expirationDate)
    {
        if (expirationDate.HasValue)
        {
            ValidateCalendarYear(
                expirationDate.Value,
                "SmartPantry:PantryItem:InvalidExpirationDate",
                "La fecha de vencimiento debe ser una fecha válida del calendario.");
            ExpirationDate = expirationDate.Value.Date;
        }
        else
        {
            ExpirationDate = null;
        }
    }

    public void SetQuantity(decimal? quantity)
    {
        ValidateQuantity(quantity);
        Quantity = quantity;
    }

    private static void ValidateQuantity(decimal? quantity)
    {
        if (!quantity.HasValue)
        {
            return;
        }

        if (quantity.Value < PantryConsts.MinPositiveQuantityDecimal)
        {
            throw new BusinessException("SmartPantry:PantryItem:InvalidQuantity", "La cantidad debe ser mayor a 0.");
        }

        if (quantity.Value > PantryConsts.MaxQuantityDecimal)
        {
            throw new BusinessException(
                "SmartPantry:PantryItem:InvalidQuantity",
                $"La cantidad no puede superar {PantryConsts.MaxQuantityDecimal}.");
        }
    }

    public void SetUnit(string? unit)
    {
        var normalized = unit?.Trim();
        if (!string.IsNullOrEmpty(normalized) && normalized.Length > PantryConsts.MaxUnitLength)
        {
            throw new BusinessException("SmartPantry:PantryItem:UnitTooLong", $"La unidad no puede superar los {PantryConsts.MaxUnitLength} caracteres.");
        }
        Unit = string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    public void SetPrivateNotes(string? notes)
    {
        var normalized = notes?.Trim();
        if (!string.IsNullOrEmpty(normalized) && normalized.Length > PantryConsts.MaxPrivateNotesLength)
        {
            throw new BusinessException("SmartPantry:PantryItem:NotesTooLong", $"La nota privada no puede superar los {PantryConsts.MaxPrivateNotesLength} caracteres.");
        }
        PrivateNotes = string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    public void Consume(DateTime? consumedDate = null)
    {
        if (consumedDate.HasValue)
        {
            ValidateConsumedDate(consumedDate.Value);
            ConsumedDate = consumedDate.Value.Date;
        }
        else
        {
            ConsumedDate = null;
        }
        State = PantryItemState.Consumed;
    }

    public void Discard()
    {
        ConsumedDate = null;
        State = PantryItemState.Discarded;
    }

    public void SetActive()
    {
        ConsumedDate = null;
        State = PantryItemState.Active;
    }

    private static void ValidateConsumedDate(DateTime consumedDate)
    {
        ValidateCalendarYear(
            consumedDate,
            "SmartPantry:PantryItem:InvalidConsumedDate",
            "La fecha de consumo debe ser una fecha válida del calendario.");
    }

    private static void ValidateCalendarYear(DateTime date, string errorCode, string errorMessage)
    {
        if (date.Year < PantryConsts.MinCalendarYear || date.Year > PantryConsts.MaxCalendarYear)
        {
            throw new BusinessException(errorCode, errorMessage);
        }
    }
}
