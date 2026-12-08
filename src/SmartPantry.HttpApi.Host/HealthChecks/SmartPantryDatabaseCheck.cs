using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Identity;

namespace SmartPantry.HealthChecks;

public class SmartPantryDatabaseCheck : IHealthCheck, ITransientDependency
{
    protected readonly IIdentityRoleRepository IdentityRoleRepository;
    private readonly ILogger<SmartPantryDatabaseCheck> _logger;

    public SmartPantryDatabaseCheck(
        IIdentityRoleRepository identityRoleRepository,
        ILogger<SmartPantryDatabaseCheck>? logger = null)
    {
        IdentityRoleRepository = identityRoleRepository;
        _logger = logger ?? NullLogger<SmartPantryDatabaseCheck>.Instance;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await IdentityRoleRepository.GetListAsync(sorting: nameof(IdentityRole.Id), maxResultCount: 1, cancellationToken: cancellationToken);

            return HealthCheckResult.Healthy("Database connectivity check succeeded.");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Database health check failed.");
            return HealthCheckResult.Unhealthy("Database connectivity check failed.");
        }
    }
}
