using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;

namespace SmartPantry.Pantry;

public class PantryItemWarning : AuditedAggregateRoot<Guid>
{
    public Guid PantryItemId { get; private set; }
    public string WarningType { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    // Parameterless constructor required by Entity Framework Core
    protected PantryItemWarning()
    {
    }

    public PantryItemWarning(
        Guid id,
        Guid pantryItemId,
        string warningType,
        string message,
        bool isActive = true) : base(id)
    {
        if (pantryItemId == Guid.Empty)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemWarningInvalidPantryItemId);
        }

        var normalizedWarningType = warningType?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedWarningType) ||
            normalizedWarningType.Length > PantryWarningConsts.MaxWarningTypeLength)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemWarningInvalidType);
        }

        PantryItemId = pantryItemId;
        WarningType = normalizedWarningType;
        UpdateMessage(message);
        IsActive = isActive;
    }

    public void UpdateMessage(string message)
    {
        var normalizedMessage = message?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedMessage) ||
            normalizedMessage.Length > PantryWarningConsts.MaxMessageLength)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemWarningInvalidMessage);
        }

        Message = normalizedMessage;
    }

    public void Deactivate()
    {
        IsActive = false;
    }

    public void Reactivate(string message)
    {
        UpdateMessage(message);
        IsActive = true;
    }
}

