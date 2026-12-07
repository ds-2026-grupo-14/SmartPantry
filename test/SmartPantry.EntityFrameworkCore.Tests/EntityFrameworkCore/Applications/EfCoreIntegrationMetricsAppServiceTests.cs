using SmartPantry.IntegrationMetrics;
using Xunit;

namespace SmartPantry.EntityFrameworkCore.Applications;

[Collection(SmartPantryTestConsts.CollectionDefinitionName)]
public class EfCoreIntegrationMetricsAppServiceTests : IntegrationMetricsAppServiceTests<SmartPantryEntityFrameworkCoreTestModule>
{
}
