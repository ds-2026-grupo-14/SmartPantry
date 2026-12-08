using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using Volo.Abp;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Users;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace SmartPantry.Security;

public class ActiveUserValidationMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_Should_PassThrough_When_Request_Is_Anonymous()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        var userRepository = Substitute.For<IIdentityUserRepository>();
        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);

        var context = new DefaultHttpContext();
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();
        await userRepository.DidNotReceiveWithAnyArgs().FindAsync(default, default, default);
    }

    [Fact]
    public async Task InvokeAsync_Should_PassThrough_When_Authenticated_User_Is_Active()
    {
        var userId = Guid.NewGuid();
        var activeUser = new IdentityUser(userId, "active-user", "active@smartpantry.local");
        activeUser.SetIsActive(true);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(activeUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true);
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_Should_PassThrough_When_Lockout_Has_Expired_Or_Is_Disabled()
    {
        var userId = Guid.NewGuid();
        var activeUser = new TestIdentityUser(userId, "unlocked-user", "unlocked@smartpantry.local");
        activeUser.SetIsActive(true);
        activeUser.ConfigureLockout(enabled: true, lockoutEnd: DateTimeOffset.UtcNow.AddMinutes(-5));

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(activeUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true);
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();

        // Future lockout end when LockoutEnabled is false must also allow access
        activeUser.ConfigureLockout(enabled: false, lockoutEnd: DateTimeOffset.UtcNow.AddHours(1));
        nextCalled = false;

        await middleware.InvokeAsync(
            CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true),
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

        nextCalled.ShouldBeTrue();
    }

    [Theory]
    [InlineData("/api/app/pantry")]
    [InlineData("/api/account/my-profile")]
    [InlineData("/api/identity/users")]
    [InlineData("/connect/userinfo")]
    [InlineData("")]
    public async Task InvokeAsync_Should_Return_401_When_Authenticated_User_Is_Inactive_On_Protected_Endpoints(string path)
    {
        var userId = Guid.NewGuid();
        var inactiveUser = new IdentityUser(userId, "disabled-user", "disabled@smartpantry.local");
        inactiveUser.SetIsActive(false);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(inactiveUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, path, withBearerHeader: true);
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        context.Response.Headers.WWWAuthenticate.ToString().ShouldContain("Bearer");
        context.Response.Headers.WWWAuthenticate.ToString().ShouldContain("invalid_token");
        (context.User.Identity?.IsAuthenticated ?? false).ShouldBeFalse();
    }

    [Fact]
    public async Task InvokeAsync_Should_Return_401_When_Authenticated_User_Is_Locked_Out()
    {
        var userId = Guid.NewGuid();
        var lockedUser = new TestIdentityUser(userId, "locked-user", "locked@smartpantry.local");
        lockedUser.SetIsActive(true);
        lockedUser.ConfigureLockout(enabled: true, lockoutEnd: DateTimeOffset.UtcNow.AddMinutes(30));

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(lockedUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true);
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        (context.User.Identity?.IsAuthenticated ?? false).ShouldBeFalse();
    }

    [Fact]
    public async Task InvokeAsync_Should_Return_401_When_Authenticated_User_Does_Not_Exist()
    {
        var userId = Guid.NewGuid();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns((IdentityUser?)null);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true);
        var nextCalled = false;

        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        (context.User.Identity?.IsAuthenticated ?? false).ShouldBeFalse();
    }

    [Theory]
    [InlineData("/api/abp/application-configuration")]
    [InlineData("/api/abp/application-localization")]
    [InlineData("/health-status")]
    public async Task InvokeAsync_Should_PassThrough_As_Anonymous_For_Bootstrap_Endpoints_When_User_Is_Revoked(string path)
    {
        var userId = Guid.NewGuid();
        var inactiveUser = new IdentityUser(userId, "disabled-user", "disabled@smartpantry.local");
        inactiveUser.SetIsActive(false);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(inactiveUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var changeScopeDisposed = false;
        ClaimsPrincipal? changedPrincipal = null;
        principalAccessor
            .Change(Arg.Any<ClaimsPrincipal>())
            .Returns(callInfo =>
            {
                changedPrincipal = callInfo.Arg<ClaimsPrincipal>();
                return new DisposeAction(() => changeScopeDisposed = true);
            });

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, path, withBearerHeader: true);
        var nextCalled = false;
        bool? wasAuthenticatedInsideNext = null;

        await middleware.InvokeAsync(context, ctx =>
        {
            nextCalled = true;
            wasAuthenticatedInsideNext = ctx.User.Identity?.IsAuthenticated;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();
        wasAuthenticatedInsideNext.ShouldBe(false);
        changedPrincipal.ShouldNotBeNull();
        (changedPrincipal.Identity?.IsAuthenticated ?? false).ShouldBeFalse();
        changeScopeDisposed.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [Theory]
    [InlineData("/Account/Login")]
    [InlineData("/Account/Logout")]
    [InlineData("/connect/logout")]
    [InlineData("/connect/authorize")]
    [InlineData("/connect/token")]
    public async Task InvokeAsync_Should_SignOut_Stale_Cookie_And_PassThrough_As_Anonymous_For_Auth_Pages(string path)
    {
        var userId = Guid.NewGuid();
        var inactiveUser = new IdentityUser(userId, "disabled-user", "disabled@smartpantry.local");
        inactiveUser.SetIsActive(false);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(inactiveUser);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        principalAccessor.Change(Arg.Any<ClaimsPrincipal>()).Returns(NullDisposable.Instance);

        var authService = Substitute.For<IAuthenticationService>();
        var services = new ServiceCollection()
            .AddSingleton(authService)
            .BuildServiceProvider();

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, path, withBearerHeader: false);
        context.RequestServices = services;

        var nextCalled = false;
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();
        (context.User.Identity?.IsAuthenticated ?? false).ShouldBeFalse();
        await authService.Received(1).SignOutAsync(
            context,
            IdentityConstants.ApplicationScheme,
            null);
    }

    [Fact]
    public async Task InvokeAsync_Should_Return_401_Without_Calling_SignOutAsync_When_Bearer_And_Identity_Cookie_Both_Present()
    {
        var userId = Guid.NewGuid();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns((IdentityUser?)null);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var authService = Substitute.For<IAuthenticationService>();
        authService
            .SignOutAsync(Arg.Any<HttpContext>(), Arg.Any<string?>(), Arg.Any<AuthenticationProperties?>())
            .Returns<Task>(_ => throw new InvalidOperationException("OpenIddict validation handler does not support SignOutAsync."));

        var services = new ServiceCollection()
            .AddSingleton(authService)
            .BuildServiceProvider();

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/api/app/pantry", withBearerHeader: true);
        context.Request.Headers.Cookie = ".AspNetCore.Identity.Application=stale-cookie-value";
        context.RequestServices = services;

        var nextCalled = false;
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        context.Response.Headers.SetCookie.ToString().ShouldContain(".AspNetCore.Identity.Application=");
        await authService.DidNotReceiveWithAnyArgs().SignOutAsync(default!, default, default);
    }

    [Fact]
    public async Task InvokeAsync_Should_Fallback_To_Cookie_Delete_When_SignOutAsync_Throws_InvalidOperationException()
    {
        var userId = Guid.NewGuid();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns((IdentityUser?)null);

        var principalAccessor = Substitute.For<ICurrentPrincipalAccessor>();
        var authService = Substitute.For<IAuthenticationService>();
        authService
            .SignOutAsync(Arg.Any<HttpContext>(), Arg.Any<string?>(), Arg.Any<AuthenticationProperties?>())
            .Returns<Task>(_ => throw new InvalidOperationException("Scheme does not support sign-out."));

        var services = new ServiceCollection()
            .AddSingleton(authService)
            .BuildServiceProvider();

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository, principalAccessor);
        var context = CreateAuthenticatedContext(userId, "/Account/Login", withBearerHeader: false);
        context.RequestServices = services;

        var nextCalled = false;
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeTrue();
        context.Response.Headers.SetCookie.ToString().ShouldContain(".AspNetCore.Identity.Application=");
    }

    private static DefaultHttpContext CreateAuthenticatedContext(
        Guid userId,
        string path = "/api/app/pantry",
        bool withBearerHeader = true)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            authenticationType: withBearerHeader ? "Bearer" : IdentityConstants.ApplicationScheme);

        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        if (!string.IsNullOrEmpty(path))
        {
            context.Request.Path = path;
        }

        if (withBearerHeader)
        {
            context.Request.Headers.Authorization = "Bearer fake-jwt-token";
        }

        return context;
    }

    private sealed class TestIdentityUser : IdentityUser
    {
        public TestIdentityUser(Guid id, string userName, string email)
            : base(id, userName, email)
        {
        }

        public void ConfigureLockout(bool enabled, DateTimeOffset? lockoutEnd)
        {
            LockoutEnabled = enabled;
            LockoutEnd = lockoutEnd;
        }
    }
}
