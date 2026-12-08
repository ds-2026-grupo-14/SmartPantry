using System;
using System.Threading.Tasks;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.MultiTenancy;

namespace SmartPantry;

public class FakeTestUserDataSeedContributor : IDataSeedContributor, ITransientDependency
{
    public static readonly Guid DefaultFakeUserId = Guid.Parse("2e701e62-0953-4dd3-910b-dc6cc93ccb0d");

    private readonly ICurrentTenant _currentTenant;
    private readonly IRepository<IdentityUser, Guid> _identityUserRepository;

    public FakeTestUserDataSeedContributor(
        ICurrentTenant currentTenant,
        IRepository<IdentityUser, Guid> identityUserRepository)
    {
        _currentTenant = currentTenant;
        _identityUserRepository = identityUserRepository;
    }

    public async Task SeedAsync(DataSeedContext context)
    {
        using (_currentTenant.Change(context?.TenantId))
        {
            if (await _identityUserRepository.FindAsync(DefaultFakeUserId) is null)
            {
                var fakeUser = new IdentityUser(
                    DefaultFakeUserId,
                    "fake_test_admin",
                    "fake_test_admin@smartpantry.local",
                    context?.TenantId);
                await _identityUserRepository.InsertAsync(fakeUser, autoSave: true);
            }
        }
    }
}
