using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Users;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace SmartPantry.Security;

/// <summary>
/// Rejects authenticated requests whose underlying IdentityUser has been deactivated,
/// locked out, deleted, or had its SecurityStamp rotated, so administrative account revocation
/// and password changes take effect immediately without waiting for JWT expiration.
/// Anonymous-capable bootstrap and auth endpoints continue with a cleared anonymous principal
/// so SPAs and login/logout flows recover cleanly.
/// </summary>
public class ActiveUserValidationMiddleware : IMiddleware, ITransientDependency
{
    private const string BearerPrefix = "Bearer ";
    private const string IdentityApplicationCookieName = ".AspNetCore.Identity.Application";
    public const string SecurityStampClaimType = "AspNet.Identity.SecurityStamp";

    private static readonly PathString[] AnonymousPassthroughPaths =
    [
        new("/api/abp/application-configuration"),
        new("/api/abp/application-localization"),
        new("/Account/Login"),
        new("/Account/Logout"),
        new("/Account/AccessDenied"),
        new("/Account/Register"),
        new("/Account/ForgotPassword"),
        new("/Account/ResetPassword"),
        new("/connect/authorize"),
        new("/connect/logout"),
        new("/connect/endsession"),
        new("/connect/token"),
        new("/health-status"),
        new("/swagger"),
    ];

    private readonly ICurrentUser _currentUser;
    private readonly IIdentityUserRepository _userRepository;
    private readonly ICurrentPrincipalAccessor _currentPrincipalAccessor;
    private readonly ILogger<ActiveUserValidationMiddleware> _logger;

    public ActiveUserValidationMiddleware(
        ICurrentUser currentUser,
        IIdentityUserRepository userRepository,
        ICurrentPrincipalAccessor currentPrincipalAccessor,
        ILogger<ActiveUserValidationMiddleware>? logger = null)
    {
        _currentUser = currentUser;
        _userRepository = userRepository;
        _currentPrincipalAccessor = currentPrincipalAccessor;
        _logger = logger ?? NullLogger<ActiveUserValidationMiddleware>.Instance;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.User.Identity?.IsAuthenticated == true && _currentUser.Id.HasValue)
        {
            var userId = _currentUser.Id.Value;
            var user = await _userRepository.FindAsync(
                userId,
                includeDetails: false,
                cancellationToken: context.RequestAborted);

            var revocationReason = GetRevocationReason(user, context.User);
            if (revocationReason is not null)
            {
                _logger.LogWarning(
                    "Revoking authenticated request for UserId {UserId} on path {Path}. Reason: {Reason}.",
                    userId,
                    context.Request.Path.Value,
                    revocationReason);

                var anonymousPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
                context.User = anonymousPrincipal;

                var hasBearerToken = HasBearerAuthorizationHeader(context.Request);
                if (!hasBearerToken)
                {
                    await TrySignOutIdentityCookieAsync(context);
                }
                else if (context.Request.Cookies.ContainsKey(IdentityApplicationCookieName) && !context.Response.HasStarted)
                {
                    DeleteIdentityCookie(context);
                }

                if (ShouldPassThroughAsAnonymous(context.Request.Path))
                {
                    using (_currentPrincipalAccessor.Change(anonymousPrincipal))
                    {
                        await next(context);
                    }

                    return;
                }

                if (!context.Response.HasStarted)
                {
                    if (hasBearerToken)
                    {
                        context.Response.Headers.WWWAuthenticate =
                            "Bearer error=\"invalid_token\", error_description=\"The user account is no longer active.\"";
                    }

                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                }

                return;
            }
        }

        await next(context);
    }

    private static string? GetRevocationReason(IdentityUser? user, ClaimsPrincipal principal)
    {
        if (user is null)
        {
            return "UserNotFound";
        }

        if (user.IsDeleted)
        {
            return "UserDeleted";
        }

        if (!user.IsActive)
        {
            return "UserInactive";
        }

        if (user.LockoutEnabled &&
            user.LockoutEnd.HasValue &&
            user.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            return "UserLockedOut";
        }

        var tokenStamp = principal.FindFirst(SecurityStampClaimType)?.Value;
        if (!string.IsNullOrWhiteSpace(tokenStamp) &&
            !string.Equals(tokenStamp, user.SecurityStamp, StringComparison.Ordinal))
        {
            return "SecurityStampMismatch";
        }

        return null;
    }

    private static bool HasBearerAuthorizationHeader(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        return authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldPassThroughAsAnonymous(PathString path)
    {
        if (!path.HasValue)
        {
            return false;
        }

        foreach (var prefix in AnonymousPassthroughPaths)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task TrySignOutIdentityCookieAsync(HttpContext context)
    {
        var authenticationService = context.RequestServices?.GetService<IAuthenticationService>();
        if (authenticationService is null)
        {
            return;
        }

        try
        {
            await authenticationService.SignOutAsync(
                context,
                IdentityConstants.ApplicationScheme,
                properties: null);
        }
        catch (InvalidOperationException)
        {
            if (!context.Response.HasStarted)
            {
                DeleteIdentityCookie(context);
            }
        }
    }

    private static void DeleteIdentityCookie(HttpContext context)
    {
        context.Response.Cookies.Delete(
            IdentityApplicationCookieName,
            new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax
            });
    }
}
