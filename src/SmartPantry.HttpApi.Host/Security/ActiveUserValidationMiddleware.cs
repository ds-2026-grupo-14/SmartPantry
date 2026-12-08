using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Identity;
using Volo.Abp.Users;

namespace SmartPantry.Security;

/// <summary>
/// Rejects authenticated requests whose underlying IdentityUser has been deactivated
/// or deleted, so administrative account revocation takes effect immediately without
/// waiting for JWT expiration.
/// </summary>
public class ActiveUserValidationMiddleware : IMiddleware, ITransientDependency
{
    private readonly ICurrentUser _currentUser;
    private readonly IIdentityUserRepository _userRepository;

    public ActiveUserValidationMiddleware(
        ICurrentUser currentUser,
        IIdentityUserRepository userRepository)
    {
        _currentUser = currentUser;
        _userRepository = userRepository;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.User.Identity?.IsAuthenticated == true && _currentUser.Id.HasValue)
        {
            var user = await _userRepository.FindAsync(
                _currentUser.Id.Value,
                includeDetails: false,
                cancellationToken: context.RequestAborted);

            if (user is null || !user.IsActive)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
        }

        await next(context);
    }
}
