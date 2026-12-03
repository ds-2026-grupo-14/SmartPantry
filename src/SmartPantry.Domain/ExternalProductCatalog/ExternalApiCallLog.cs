using System;
using System.Collections.Generic;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;

namespace SmartPantry.ExternalProductCatalog;

public class ExternalApiCallLog : CreationAuditedAggregateRoot<Guid>
{
    private static readonly HashSet<string> AllowedOperations = new(StringComparer.Ordinal)
    {
        ExternalApiConsts.Operations.BarcodeLookup,
        ExternalApiConsts.Operations.TextSearch
    };

    private static readonly HashSet<string> AllowedOutcomes = new(StringComparer.Ordinal)
    {
        ExternalApiConsts.Outcomes.Found,
        ExternalApiConsts.Outcomes.NotFound,
        ExternalApiConsts.Outcomes.RateLimitExceeded,
        ExternalApiConsts.Outcomes.ServiceUnavailable
    };

    public string OperationType { get; private set; } = string.Empty;
    public string OutcomeStatus { get; private set; } = string.Empty;
    public int? HttpStatusCode { get; private set; }
    public int DurationMs { get; private set; }
    public int QueryTermLength { get; private set; }

    protected ExternalApiCallLog()
    {
    }

    public ExternalApiCallLog(
        Guid id,
        string operationType,
        string outcomeStatus,
        int? httpStatusCode,
        int durationMs,
        int queryTermLength) : base(id)
    {
        SetOperationType(operationType);
        SetOutcomeStatus(outcomeStatus);
        SetHttpStatusCode(httpStatusCode);
        SetDurationMs(durationMs);
        SetQueryTermLength(queryTermLength);
    }

    private void SetOperationType(string operationType)
    {
        var normalized = operationType?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Length > ExternalApiConsts.MaxOperationTypeLength ||
            !AllowedOperations.Contains(normalized))
        {
            throw new BusinessException(
                "SmartPantry:ExternalApiCallLog:InvalidOperationType",
                "El tipo de operación externa no es válido.");
        }

        OperationType = normalized;
    }

    private void SetOutcomeStatus(string outcomeStatus)
    {
        var normalized = outcomeStatus?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Length > ExternalApiConsts.MaxOutcomeStatusLength ||
            !AllowedOutcomes.Contains(normalized))
        {
            throw new BusinessException(
                "SmartPantry:ExternalApiCallLog:InvalidOutcomeStatus",
                "El estado de resultado de la llamada externa no es válido.");
        }

        OutcomeStatus = normalized;
    }

    private void SetHttpStatusCode(int? httpStatusCode)
    {
        if (httpStatusCode.HasValue && (httpStatusCode.Value < 100 || httpStatusCode.Value > 599))
        {
            throw new BusinessException(
                "SmartPantry:ExternalApiCallLog:InvalidHttpStatusCode",
                "El código de estado HTTP debe estar entre 100 y 599.");
        }

        HttpStatusCode = httpStatusCode;
    }

    private void SetDurationMs(int durationMs)
    {
        if (durationMs < 0)
        {
            throw new BusinessException(
                "SmartPantry:ExternalApiCallLog:NegativeDuration",
                "La duración en milisegundos no puede ser negativa.");
        }

        DurationMs = durationMs;
    }

    private void SetQueryTermLength(int queryTermLength)
    {
        if (queryTermLength < 0)
        {
            throw new BusinessException(
                "SmartPantry:ExternalApiCallLog:NegativeQueryLength",
                "La longitud del término consultado no puede ser negativa.");
        }

        QueryTermLength = queryTermLength;
    }
}
