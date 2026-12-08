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
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.HealthChecks;
using SmartPantry.OpenFoodFacts;
using SmartPantry.Preferences;
using SmartPantry.Security;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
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
