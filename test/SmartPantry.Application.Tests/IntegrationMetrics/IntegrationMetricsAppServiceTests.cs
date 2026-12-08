using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Permissions;
using Volo.Abp;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Modularity;
using Xunit;

namespace SmartPantry.IntegrationMetrics;

public abstract class IntegrationMetricsAppServiceTests<TStartupModule> : SmartPantryApplicationTestBase<TStartupModule>
    where TStartupModule : IAbpModule
{
    private readonly IIntegrationMetricsAppService _metricsAppService;
    private readonly IRepository<ExternalApiCallLog, Guid> _callLogRepository;
    private readonly IPermissionDefinitionManager _permissionDefinitionManager;
    private readonly IPermissionStore _permissionStore;
    private readonly IdentityUserManager _userManager;

    protected IntegrationMetricsAppServiceTests()
    {
        _metricsAppService = GetRequiredService<IIntegrationMetricsAppService>();
        _callLogRepository = GetRequiredService<IRepository<ExternalApiCallLog, Guid>>();
        _permissionDefinitionManager = GetRequiredService<IPermissionDefinitionManager>();
        _permissionStore = GetRequiredService<IPermissionStore>();
        _userManager = GetRequiredService<IdentityUserManager>();
    }

    [Fact]
    public async Task Should_Return_Zeroes_When_No_Logs_Exist_In_Range()
    {
        var summary = await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput());

        summary.TotalCalls.ShouldBe(0);
        summary.SuccessfulCalls.ShouldBe(0);
        summary.NotFoundCalls.ShouldBe(0);
        summary.RateLimitedCalls.ShouldBe(0);
        summary.ServiceUnavailableCalls.ShouldBe(0);
        summary.AverageDurationMs.ShouldBe(0);
        summary.MaxDurationMs.ShouldBe(0);
        summary.ByOperation.ShouldBeEmpty();
        summary.FromUtc.ShouldBeLessThanOrEqualTo(summary.ToUtc);
    }

    [Fact]
    public async Task Should_Calculate_Exact_Aggregations_And_Operation_Breakdown()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await _callLogRepository.InsertAsync(new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.Found, 200, 200, 13), autoSave: true);
            await _callLogRepository.InsertAsync(new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.NotFound, 404, 100, 13), autoSave: true);
            await _callLogRepository.InsertAsync(new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.RateLimitExceeded, 429, 50, 13), autoSave: true);
            await _callLogRepository.InsertAsync(new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.TextSearch, ExternalApiConsts.Outcomes.Found, 200, 400, 8), autoSave: true);
            await _callLogRepository.InsertAsync(new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.TextSearch, ExternalApiConsts.Outcomes.ServiceUnavailable, 503, 1000, 8), autoSave: true);
        });

        var summary = await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput
        {
            FromUtc = DateTime.UtcNow.AddHours(-1),
            ToUtc = DateTime.UtcNow.AddHours(1)
        });

        summary.TotalCalls.ShouldBe(5);
        summary.SuccessfulCalls.ShouldBe(3);
        summary.NotFoundCalls.ShouldBe(1);
        summary.RateLimitedCalls.ShouldBe(1);
        summary.ServiceUnavailableCalls.ShouldBe(1);
        summary.AverageDurationMs.ShouldBe(350.0);
        summary.MaxDurationMs.ShouldBe(1000);

        summary.ByOperation.Count.ShouldBe(2);

        var barcodeMetrics = summary.ByOperation.Single(x => x.OperationType == ExternalApiConsts.Operations.BarcodeLookup);
        barcodeMetrics.TotalCalls.ShouldBe(3);
        barcodeMetrics.ErrorRatePercent.ShouldBe(33.3);
        barcodeMetrics.AverageDurationMs.ShouldBe(116.7);

        var textSearchMetrics = summary.ByOperation.Single(x => x.OperationType == ExternalApiConsts.Operations.TextSearch);
        textSearchMetrics.TotalCalls.ShouldBe(2);
        textSearchMetrics.ErrorRatePercent.ShouldBe(50.0);
        textSearchMetrics.AverageDurationMs.ShouldBe(700.0);
    }

    [Fact]
    public async Task Should_Filter_Logs_By_Date_Range()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await _callLogRepository.InsertAsync(
                new ExternalApiCallLog(Guid.NewGuid(), ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.Found, 200, 250, 13),
                autoSave: true);
        });

        var futureSummary = await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput
        {
            FromUtc = DateTime.UtcNow.AddDays(5),
            ToUtc = DateTime.UtcNow.AddDays(6)
        });

        futureSummary.TotalCalls.ShouldBe(0);
        futureSummary.ByOperation.ShouldBeEmpty();
    }

    [Fact]
    public async Task Should_Throw_BusinessException_When_FromUtc_Is_After_ToUtc()
    {
        var now = DateTime.UtcNow;

        var ex = await Should.ThrowAsync<BusinessException>(async () =>
        {
            await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput
            {
                FromUtc = now.AddDays(1),
                ToUtc = now
            });
        });

        ex.Code.ShouldBe("SmartPantry:IntegrationMetrics:InvalidDateRange");
    }

    [Fact]
    public async Task Should_Require_IntegrationMetrics_Permission_And_Grant_Only_To_Admin_Role()
    {
        var authorizeAttr = typeof(IntegrationMetricsAppService).GetCustomAttribute<AuthorizeAttribute>();
        authorizeAttr.ShouldNotBeNull();
        authorizeAttr.Policy.ShouldBe(SmartPantryPermissions.IntegrationMetrics.Default);

        var permissionDefinition = await _permissionDefinitionManager.GetOrNullAsync(SmartPantryPermissions.IntegrationMetrics.Default);
        permissionDefinition.ShouldNotBeNull();
        permissionDefinition.Name.ShouldBe(SmartPantryPermissions.IntegrationMetrics.Default);

        await WithUnitOfWorkAsync(async () =>
        {
            var adminRoleGranted = await _permissionStore.IsGrantedAsync(
                SmartPantryPermissions.IntegrationMetrics.Default,
                RolePermissionValueProvider.ProviderName,
                "admin");
            adminRoleGranted.ShouldBeTrue();

            var standardUser = await _userManager.FindByNameAsync("user");
            standardUser.ShouldNotBeNull();

            var userDirectGranted = await _permissionStore.IsGrantedAsync(
                SmartPantryPermissions.IntegrationMetrics.Default,
                UserPermissionValueProvider.ProviderName,
                standardUser.Id.ToString());
            userDirectGranted.ShouldBeFalse();

            var standardUserRoles = await _userManager.GetRolesAsync(standardUser);
            foreach (var role in standardUserRoles)
            {
                var roleGranted = await _permissionStore.IsGrantedAsync(
                    SmartPantryPermissions.IntegrationMetrics.Default,
                    RolePermissionValueProvider.ProviderName,
                    role);
                roleGranted.ShouldBeFalse();
            }
        });
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1, 3)]
    public async Task Should_Clamp_FromUtc_When_ToUtc_Is_Near_DateTime_MinValue_And_FromUtc_Is_Null(
        int year,
        int month,
        int day)
    {
        var toUtc = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);

        var summary = await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput
        {
            FromUtc = null,
            ToUtc = toUtc
        });

        summary.TotalCalls.ShouldBe(0);
        summary.FromUtc.ShouldBe(DateTime.MinValue);
        summary.ToUtc.ShouldBeGreaterThanOrEqualTo(summary.FromUtc);
    }
}
