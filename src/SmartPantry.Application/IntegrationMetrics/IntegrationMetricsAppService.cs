using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Permissions;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;

namespace SmartPantry.IntegrationMetrics;

[Authorize(SmartPantryPermissions.IntegrationMetrics.Default)]
public class IntegrationMetricsAppService : SmartPantryAppService, IIntegrationMetricsAppService
{
    private readonly IRepository<ExternalApiCallLog, Guid> _callLogRepository;

    public IntegrationMetricsAppService(IRepository<ExternalApiCallLog, Guid> callLogRepository)
    {
        _callLogRepository = callLogRepository;
    }

    public async Task<IntegrationMetricsSummaryDto> GetSummaryAsync(GetIntegrationMetricsInput input)
    {
        input ??= new GetIntegrationMetricsInput();

        var toUtc = input.ToUtc.HasValue ? NormalizeQueryTime(input.ToUtc.Value) : Clock.Now;
        var defaultFromUtc = toUtc > DateTime.MinValue.AddDays(7)
            ? toUtc.AddDays(-7)
            : DateTime.MinValue;
        var fromUtc = input.FromUtc.HasValue ? NormalizeQueryTime(input.FromUtc.Value) : defaultFromUtc;

        if (fromUtc > toUtc)
        {
            throw new BusinessException(
                "SmartPantry:IntegrationMetrics:InvalidDateRange",
                "La fecha inicial no puede ser posterior a la fecha final.");
        }

        var queryable = await _callLogRepository.GetQueryableAsync();
        var records = await AsyncExecuter.ToListAsync(
            queryable
                .Where(x => x.CreationTime >= fromUtc && x.CreationTime <= toUtc)
                .Select(x => new
                {
                    x.OperationType,
                    x.OutcomeStatus,
                    x.DurationMs
                }));

        var totalCalls = records.Count;
        if (totalCalls == 0)
        {
            return new IntegrationMetricsSummaryDto
            {
                FromUtc = fromUtc,
                ToUtc = toUtc,
                TotalCalls = 0,
                SuccessfulCalls = 0,
                NotFoundCalls = 0,
                RateLimitedCalls = 0,
                ServiceUnavailableCalls = 0,
                AverageDurationMs = 0,
                MaxDurationMs = 0,
                ByOperation = new List<OperationMetricSummaryDto>()
            };
        }

        var notFoundCalls = records.Count(x => x.OutcomeStatus == ExternalApiConsts.Outcomes.NotFound);
        var rateLimitedCalls = records.Count(x => x.OutcomeStatus == ExternalApiConsts.Outcomes.RateLimitExceeded);
        var serviceUnavailableCalls = records.Count(x => x.OutcomeStatus == ExternalApiConsts.Outcomes.ServiceUnavailable);
        var successfulCalls = totalCalls - rateLimitedCalls - serviceUnavailableCalls;

        var averageDurationMs = Math.Round(records.Average(x => x.DurationMs), 1);
        var maxDurationMs = records.Max(x => x.DurationMs);

        var byOperation = records
            .GroupBy(x => x.OperationType)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var groupTotal = g.Count();
                var groupErrors = g.Count(x =>
                    x.OutcomeStatus == ExternalApiConsts.Outcomes.RateLimitExceeded ||
                    x.OutcomeStatus == ExternalApiConsts.Outcomes.ServiceUnavailable);

                return new OperationMetricSummaryDto
                {
                    OperationType = g.Key,
                    TotalCalls = groupTotal,
                    ErrorRatePercent = Math.Round(100.0 * groupErrors / groupTotal, 1),
                    AverageDurationMs = Math.Round(g.Average(x => x.DurationMs), 1)
                };
            })
            .ToList();

        return new IntegrationMetricsSummaryDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalCalls = totalCalls,
            SuccessfulCalls = successfulCalls,
            NotFoundCalls = notFoundCalls,
            RateLimitedCalls = rateLimitedCalls,
            ServiceUnavailableCalls = serviceUnavailableCalls,
            AverageDurationMs = averageDurationMs,
            MaxDurationMs = maxDurationMs,
            ByOperation = byOperation
        };
    }

    private DateTime NormalizeQueryTime(DateTime value)
    {
        if (Clock.Kind == DateTimeKind.Utc)
        {
            return Clock.Normalize(value);
        }

        return value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : value;
    }
}
