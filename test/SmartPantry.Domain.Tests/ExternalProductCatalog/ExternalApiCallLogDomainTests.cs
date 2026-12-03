using System;
using Shouldly;
using Volo.Abp;
using Xunit;

namespace SmartPantry.ExternalProductCatalog;

public class ExternalApiCallLogDomainTests
{
    [Fact]
    public void Should_Create_Valid_BarcodeLookup_Log()
    {
        var id = Guid.NewGuid();

        var log = new ExternalApiCallLog(
            id,
            ExternalApiConsts.Operations.BarcodeLookup,
            ExternalApiConsts.Outcomes.Found,
            httpStatusCode: 200,
            durationMs: 320,
            queryTermLength: 13);

        log.Id.ShouldBe(id);
        log.OperationType.ShouldBe(ExternalApiConsts.Operations.BarcodeLookup);
        log.OutcomeStatus.ShouldBe(ExternalApiConsts.Outcomes.Found);
        log.HttpStatusCode.ShouldBe(200);
        log.DurationMs.ShouldBe(320);
        log.QueryTermLength.ShouldBe(13);
    }

    [Fact]
    public void Should_Create_Valid_TextSearch_Log_Without_HttpStatusCode()
    {
        var id = Guid.NewGuid();

        var log = new ExternalApiCallLog(
            id,
            ExternalApiConsts.Operations.TextSearch,
            ExternalApiConsts.Outcomes.ServiceUnavailable,
            httpStatusCode: null,
            durationMs: 0,
            queryTermLength: 0);

        log.Id.ShouldBe(id);
        log.OperationType.ShouldBe(ExternalApiConsts.Operations.TextSearch);
        log.OutcomeStatus.ShouldBe(ExternalApiConsts.Outcomes.ServiceUnavailable);
        log.HttpStatusCode.ShouldBeNull();
        log.DurationMs.ShouldBe(0);
        log.QueryTermLength.ShouldBe(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UnknownOp")]
    public void Should_Reject_Empty_Or_Unknown_OperationType(string invalidOperationType)
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new ExternalApiCallLog(
                Guid.NewGuid(),
                invalidOperationType,
                ExternalApiConsts.Outcomes.Found,
                httpStatusCode: 200,
                durationMs: 100,
                queryTermLength: 10);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidOperationType");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("InvalidStatus")]
    public void Should_Reject_Empty_Or_Unknown_OutcomeStatus(string invalidOutcomeStatus)
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new ExternalApiCallLog(
                Guid.NewGuid(),
                ExternalApiConsts.Operations.BarcodeLookup,
                invalidOutcomeStatus,
                httpStatusCode: 200,
                durationMs: 100,
                queryTermLength: 10);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidOutcomeStatus");
    }

    [Fact]
    public void Should_Reject_Negative_DurationMs()
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new ExternalApiCallLog(
                Guid.NewGuid(),
                ExternalApiConsts.Operations.BarcodeLookup,
                ExternalApiConsts.Outcomes.Found,
                httpStatusCode: 200,
                durationMs: -1,
                queryTermLength: 10);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:NegativeDuration");
    }

    [Fact]
    public void Should_Reject_Negative_QueryTermLength()
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new ExternalApiCallLog(
                Guid.NewGuid(),
                ExternalApiConsts.Operations.TextSearch,
                ExternalApiConsts.Outcomes.NotFound,
                httpStatusCode: 404,
                durationMs: 120,
                queryTermLength: -5);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:NegativeQueryLength");
    }

    [Theory]
    [InlineData(99)]
    [InlineData(600)]
    public void Should_Reject_Invalid_HttpStatusCode(int invalidStatusCode)
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new ExternalApiCallLog(
                Guid.NewGuid(),
                ExternalApiConsts.Operations.BarcodeLookup,
                ExternalApiConsts.Outcomes.ServiceUnavailable,
                httpStatusCode: invalidStatusCode,
                durationMs: 150,
                queryTermLength: 8);
        });

        ex.Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidHttpStatusCode");
    }
}
