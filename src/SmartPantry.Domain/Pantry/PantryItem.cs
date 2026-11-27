using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;

namespace SmartPantry.Pantry;

public class PantryItem : AuditedAggregateRoot<Guid>
{
    public Guid UserId { get; private set; }
    public Guid ProductId { get; private set; }
    public PantryItemState State { get; private set; }
    public DateTime? ExpirationDate { get; private set; }
    public decimal? Quantity { get; private set; }
    public string? Unit { get; private set; }
    public string? PrivateNotes { get; private set; }

    // Parameterless constructor required by Entity Framework Core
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
        string? privateNotes = null) : base(id)
    {
        if (userId == Guid.Empty)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidUserId);
        }

        if (productId == Guid.Empty)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidProductId);
        }

        if (!Enum.IsDefined(typeof(PantryItemState), state))
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidState);
        }

        UserId = userId;
        ProductId = productId;
        State = state;
        SetExpirationDate(expirationDate);
        SetQuantity(quantity);
        SetUnit(unit);
        SetPrivateNotes(privateNotes);
    }

    public void SetExpirationDate(DateTime? expirationDate)
    {
        if (!expirationDate.HasValue)
        {
            ExpirationDate = null;
            return;
        }

        var date = expirationDate.Value;
        if (date.Year < PantryConsts.MinExpirationYear || date.Year > PantryConsts.MaxExpirationYear)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidExpirationDate);
        }

        ExpirationDate = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
    }

    public void SetQuantity(decimal? quantity)
    {
        if (quantity.HasValue)
        {
            if (quantity.Value < 0)
            {
                throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemNegativeQuantity);
            }

            if (quantity.Value > PantryConsts.MaxQuantity)
            {
                throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemQuantityTooLarge);
            }
        }

        Quantity = quantity;
    }

    public void SetUnit(string? unit)
    {
        var normalized = unit?.Trim();
        if (!string.IsNullOrEmpty(normalized) && normalized.Length > PantryConsts.MaxUnitLength)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemUnitTooLong);
        }

        Unit = string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    public void SetPrivateNotes(string? notes)
    {
        var normalized = notes?.Trim();
        if (!string.IsNullOrEmpty(normalized) && normalized.Length > PantryConsts.MaxPrivateNotesLength)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemNotesTooLong);
        }

        PrivateNotes = string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    public void Consume()
    {
        if (State == PantryItemState.Consumed)
        {
            return;
        }

        if (State == PantryItemState.Discarded)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidStateTransition);
        }

        State = PantryItemState.Consumed;
    }

    public void Discard()
    {
        if (State == PantryItemState.Discarded)
        {
            return;
        }

        if (State == PantryItemState.Consumed)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemInvalidStateTransition);
        }

        State = PantryItemState.Discarded;
    }

    public void SetActive()
    {
        State = PantryItemState.Active;
    }
}
