using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.IntegrationMetrics;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using SmartPantry.Security;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Autofac;
using Volo.Abp.BackgroundJobs;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore.Sqlite;
using Volo.Abp.FeatureManagement;
using Volo.Abp.Identity;
using Volo.Abp.Localization;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;
using Volo.Abp.Threading;
using Volo.Abp.Uow;
using Volo.Abp.Users;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace SmartPantry.EntityFrameworkCore.Security;

/// <summary>
/// Dedicated test module that omits AddAlwaysAllowAuthorization() so real ABP
/// [Authorize] policies, PermissionChecker, and PermissionStore enforcement run end-to-end.
/// </summary>
[DependsOn(
    typeof(AbpAutofacModule),
    typeof(AbpTestBaseModule),
    typeof(AbpAuthorizationModule),
    typeof(AbpBackgroundJobsAbstractionsModule),
    typeof(SmartPantryApplicationModule),
    typeof(SmartPantryEntityFrameworkCoreModule),
    typeof(AbpEntityFrameworkCoreSqliteModule)
)]
public class SmartPantryRealAuthorizationTestModule : AbpModule
{
    private AbpUnitTestSqliteDatabase? _database;

    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        PreConfigure<AbpSqliteOptions>(x => x.BusyTimeout = null);
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        Configure<AbpBackgroundJobOptions>(options =>
        {
            options.IsJobExecutionEnabled = false;
        });

        Configure<FeatureManagementOptions>(options =>
        {
            options.SaveStaticFeaturesToDatabase = false;
            options.IsDynamicFeatureStoreEnabled = false;
        });

        Configure<PermissionManagementOptions>(options =>
        {
            options.SaveStaticPermissionsToDatabase = false;
            options.IsDynamicPermissionStoreEnabled = false;
        });

        context.Services.AddAlwaysDisableUnitOfWorkTransaction();
        ConfigureInMemorySqlite(context.Services);
    }

    private void ConfigureInMemorySqlite(IServiceCollection services)
    {
        _database = new AbpUnitTestSqliteDatabase();
        _database.CreateTables(
            new SmartPantryDbContext(
                new DbContextOptionsBuilder<SmartPantryDbContext>()
                    .UseSqlite(_database.ConnectionString)
                    .Options));

        services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = _database.ConnectionString;
        });

        services.Configure<AbpDbContextOptions>(options =>
        {
            options.Configure(dbContext => dbContext.UseSqlite());
        });
    }

    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        AsyncHelper.RunSync(async () =>
        {
            using var scope = context.ServiceProvider.CreateScope();
            await scope.ServiceProvider
                .GetRequiredService<IDataSeeder>()
                .SeedAsync();
        });
    }

    public override void OnApplicationShutdown(ApplicationShutdownContext context)
    {
        _database?.Dispose();
    }
}

public class EfCoreRealAuthorizationEnforcementTests : SmartPantryTestBase<SmartPantryRealAuthorizationTestModule>
{
    private readonly IPantryAppService _pantryAppService;
    private readonly IProductAppService _productAppService;
    private readonly IDietaryPreferenceAppService _preferenceAppService;
    private readonly IExternalProductCatalogAppService _catalogAppService;
    private readonly IIntegrationMetricsAppService _metricsAppService;
    private readonly IdentityUserManager _userManager;
    private readonly IIdentityUserRepository _identityUserRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly ICurrentPrincipalAccessor _principalAccessor;
    private readonly IExternalProductCatalogClient _externalClient;

    public EfCoreRealAuthorizationEnforcementTests()
    {
        _pantryAppService = GetRequiredService<IPantryAppService>();
        _productAppService = GetRequiredService<IProductAppService>();
        _preferenceAppService = GetRequiredService<IDietaryPreferenceAppService>();
        _catalogAppService = GetRequiredService<IExternalProductCatalogAppService>();
        _metricsAppService = GetRequiredService<IIntegrationMetricsAppService>();
        _userManager = GetRequiredService<IdentityUserManager>();
        _identityUserRepository = GetRequiredService<IIdentityUserRepository>();
        _currentUser = GetRequiredService<ICurrentUser>();
        _productRepository = GetRequiredService<IRepository<Product, Guid>>();
        _principalAccessor = GetRequiredService<ICurrentPrincipalAccessor>();
        _externalClient = GetRequiredService<IExternalProductCatalogClient>();
    }

    protected override void AfterAddApplication(IServiceCollection services)
    {
        base.AfterAddApplication(services);
        services.AddSingleton(Substitute.For<IExternalProductCatalogClient>());
    }

    [Fact]
    public async Task Anonymous_Caller_Should_Be_Rejected_With_AbpAuthorizationException_On_All_AppServices()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        using (_principalAccessor.Change(anonymous))
        {
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _pantryAppService.GetListAsync(new GetPantryListInput()));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _productAppService.GetListAsync(new PagedAndSortedResultRequestDto()));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _productAppService.GetAsync(Guid.NewGuid()));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _productAppService.DeleteAsync(Guid.NewGuid()));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _preferenceAppService.GetMyPreferencesAsync());
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _catalogAppService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto { Barcode = "7790895000997" }));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput()));
        }
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task Standard_User_Should_Access_User_Services_But_Be_Denied_IntegrationMetrics(string cultureName)
    {
        var standardUser = await WithUnitOfWorkAsync(() => _userManager.FindByNameAsync("user"));
        standardUser.ShouldNotBeNull();

        _externalClient.GetByBarcodeAsync("7790895000997").Returns(new ExternalProductDto
        {
            Barcode = "7790895000997",
            Name = "Yogur",
            Brand = "Test"
        });

        using (CultureHelper.Use(cultureName))
        using (ChangeAuthenticatedUser(standardUser!))
        {
            var pantry = await _pantryAppService.GetListAsync(new GetPantryListInput());
            pantry.ShouldNotBeNull();

            var products = await _productAppService.GetListAsync(new PagedAndSortedResultRequestDto());
            products.ShouldNotBeNull();

            var prefs = await _preferenceAppService.GetMyPreferencesAsync();
            prefs.ShouldNotBeNull();

            var lookup = await _catalogAppService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto
            {
                Barcode = "7790895000997"
            });
            lookup.Status.ShouldBe(ExternalProductQueryStatus.Found);

            // Real RBAC enforcement WITHOUT AddAlwaysAllowAuthorization(): HTTP 403 equivalent
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput()));

            // Standard user cannot edit or delete shared catalog products (SmartPantry.Products.Edit / Delete)
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _productAppService.UpdateAsync(Guid.NewGuid(), new UpdateProductDto
                {
                    Name = "Unauthorized Edit",
                    Category = ItemCategory.Other
                }));
            await Should.ThrowAsync<AbpAuthorizationException>(() =>
                _productAppService.DeleteAsync(Guid.NewGuid()));
        }
    }

    [Fact]
    public async Task Admin_Role_Should_Access_IntegrationMetrics_But_Remain_Blocked_From_Other_Users_Private_Pantry()
    {
        var standardUser = await WithUnitOfWorkAsync(() => _userManager.FindByNameAsync("user"));
        var adminUser = await WithUnitOfWorkAsync(() => _userManager.FindByNameAsync("admin"));
        standardUser.ShouldNotBeNull();
        adminUser.ShouldNotBeNull();

        var product = await WithUnitOfWorkAsync(() => _productRepository.InsertAsync(
            new Product(Guid.NewGuid(), "7799990001112", "Private Pantry Product", ItemCategory.DryGoods),
            autoSave: true));

        PantryItemDto ownerItem;
        using (ChangeAuthenticatedUser(standardUser!))
        {
            ownerItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 3m,
                PrivateNotes = "Strictly private note"
            });
        }

        var adminRoles = await WithUnitOfWorkAsync(() => _userManager.GetRolesAsync(adminUser!));
        adminRoles.ShouldContain("admin");

        using (ChangeAuthenticatedUser(adminUser!, adminRoles))
        {
            // Admin has SmartPantry.IntegrationMetrics permission granted via seeded role
            var metrics = await _metricsAppService.GetSummaryAsync(new GetIntegrationMetricsInput());
            metrics.ShouldNotBeNull();
            metrics.TotalCalls.ShouldBeGreaterThanOrEqualTo(0);

            // Admin is STILL blocked from another user's private pantry (BR-003 Anti-IDOR)
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.GetAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.UpdateAsync(ownerItem.Id, new UpdatePantryItemDto { Quantity = 1m }));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.ConsumeAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.DeleteAsync(ownerItem.Id));

            // Admin has SmartPantry.Products.Delete permission, yet deleting a referenced product is STILL blocked
            var inUseEx = await Should.ThrowAsync<BusinessException>(() => _productAppService.DeleteAsync(product.Id));
            inUseEx.Code.ShouldBe(SmartPantryDomainErrorCodes.ProductInUseByPantry);

            // Admin CAN delete an unreferenced product
            var unreferenced = await WithUnitOfWorkAsync(() => _productRepository.InsertAsync(
                new Product(Guid.NewGuid(), "7799990009998", "Unused Admin Product", ItemCategory.Other),
                autoSave: true));
            await _productAppService.DeleteAsync(unreferenced.Id);
        }
    }

    [Fact]
    public async Task ActiveUserValidationMiddleware_With_Real_Sqlite_UserManager_Should_Revoke_Deactivated_Locked_And_Deleted_Users()
    {
        var liveUser = new IdentityUser(Guid.NewGuid(), $"live_{Guid.NewGuid():N}"[..16], $"live_{Guid.NewGuid():N}@smartpantry.local");
        await WithUnitOfWorkAsync(async () =>
        {
            (await _userManager.CreateAsync(liveUser, "1q2w3E*")).CheckErrors();
        });

        var bearerPrincipal = BuildPrincipal(liveUser, roles: null, authenticationType: "Bearer");

        // 1. Active user -> allowed on protected API
        var (statusActive, nextCalledActive, _) = await InvokeMiddlewareAsync("/api/app/pantry", bearerPrincipal, "Bearer test-token");
        statusActive.ShouldBe(StatusCodes.Status200OK);
        nextCalledActive.ShouldBeTrue();

        // 2. Admin deactivates user in SQLite -> protected API returns 401 + RFC 6750 header; app-config degrades to anonymous
        await WithUnitOfWorkAsync(async () =>
        {
            var tracked = await _userManager.GetByIdAsync(liveUser.Id);
            tracked.SetIsActive(false);
            (await _userManager.UpdateAsync(tracked)).CheckErrors();
        });

        var (statusInactiveApi, nextCalledInactiveApi, wwwAuth) = await InvokeMiddlewareAsync("/api/app/pantry", bearerPrincipal, "Bearer test-token");
        statusInactiveApi.ShouldBe(StatusCodes.Status401Unauthorized);
        nextCalledInactiveApi.ShouldBeFalse();
        wwwAuth.ShouldContain("invalid_token");

        bool? principalWasAuthenticatedInsideAppConfig = null;
        var appConfigContext = new DefaultHttpContext
        {
            User = bearerPrincipal
        };
        appConfigContext.Request.Path = "/api/abp/application-configuration";
        appConfigContext.Request.Headers.Authorization = "Bearer test-token";

        await WithUnitOfWorkAsync(async () =>
        {
            using (_principalAccessor.Change(bearerPrincipal))
            {
                var middleware = new ActiveUserValidationMiddleware(_currentUser, _identityUserRepository, _principalAccessor);
                await middleware.InvokeAsync(appConfigContext, ctx =>
                {
                    principalWasAuthenticatedInsideAppConfig =
                        (ctx.User.Identity?.IsAuthenticated ?? false) ||
                        (_principalAccessor.Principal.Identity?.IsAuthenticated ?? false);
                    return Task.CompletedTask;
                });
            }
        });

        appConfigContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        principalWasAuthenticatedInsideAppConfig.ShouldBe(false);

        // 3. Admin reactivates and locks out user -> 401; clearing lockout restores 200
        await WithUnitOfWorkAsync(async () =>
        {
            var tracked = await _userManager.GetByIdAsync(liveUser.Id);
            tracked.SetIsActive(true);
            (await _userManager.UpdateAsync(tracked)).CheckErrors();
            (await _userManager.SetLockoutEnabledAsync(tracked, true)).CheckErrors();
            (await _userManager.SetLockoutEndDateAsync(tracked, DateTimeOffset.UtcNow.AddHours(1))).CheckErrors();
        });

        var (statusLocked, nextCalledLocked, _) = await InvokeMiddlewareAsync("/api/app/pantry", bearerPrincipal, "Bearer test-token");
        statusLocked.ShouldBe(StatusCodes.Status401Unauthorized);
        nextCalledLocked.ShouldBeFalse();

        await WithUnitOfWorkAsync(async () =>
        {
            var tracked = await _userManager.GetByIdAsync(liveUser.Id);
            (await _userManager.SetLockoutEndDateAsync(tracked, null)).CheckErrors();
        });

        var (statusUnlocked, nextCalledUnlocked, _) = await InvokeMiddlewareAsync("/api/app/pantry", bearerPrincipal, "Bearer test-token");
        statusUnlocked.ShouldBe(StatusCodes.Status200OK);
        nextCalledUnlocked.ShouldBeTrue();

        // 4. Admin soft-deletes user -> 401 immediately
        await WithUnitOfWorkAsync(async () =>
        {
            var tracked = await _userManager.GetByIdAsync(liveUser.Id);
            (await _userManager.DeleteAsync(tracked)).CheckErrors();
        });

        var (statusDeleted, nextCalledDeleted, _) = await InvokeMiddlewareAsync("/api/app/pantry", bearerPrincipal, "Bearer test-token");
        statusDeleted.ShouldBe(StatusCodes.Status401Unauthorized);
        nextCalledDeleted.ShouldBeFalse();
    }

    private async Task<(int StatusCode, bool NextCalled, string WwwAuthenticate)> InvokeMiddlewareAsync(
        string path,
        ClaimsPrincipal principal,
        string? authorizationHeader = null)
    {
        var context = new DefaultHttpContext
        {
            User = principal
        };
        context.Request.Path = path;
        if (!string.IsNullOrEmpty(authorizationHeader))
        {
            context.Request.Headers.Authorization = authorizationHeader;
        }

        var nextCalled = false;
        await WithUnitOfWorkAsync(async () =>
        {
            using (_principalAccessor.Change(principal))
            {
                var middleware = new ActiveUserValidationMiddleware(
                    _currentUser,
                    _identityUserRepository,
                    _principalAccessor);

                await middleware.InvokeAsync(context, _ =>
                {
                    nextCalled = true;
                    return Task.CompletedTask;
                });
            }
        });

        return (context.Response.StatusCode, nextCalled, context.Response.Headers.WWWAuthenticate.ToString());
    }

    private IDisposable ChangeAuthenticatedUser(IdentityUser user, IEnumerable<string>? roles = null)
    {
        return _principalAccessor.Change(BuildPrincipal(user, roles, authenticationType: "TestAuth"));
    }

    private static ClaimsPrincipal BuildPrincipal(
        IdentityUser user,
        IEnumerable<string>? roles,
        string authenticationType)
    {
        var claims = new List<Claim>
        {
            new(AbpClaimTypes.UserId, user.Id.ToString()),
            new(AbpClaimTypes.UserName, user.UserName),
            new(AbpClaimTypes.Email, user.Email ?? string.Empty)
        };

        if (roles is not null)
        {
            claims.AddRange(roles.Select(role => new Claim(AbpClaimTypes.Role, role)));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));
    }
}
