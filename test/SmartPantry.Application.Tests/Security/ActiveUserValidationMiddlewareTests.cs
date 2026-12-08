using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Shouldly;
using SmartPantry.Security;
using Volo.Abp.Identity;
using Volo.Abp.Users;
using Xunit;

namespace SmartPantry.Security;

public class ActiveUserValidationMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_Should_PassThrough_When_Request_Is_Anonymous()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        var userRepository = Substitute.For<IIdentityUserRepository>();
        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository);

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

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository);
        var context = CreateAuthenticatedContext(userId);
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
    public async Task InvokeAsync_Should_Return_401_When_Authenticated_User_Is_Inactive()
    {
        var userId = Guid.NewGuid();
        var inactiveUser = new IdentityUser(userId, "disabled-user", "disabled@smartpantry.local");
        inactiveUser.SetIsActive(false);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(userId);

        var userRepository = Substitute.For<IIdentityUserRepository>();
        userRepository.FindAsync(userId, false, Arg.Any<CancellationToken>()).Returns(inactiveUser);

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository);
        var context = CreateAuthenticatedContext(userId);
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

        var middleware = new ActiveUserValidationMiddleware(currentUser, userRepository);
        var context = CreateAuthenticatedContext(userId);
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

    private static DefaultHttpContext CreateAuthenticatedContext(Guid userId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            authenticationType: "Bearer");

        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
    }
}
