using System;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Xunit;

namespace SmartPantry.EntityFrameworkCore.Domains;

[Collection(SmartPantryTestConsts.CollectionDefinitionName)]
public class EfCoreExternalApiCallLoggerTests : SmartPantryEntityFrameworkCoreTestBase
{
    private readonly IExternalApiCallLogger _callLogger;
    private readonly IRepository<ExternalApiCallLog, Guid> _logRepository;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public EfCoreExternalApiCallLoggerTests()
    {
        _callLogger = GetRequiredService<IExternalApiCallLogger>();
        _logRepository = GetRequiredService<IRepository<ExternalApiCallLog, Guid>>();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
    }

    [Fact]
    public async Task Should_Persist_Telemetry_Logs_For_Success_And_Failure_Scenarios()
    {
        await _callLogger.LogCallAsync(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.Found, 200, 310, 13);
        await _callLogger.LogCallAsync(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.NotFound, 404, 140, 13);
        await _callLogger.LogCallAsync(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.RateLimitExceeded, 429, 85, 13);
        await _callLogger.LogCallAsync(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.ServiceUnavailable, 503, 420, 13);
        await _callLogger.LogCallAsync(ExternalApiConsts.Operations.TextSearch, ExternalApiConsts.Outcomes.ServiceUnavailable, null, 15000, 11);

        await WithUnitOfWorkAsync(async () =>
        {
            var logs = await _logRepository.GetListAsync();

            logs.Count.ShouldBe(5);
            logs.ShouldContain(x => x.OperationType == ExternalApiConsts.Operations.BarcodeLookup && x.OutcomeStatus == ExternalApiConsts.Outcomes.Found && x.HttpStatusCode == 200 && x.DurationMs == 310);
            logs.ShouldContain(x => x.OperationType == ExternalApiConsts.Operations.BarcodeLookup && x.OutcomeStatus == ExternalApiConsts.Outcomes.NotFound && x.HttpStatusCode == 404 && x.DurationMs == 140);
            logs.ShouldContain(x => x.OperationType == ExternalApiConsts.Operations.BarcodeLookup && x.OutcomeStatus == ExternalApiConsts.Outcomes.RateLimitExceeded && x.HttpStatusCode == 429 && x.DurationMs == 85);
            logs.ShouldContain(x => x.OperationType == ExternalApiConsts.Operations.BarcodeLookup && x.OutcomeStatus == ExternalApiConsts.Outcomes.ServiceUnavailable && x.HttpStatusCode == 503 && x.DurationMs == 420);
            logs.ShouldContain(x => x.OperationType == ExternalApiConsts.Operations.TextSearch && x.OutcomeStatus == ExternalApiConsts.Outcomes.ServiceUnavailable && x.HttpStatusCode == null && x.DurationMs == 15000);
        });
    }

    [Fact]
    public async Task Should_Persist_Telemetry_Even_When_Outer_Operation_Throws()
    {
        await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            using var outerUow = _unitOfWorkManager.Begin(requiresNew: true);
            await _callLogger.LogCallAsync(
                ExternalApiConsts.Operations.BarcodeLookup,
                ExternalApiConsts.Outcomes.RateLimitExceeded,
                httpStatusCode: 429,
                durationMs: 75,
                queryTermLength: 13);

            throw new InvalidOperationException("Simulated failure after external API call");
        });

        await WithUnitOfWorkAsync(async () =>
        {
            var logs = await _logRepository.GetListAsync();
            var saved = logs.SingleOrDefault(x =>
                x.OutcomeStatus == ExternalApiConsts.Outcomes.RateLimitExceeded &&
                x.HttpStatusCode == 429 &&
                x.DurationMs == 75);

            saved.ShouldNotBeNull();
            saved.OperationType.ShouldBe(ExternalApiConsts.Operations.BarcodeLookup);
            saved.QueryTermLength.ShouldBe(13);
        });
    }
}
