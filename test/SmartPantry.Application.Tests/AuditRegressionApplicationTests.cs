using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.HealthChecks;
using SmartPantry.Identity;
using SmartPantry.Localization;
using SmartPantry.OpenFoodFacts;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using SmartPantry.RateLimiting;
using SmartPantry.Security;
using SmartPantry.Workers;
using Volo.Abp.BackgroundWorkers;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Identity.Settings;
using Volo.Abp.Security.Claims;
using Volo.Abp.Settings;
using Volo.Abp.Threading;
using Volo.Abp.Uow;
using Volo.Abp.Users;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace SmartPantry;

public class AuditRegressionApplicationTests
{
    [Fact]
    public async Task OpenFoodFactsClient_Search_Should_Prevent_Int32_Overflow_On_IntMaxValue_SkipCount()
    {
        string? capturedRequestBody = null;
        var handler = new DelegateHttpMessageHandler(async (request, _) =>
        {
            capturedRequestBody = request.Content is not null
                ? await request.Content.ReadAsStringAsync()
                : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"count":0,"hits":[]}""", Encoding.UTF8, "application/json")
            };
        });

        var client = CreateOffClient(handler);

        var result = await client.SearchByTextAsync("leche", skipCount: int.MaxValue, maxResultCount: 1);

        result.Items.ShouldBeEmpty();
        capturedRequestBody.ShouldNotBeNull();
        using var doc = JsonDocument.Parse(capturedRequestBody);
        var page = doc.RootElement.GetProperty("page").GetInt32();
        var pageSize = doc.RootElement.GetProperty("page_size").GetInt32();

        page.ShouldBe(int.MaxValue);
        pageSize.ShouldBe(1);
    }

    [Theory]
    [InlineData("""{"code":"7790001","status":false,"product":{"code":"7790001","product_name":"Ghost"}}""")]
    [InlineData("""{"code":"7790001","status":"failure_with_errors","product":{"code":"7790001","product_name":"Ghost"}}""")]
    [InlineData("""{"code":"7790001","status":"error","product":{"code":"7790001","product_name":"Ghost"}}""")]
    [InlineData("""{"code":"7790001","status":"product_not_found","product":{"code":"7790001","product_name":"Ghost"}}""")]
    public async Task OpenFoodFactsClient_GetByBarcode_Should_Treat_Explicit_Failure_Statuses_As_NotFound(string jsonPayload)
    {
        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            }));

        var client = CreateOffClient(handler);

        var product = await client.GetByBarcodeAsync("7790001");
        product.ShouldBeNull();
    }

    [Fact]
    public async Task OpenFoodFactsClient_Should_Log_Warning_On_Timeout_And_Http_Failures()
    {
        var logger = new RecordingLogger<OpenFoodFactsProductCatalogClient>();

        var timeoutHandler = new DelegateHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("Simulated timeout"));
        var timeoutClient = CreateOffClient(timeoutHandler, logger);

        await Should.ThrowAsync<ServiceUnavailableException>(async () =>
            await timeoutClient.GetByBarcodeAsync("7790001"));

        var networkHandler = new DelegateHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Simulated DNS failure"));
        var networkClient = CreateOffClient(networkHandler, logger);

        await Should.ThrowAsync<ServiceUnavailableException>(async () =>
            await networkClient.SearchByTextAsync("arroz", skipCount: 0, maxResultCount: 10));

        logger.Entries.Count(e => e.Level == LogLevel.Warning).ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void UpdateDietaryPreferenceDto_Should_ShortCircuit_Oversized_TermList_And_Oversized_Raw_Term()
    {
        // 1. Oversized raw term count (> 100) must short-circuit with MaxTermsReached
        var oversizedListDto = new UpdateDietaryPreferenceDto
        {
            WatchedTerms = Enumerable.Range(0, 150).Select(i => $"term{i}").ToList(),
            ShowAlertsOnScreen = true
        };
        var listErrors = oversizedListDto.Validate(new ValidationContext(oversizedListDto)).ToList();
        listErrors.Count.ShouldBe(1);
        listErrors[0].MemberNames.ShouldContain(nameof(UpdateDietaryPreferenceDto.WatchedTerms));

        // 2. Oversized raw single term (> 512 chars) must short-circuit before FormD normalization
        var oversizedTermDto = new UpdateDietaryPreferenceDto
        {
            WatchedTerms = new List<string> { new string('a', 10_000) },
            ShowAlertsOnScreen = true
        };
        var termErrors = oversizedTermDto.Validate(new ValidationContext(oversizedTermDto)).ToList();
        termErrors.Count.ShouldBe(1);
        termErrors[0].MemberNames.ShouldContain(nameof(UpdateDietaryPreferenceDto.WatchedTerms));
    }

    [Fact]
    public async Task SmartPantryDatabaseCheck_Should_Not_Leak_Raw_Sql_Exception_Details()
    {
        var roleRepo = Substitute.For<IIdentityRoleRepository>();
        roleRepo.GetListAsync(
                Arg.Any<string>(),
                Arg.Any<int>(),
                Arg.Any<int>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Server=PROD-SQL-01;Password=SuperSecret!;Login failed"));

        var logger = new RecordingLogger<SmartPantryDatabaseCheck>();
        var check = new SmartPantryDatabaseCheck(roleRepo, logger);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeNull();
        result.Description.ShouldNotBeNull();
        result.Description.ShouldNotContain("SuperSecret");
        result.Description.ShouldNotContain("PROD-SQL-01");
        logger.Entries.ShouldContain(e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ActiveUserValidationMiddleware_Should_Delete_Identity_Cookie_With_Explicit_Security_Attributes()
    {
        var userId = Guid.NewGuid();
        var inactiveUser = new IdentityUser(userId, "revoked-cookie-user", "revoked@smartpantry.local");
        inactiveUser.SetIsActive(false);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepo = Substitute.For<IIdentityUserRepository>();
        userRepo.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(inactiveUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepo, principalAccessor);

        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = "/api/app/pantry";
        context.Request.Headers.Authorization = "Bearer revoked-access-token";
        context.Request.Headers.Cookie = ".AspNetCore.Identity.Application=stale-cookie-value";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(AbpClaimTypes.UserId, userId.ToString()) },
            IdentityConstants.ApplicationScheme));

        await middleware.InvokeAsync(context, _ => Task.CompletedTask);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        var setCookie = context.Response.Headers.SetCookie.ToString();
        setCookie.ShouldContain(".AspNetCore.Identity.Application", Case.Insensitive);
        setCookie.ShouldContain("httponly", Case.Insensitive);
        setCookie.ShouldContain("secure", Case.Insensitive);
        setCookie.ShouldContain("samesite=lax", Case.Insensitive);
        setCookie.ShouldContain("path=/", Case.Insensitive);
    }

    [Fact]
    public async Task ActiveUserValidationMiddleware_Should_Revoke_On_SecurityStamp_Mismatch_And_Log_Warning()
    {
        var userId = Guid.NewGuid();
        var activeUser = new IdentityUser(userId, "stamped-user", "stamped@smartpantry.local");
        activeUser.SetIsActive(true);
        // Active user has a newly rotated SecurityStamp in DB
        typeof(IdentityUser).GetProperty(nameof(IdentityUser.SecurityStamp))!
            .SetValue(activeUser, "NEW-ROTATED-STAMP");

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepo = Substitute.For<IIdentityUserRepository>();
        userRepo.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(activeUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var logger = new RecordingLogger<ActiveUserValidationMiddleware>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepo, principalAccessor, logger);

        var context = new DefaultHttpContext();
        context.Request.Path = "/api/app/pantry";
        context.Request.Headers.Authorization = "Bearer stale-stamp-jwt";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(AbpClaimTypes.UserId, userId.ToString()),
                new Claim(ActiveUserValidationMiddleware.SecurityStampClaimType, "OLD-COMPROMISED-STAMP")
            },
            "Bearer"));

        var nextCalled = false;
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning && e.Message.Contains("SecurityStampMismatch"));
    }

    [Fact]
    public async Task OpenFoodFacts_Truncated_Composition_Should_Upgrade_Compatible_To_Unverifiable_Under_BR002()
    {
        var longIngredients = new string('a', ProductConsts.MaxIngredientsLength + 10) + ", peanuts";
        var payload = JsonSerializer.Serialize(new
        {
            code = "779TRUNC001",
            status = "success",
            product = new
            {
                code = "779TRUNC001",
                product_name = "Barrita Larga",
                ingredients_text = longIngredients,
                allergens = "none"
            }
        });

        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            }));

        var client = CreateOffClient(handler);
        var mapped = await client.GetByBarcodeAsync("779TRUNC001");
        mapped.ShouldNotBeNull();
        mapped.HasTruncatedCompositionData.ShouldBeTrue();

        var externalClient = Substitute.For<IExternalProductCatalogClient>();
        externalClient.GetByBarcodeAsync("779TRUNC001", Arg.Any<CancellationToken>()).Returns(mapped);

        var productRepo = Substitute.For<IRepository<Product, Guid>>();
        productRepo.GetListAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<Product, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<Product>()));

        var userId = Guid.NewGuid();
        var preference = new UserDietaryPreference(Guid.NewGuid(), userId, ["mani"], showAlertsOnScreen: true);
        var prefRepo = Substitute.For<IRepository<UserDietaryPreference, Guid>>();
        prefRepo.FindAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<UserDietaryPreference, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(preference);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.Id.Returns(userId);

        var localizer = Substitute.For<IStringLocalizer>();
        localizer[Arg.Any<string>()].Returns(ci => new LocalizedString(ci.Arg<string>(), ci.Arg<string>()));
        var localizerFactory = Substitute.For<IStringLocalizerFactory>();
        localizerFactory.Create(Arg.Any<Type>()).Returns(localizer);

        var lazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyProvider.LazyGetRequiredService<ICurrentUser>().Returns(currentUser);
        lazyProvider.LazyGetRequiredService<IStringLocalizerFactory>().Returns(localizerFactory);

        var appService = new ExternalProductCatalogAppService(
            externalClient,
            productRepo,
            prefRepo,
            new DietaryWarningManager(Substitute.For<IRepository<PantryItemWarning, Guid>>()))
        {
            LazyServiceProvider = lazyProvider
        };

        var result = await appService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto { Barcode = "779TRUNC001" });

        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        // Allergen "peanuts" was cut off by truncation -> BR-002 MUST NOT report Compatible!
        result.Product.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Unverifiable);
    }

    [Fact]
    public async Task GlobalExternalCatalogLimiter_Should_Enforce_Shared_Quota_Across_Distinct_Users()
    {
        var options = new ExternalCatalogRateLimitOptions
        {
            BarcodePermitLimit = 30,
            TextSearchPermitLimit = 10,
            GlobalBarcodePermitLimit = 100,
            GlobalTextSearchPermitLimit = 2,
            WindowSeconds = 60,
            SegmentsPerWindow = 4
        };

        using var limiter = ExternalCatalogRateLimitPolicy.CreateGlobalExternalCatalogLimiter(options);

        var ctxUser1 = new DefaultHttpContext();
        ctxUser1.Request.Path = "/api/app/external-product-catalog/search";
        ctxUser1.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(AbpClaimTypes.UserId, "user-1") }));

        var ctxUser2 = new DefaultHttpContext();
        ctxUser2.Request.Path = "/api/app/external-product-catalog/search";
        ctxUser2.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(AbpClaimTypes.UserId, "user-2") }));

        using var lease1 = await limiter.AcquireAsync(ctxUser1, 1);
        using var lease2 = await limiter.AcquireAsync(ctxUser2, 1);
        using var lease3 = await limiter.AcquireAsync(ctxUser1, 1);

        lease1.IsAcquired.ShouldBeTrue();
        lease2.IsAcquired.ShouldBeTrue();
        // Third global request across distinct users MUST be rejected by global Search-a-licious cap!
        lease3.IsAcquired.ShouldBeFalse();

        // Non-external-catalog paths remain completely unlimited
        var pantryCtx = new DefaultHttpContext();
        pantryCtx.Request.Path = "/api/app/pantry";
        using var pantryLease = await limiter.AcquireAsync(pantryCtx, 1);
        pantryLease.IsAcquired.ShouldBeTrue();
    }

    [Fact]
    public async Task ExpirationWarningWorker_Should_Run_Inside_Transaction_And_Swallow_Exceptions_Gracefully()
    {
        var pantryRepo = Substitute.For<IRepository<PantryItem, Guid>>();
        var productRepo = Substitute.For<IRepository<Product, Guid>>();
        var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
        warningRepo.GetListAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<PantryItemWarning, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItemWarning>()));
        pantryRepo.GetListAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<PantryItem, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItem>()));

        var manager = new PantryExpirationManager(pantryRepo, productRepo, warningRepo);
        var uow = Substitute.For<IUnitOfWork>();
        var uowManager = Substitute.For<IUnitOfWorkManager>();
        uowManager.Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>()).Returns(uow);

        var services = new ServiceCollection();
        services.AddSingleton(uowManager);
        services.AddSingleton(manager);
        using var provider = services.BuildServiceProvider();

        var worker = new TestableExpirationWarningWorker(
            new AbpAsyncTimer(),
            provider.GetRequiredService<IServiceScopeFactory>());
        var workerLazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        workerLazyProvider.LazyGetService<ILoggerFactory>().Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        workerLazyProvider.LazyGetService<ILoggerFactory>(Arg.Any<Func<IServiceProvider, object>>())
            .Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        worker.LazyServiceProvider = workerLazyProvider;

        await worker.ExecuteOnceAsync(new PeriodicBackgroundWorkerContext(provider, CancellationToken.None));
        await uow.Received(1).CompleteAsync(Arg.Any<CancellationToken>());

        // Error path: manager exception must be logged and swallowed so background timer keeps running
        uowManager.Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>())
            .Throws(new InvalidOperationException("Transient DB outage"));
        await Should.NotThrowAsync(() =>
            worker.ExecuteOnceAsync(new PeriodicBackgroundWorkerContext(provider, CancellationToken.None)));
    }

    [Fact]
    public void PasswordPolicyProvider_Should_Not_Weaken_Defaults_In_Production_Environment()
    {
        var previousAspNet = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production");
            var def = new SettingDefinition(IdentitySettingNames.Password.RequireDigit, "True");
            var ctx = new SettingDefinitionContext(new Dictionary<string, SettingDefinition> { [def.Name] = def });

            new ChangeIdentityPasswordPolicySettingDefinitionProvider().Define(ctx);

            def.DefaultValue.ShouldBe("True");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", previousAspNet);
        }
    }

    [Fact]
    public async Task DietaryPreferenceAppService_Should_Recover_On_Concurrent_Insert_Collision_And_Propagate_Cancellation()
    {
        var userId = Guid.NewGuid();
        var concurrentEntity = new UserDietaryPreference(Guid.NewGuid(), userId, ["gluten"], showAlertsOnScreen: true);

        var prefRepo = Substitute.For<IRepository<UserDietaryPreference, Guid>>();
        var pantryRepo = Substitute.For<IRepository<PantryItem, Guid>>();
        var productRepo = Substitute.For<IRepository<Product, Guid>>();
        var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
        pantryRepo.GetListAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<PantryItem, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItem>()));

        // First FindAsync returns null -> triggers InsertAsync; InsertAsync throws unique-index collision -> second FindAsync returns concurrently inserted row!
        prefRepo.FindAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<UserDietaryPreference, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<UserDietaryPreference?>(null),
                Task.FromResult<UserDietaryPreference?>(concurrentEntity));
        prefRepo.InsertAsync(Arg.Any<UserDietaryPreference>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Simulated IX_AppUserDietaryPreferences_UserId unique violation"));
        prefRepo.UpdateAsync(Arg.Any<UserDietaryPreference>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(ci.Arg<UserDietaryPreference>()));

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.Id.Returns(userId);

        var uow = Substitute.For<IUnitOfWork>();
        var uowManager = Substitute.For<IUnitOfWorkManager>();
        uowManager.Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>()).Returns(uow);

        var lazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyProvider.LazyGetRequiredService<ICurrentUser>().Returns(currentUser);
        lazyProvider.LazyGetRequiredService<Volo.Abp.Guids.IGuidGenerator>().Returns(Volo.Abp.Guids.SimpleGuidGenerator.Instance);
        lazyProvider.LazyGetRequiredService<IUnitOfWorkManager>().Returns(uowManager);

        var service = new DietaryPreferenceAppService(
            prefRepo,
            pantryRepo,
            productRepo,
            new DietaryWarningManager(warningRepo))
        {
            LazyServiceProvider = lazyProvider
        };

        var result = await service.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
        {
            WatchedTerms = ["Maní", "Lactosa"],
            ShowAlertsOnScreen = false
        });

        result.WatchedTerms.ShouldBe(["mani", "lactosa"]);
        result.ShowAlertsOnScreen.ShouldBeFalse();
        await prefRepo.Received(1).UpdateAsync(concurrentEntity, autoSave: true, Arg.Any<CancellationToken>());

        // OperationCanceledException must NOT be swallowed by concurrent-collision fallback
        prefRepo.FindAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<UserDietaryPreference, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<UserDietaryPreference?>(null));
        prefRepo.InsertAsync(Arg.Any<UserDietaryPreference>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException("Caller canceled"));

        await Should.ThrowAsync<OperationCanceledException>(() =>
            service.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = ["gluten"],
                ShowAlertsOnScreen = true
            }));
    }

    private sealed class TestableExpirationWarningWorker : ExpirationWarningWorker
    {
        public TestableExpirationWarningWorker(AbpAsyncTimer timer, IServiceScopeFactory scopeFactory)
            : base(timer, scopeFactory)
        {
        }

        public Task ExecuteOnceAsync(PeriodicBackgroundWorkerContext context) => DoWorkAsync(context);
    }

    private static OpenFoodFactsProductCatalogClient CreateOffClient(
        HttpMessageHandler handler,
        ILogger<OpenFoodFactsProductCatalogClient>? logger = null)
    {
        var options = new OpenFoodFactsOptions
        {
            BaseUrl = "https://world.openfoodfacts.org/",
            SearchBaseUrl = "https://search.openfoodfacts.org/",
            UserAgent = "SmartPantry/1.0 (audit-test)",
            TimeoutSeconds = 15
        };

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(options.BaseUrl),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };

        return new OpenFoodFactsProductCatalogClient(
            httpClient,
            Options.Create(options),
            Substitute.For<IExternalApiCallLogger>(),
            logger ?? new RecordingLogger<OpenFoodFactsProductCatalogClient>());
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
