using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Guids;
using Volo.Abp.Uow;
using Xunit;

namespace SmartPantry.ExternalProductCatalog;

public class ExternalApiCallLoggerTests
{
    private readonly IRepository<ExternalApiCallLog, Guid> _mockRepository;
    private readonly IUnitOfWorkManager _mockUnitOfWorkManager;
    private readonly IUnitOfWork _mockUnitOfWork;
    private readonly IGuidGenerator _mockGuidGenerator;
    private readonly ExternalApiCallLogger _logger;

    public ExternalApiCallLoggerTests()
    {
        _mockRepository = Substitute.For<IRepository<ExternalApiCallLog, Guid>>();
        _mockUnitOfWorkManager = Substitute.For<IUnitOfWorkManager>();
        _mockUnitOfWork = Substitute.For<IUnitOfWork>();
        _mockGuidGenerator = Substitute.For<IGuidGenerator>();

        _mockUnitOfWorkManager
            .Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>())
            .Returns(_mockUnitOfWork);

        _logger = new ExternalApiCallLogger(
            _mockRepository,
            _mockUnitOfWorkManager,
            _mockGuidGenerator);
    }

    [Fact]
    public async Task Should_Log_Found_Call_In_New_Transactional_UnitOfWork()
    {
        var expectedId = Guid.NewGuid();
        _mockGuidGenerator.Create().Returns(expectedId);

        ExternalApiCallLog? capturedLog = null;
        _mockRepository
            .InsertAsync(
                Arg.Do<ExternalApiCallLog>(log => capturedLog = log),
                autoSave: true,
                cancellationToken: Arg.Any<CancellationToken>())
            .Returns(callInfo => callInfo.Arg<ExternalApiCallLog>());

        await _logger.LogCallAsync(
            ExternalApiConsts.Operations.BarcodeLookup,
            ExternalApiConsts.Outcomes.Found,
            httpStatusCode: 200,
            durationMs: 245,
            queryTermLength: 13);

        _mockUnitOfWorkManager.Received(1).Begin(
            Arg.Is<AbpUnitOfWorkOptions>(o => o.IsTransactional),
            requiresNew: true);

        capturedLog.ShouldNotBeNull();
        capturedLog.Id.ShouldBe(expectedId);
        capturedLog.OperationType.ShouldBe(ExternalApiConsts.Operations.BarcodeLookup);
        capturedLog.OutcomeStatus.ShouldBe(ExternalApiConsts.Outcomes.Found);
        capturedLog.HttpStatusCode.ShouldBe(200);
        capturedLog.DurationMs.ShouldBe(245);
        capturedLog.QueryTermLength.ShouldBe(13);

        await _mockUnitOfWork.Received(1).CompleteAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.NotFound, 404, 180, 13)]
    [InlineData(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.RateLimitExceeded, 429, 95, 13)]
    [InlineData(ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.ServiceUnavailable, 503, 520, 13)]
    [InlineData(ExternalApiConsts.Operations.TextSearch, ExternalApiConsts.Outcomes.ServiceUnavailable, null, 15000, 8)]
    public async Task Should_Log_NotFound_And_Failure_Outcomes_Correctly(
        string operationType,
        string outcomeStatus,
        int? httpStatusCode,
        int durationMs,
        int queryTermLength)
    {
        _mockGuidGenerator.Create().Returns(Guid.NewGuid());

        ExternalApiCallLog? capturedLog = null;
        _mockRepository
            .InsertAsync(
                Arg.Do<ExternalApiCallLog>(log => capturedLog = log),
                autoSave: true,
                cancellationToken: Arg.Any<CancellationToken>())
            .Returns(callInfo => callInfo.Arg<ExternalApiCallLog>());

        await _logger.LogCallAsync(
            operationType,
            outcomeStatus,
            httpStatusCode,
            durationMs,
            queryTermLength);

        capturedLog.ShouldNotBeNull();
        capturedLog.OperationType.ShouldBe(operationType);
        capturedLog.OutcomeStatus.ShouldBe(outcomeStatus);
        capturedLog.HttpStatusCode.ShouldBe(httpStatusCode);
        capturedLog.DurationMs.ShouldBe(durationMs);
        capturedLog.QueryTermLength.ShouldBe(queryTermLength);

        await _mockUnitOfWork.Received(1).CompleteAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_Reject_Invalid_Telemetry_Without_Starting_UnitOfWork()
    {
        _mockGuidGenerator.Create().Returns(Guid.NewGuid());

        var ex = await Should.ThrowAsync<BusinessException>(async () =>
        {
            await _logger.LogCallAsync(
                "InvalidOp",
                ExternalApiConsts.Outcomes.Found,
                httpStatusCode: 200,
                durationMs: 100,
                queryTermLength: 5);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidOperationType");

        _mockUnitOfWorkManager.DidNotReceive().Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>());
        await _mockRepository.DidNotReceive().InsertAsync(
            Arg.Any<ExternalApiCallLog>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }
}
