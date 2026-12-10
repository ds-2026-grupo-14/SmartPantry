using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.IntegrationMetrics;
using SmartPantry.Pantry;
using SmartPantry.Permissions;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Localization;
using Volo.Abp.Security.Claims;
using Volo.Abp.Validation;
using Xunit;

namespace SmartPantry.EntityFrameworkCore.Applications;

[Collection(SmartPantryTestConsts.CollectionDefinitionName)]
public class EfCoreAggressiveE2EAndI18nTests : SmartPantryEntityFrameworkCoreTestBase
{
    private readonly IExternalProductCatalogClient _externalClient;
    private readonly IExternalProductCatalogAppService _catalogAppService;
    private readonly IProductAppService _productAppService;
    private readonly IPantryAppService _pantryAppService;
    private readonly IDietaryPreferenceAppService _preferenceAppService;
    private readonly IRepository<IdentityUser, Guid> _userRepository;
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<PantryItemWarning, Guid> _warningRepository;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly ICurrentPrincipalAccessor _principalAccessor;

    public EfCoreAggressiveE2EAndI18nTests()
    {
        _externalClient = GetRequiredService<IExternalProductCatalogClient>();
        _catalogAppService = GetRequiredService<IExternalProductCatalogAppService>();
        _productAppService = GetRequiredService<IProductAppService>();
        _pantryAppService = GetRequiredService<IPantryAppService>();
        _preferenceAppService = GetRequiredService<IDietaryPreferenceAppService>();
        _userRepository = GetRequiredService<IRepository<IdentityUser, Guid>>();
        _pantryItemRepository = GetRequiredService<IRepository<PantryItem, Guid>>();
        _warningRepository = GetRequiredService<IRepository<PantryItemWarning, Guid>>();
        _productRepository = GetRequiredService<IRepository<Product, Guid>>();
        _principalAccessor = GetRequiredService<ICurrentPrincipalAccessor>();
    }

    protected override void AfterAddApplication(IServiceCollection services)
    {
        base.AfterAddApplication(services);
        services.AddSingleton(Substitute.For<IExternalProductCatalogClient>());
    }

    [Fact]
    public async Task EndToEnd_Business_Workflow_Should_Produce_Identical_State_And_Rules_Across_Es_En_De_And_Tr()
    {
        var snapshots = new Dictionary<string, WorkflowSnapshot>(StringComparer.Ordinal);
        var cultures = new[] { "es", "en", "de-DE", "tr-TR" };

        for (var i = 0; i < cultures.Length; i++)
        {
            var culture = cultures[i];
            var user = await CreateUserAsync($"e2e_{culture.Replace('-', '_')}");
            var barcode = $"779089500{i:D4}";

            _externalClient.GetByBarcodeAsync(barcode).Returns(new ExternalProductDto
            {
                Barcode = barcode,
                Name = "Galletitas de Maní",
                Brand = "Bagley",
                Category = "Snacks",
                Quantity = "150 g",
                Ingredients = "Harina de trigo, pasta de MANÍ tostado",
                Allergens = "en:gluten, en:peanuts",
                ImageUrl = "https://images.openfoodfacts.org/cookies.jpg",
                NutriScore = "E",
                NovaGroup = 4
            });

            using (CultureHelper.Use(culture))
            using (ChangeCurrentUser(user))
            {
                // 1. Preferences: save with accents, casing, duplicates
                var pref = await _preferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
                {
                    WatchedTerms = ["Maní", "GLUTEN", "mani"],
                    ShowAlertsOnScreen = true
                });

                // 2. External catalog lookup -> Warning + matchedTerms
                var lookup = await _catalogAppService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto
                {
                    Barcode = barcode
                });

                // 3. Unverifiable product evaluation (BR-002: missing allergens -> NEVER Compatible)
                var unverifiableEval = await _preferenceAppService.EvaluateProductAsync(new EvaluateProductDietaryDto
                {
                    Ingredients = "Agua mineral natural",
                    Allergens = null
                });

                // 4. SaveFromExternal twice -> strictly 1 product in DB (BR-004 idempotency)
                var saved1 = await _productAppService.SaveFromExternalAsync(new SaveExternalProductDto
                {
                    Barcode = barcode,
                    Name = lookup.Product!.Name!,
                    Category = ItemCategory.Dairy,
                    Brand = lookup.Product.Brand,
                    Quantity = lookup.Product.Quantity,
                    Ingredients = lookup.Product.Ingredients,
                    Allergens = lookup.Product.Allergens,
                    ImageUrl = lookup.Product.ImageUrl,
                    NutriScore = lookup.Product.NutriScore,
                    NovaGroup = lookup.Product.NovaGroup
                });
                var saved2 = await _productAppService.SaveFromExternalAsync(new SaveExternalProductDto
                {
                    Barcode = $" {barcode} ",
                    Name = "Ignored duplicate",
                    Category = ItemCategory.Snacks
                });

                saved2.Id.ShouldBe(saved1.Id);

                // 5. Add pantry item expiring tomorrow -> BOTH Expiration & DietaryPreference warnings active immediately!
                var today = GetRequiredService<PantryExpirationManager>().GetArgentinaLocalDate();
                var createdItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
                {
                    ProductId = saved1.Id,
                    Quantity = 1.50m,
                    Unit = "kg",
                    ExpirationDate = today.AddDays(1),
                    PrivateNotes = "  Nota privada de prueba  "
                });

                // 6. Update extending expiration beyond threshold -> Expiration warning deactivated, Dietary stays active
                var updatedItem = await _pantryAppService.UpdateAsync(createdItem.Id, new UpdatePantryItemDto
                {
                    Quantity = 2.25m,
                    Unit = "kg",
                    ExpirationDate = today.AddDays(30),
                    PrivateNotes = "Nota actualizada"
                });

                // 7. Consume item -> both warnings deactivated, 2nd consume is idempotent, UpdateAsync rejected
                var consumed1 = await _pantryAppService.ConsumeAsync(createdItem.Id, new ConsumePantryItemDto
                {
                    ConsumedDate = today
                });
                var consumed2 = await _pantryAppService.ConsumeAsync(createdItem.Id, new ConsumePantryItemDto
                {
                    ConsumedDate = today.AddDays(-5)
                });

                var closedEditException = await Should.ThrowAsync<BusinessException>(() =>
                    _pantryAppService.UpdateAsync(createdItem.Id, new UpdatePantryItemDto { Quantity = 1m }));

                // 8. Delete item -> hard delete removes row & cascades warnings
                await _pantryAppService.DeleteAsync(createdItem.Id);
                var warningsAfterDelete = await WithUnitOfWorkAsync(() =>
                    _warningRepository.GetListAsync(w => w.PantryItemId == createdItem.Id));

                snapshots[culture] = new WorkflowSnapshot(
                    NormalizedTerms: string.Join(";", pref.WatchedTerms),
                    LookupStatus: lookup.Status,
                    DietaryStatus: lookup.Product.DietaryEvaluation.VerificationStatus,
                    MatchedTerms: string.Join(",", lookup.Product.DietaryEvaluation.MatchedTerms),
                    UnverifiableStatus: unverifiableEval.VerificationStatus,
                    SavedProductIdSame: saved1.Id == saved2.Id,
                    CreatedQuantity: createdItem.Quantity!.Value,
                    CreatedIsExpiringSoon: createdItem.IsExpiringSoon,
                    CreatedWarningTypes: string.Join(",", createdItem.ActiveWarnings.Select(w => w.WarningType).OrderBy(x => x)),
                    ExpirationWarningText: createdItem.ActiveWarnings.Single(w => w.WarningType == PantryWarningConsts.ExpirationWarningType).Message,
                    UpdatedWarningTypes: string.Join(",", updatedItem.ActiveWarnings.Select(w => w.WarningType).OrderBy(x => x)),
                    ConsumedState: consumed1.State,
                    ConsumedWarningCount: consumed1.ActiveWarnings.Count,
                    SecondConsumePreservedDate: consumed2.ConsumedDate == consumed1.ConsumedDate,
                    ClosedEditErrorCode: closedEditException.Code!,
                    WarningsRemainingAfterDelete: warningsAfterDelete.Count,
                    EvaluationMessage: lookup.Product.DietaryEvaluation.InformationalMessage!);
            }
        }

        // Strict functional invariance across ALL 4 cultures (es, en, de-DE, tr-TR)
        var baseline = snapshots["es"];
        foreach (var culture in new[] { "en", "de-DE", "tr-TR" })
        {
            var current = snapshots[culture];
            current.NormalizedTerms.ShouldBe(baseline.NormalizedTerms);
            current.LookupStatus.ShouldBe(baseline.LookupStatus);
            current.DietaryStatus.ShouldBe(baseline.DietaryStatus);
            current.MatchedTerms.ShouldBe(baseline.MatchedTerms);
            current.UnverifiableStatus.ShouldBe(baseline.UnverifiableStatus);
            current.SavedProductIdSame.ShouldBeTrue();
            current.CreatedQuantity.ShouldBe(baseline.CreatedQuantity);
            current.CreatedIsExpiringSoon.ShouldBeTrue();
            current.CreatedWarningTypes.ShouldBe("DietaryPreference,Expiration");
            current.ExpirationWarningText.ShouldBe(baseline.ExpirationWarningText);
            current.UpdatedWarningTypes.ShouldBe("DietaryPreference");
            current.ConsumedState.ShouldBe(PantryItemState.Consumed);
            current.ConsumedWarningCount.ShouldBe(0);
            current.SecondConsumePreservedDate.ShouldBeTrue();
            current.ClosedEditErrorCode.ShouldBe(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);
            current.WarningsRemainingAfterDelete.ShouldBe(0);
        }

        // Only UI-localized message differs between es and en!
        snapshots["es"].EvaluationMessage.ShouldContain("Advertencia informativa");
        snapshots["en"].EvaluationMessage.ShouldContain("Informational warning");
        snapshots["es"].EvaluationMessage.ShouldNotBe(snapshots["en"].EvaluationMessage);
    }

    [Fact]
    public async Task PantryAppService_GetListAsync_Should_Exercise_All_Sorting_Columns_Directions_Empty_And_OutOfRange_Pages()
    {
        var user = await CreateUserAsync("sort_matrix");
        var today = GetRequiredService<PantryExpirationManager>().GetArgentinaLocalDate();

        var pA = await InsertProductAsync("Alpha Milk", ItemCategory.Dairy);
        var pB = await InsertProductAsync("Beta Bread", ItemCategory.Bakery);
        var pC = await InsertProductAsync("Gamma Beans", ItemCategory.CannedGoods);

        using (ChangeCurrentUser(user))
        {
            // 1. Empty pantry branch (totalCount == 0 -> returns empty immediately)
            var emptyResult = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                SkipCount = 0,
                MaxResultCount = 10
            });
            emptyResult.TotalCount.ShouldBe(0);
            emptyResult.Items.ShouldBeEmpty();

            var itemA = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = pA.Id,
                Quantity = 3m,
                Unit = "l",
                ExpirationDate = today.AddDays(-2)
            });
            var itemB = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = pB.Id,
                Quantity = 1m,
                Unit = "kg",
                ExpirationDate = today.AddDays(5)
            });
            var itemC = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = pC.Id,
                Quantity = 5m,
                Unit = "units",
                ExpirationDate = null
            });
            await _pantryAppService.ConsumeAsync(itemC.Id, new ConsumePantryItemDto { ConsumedDate = today });

            // 2. Out-of-range page (skipCount >= totalCount -> pagedRows.Count == 0 with totalCount == 3)
            var outOfRange = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                SkipCount = 50,
                MaxResultCount = 10
            });
            outOfRange.TotalCount.ShouldBe(3);
            outOfRange.Items.ShouldBeEmpty();

            // 3. Exercise EVERY supported sorting column in asc, desc, single-token, and hostile/invalid expressions
            var sortingExpressions = new[]
            {
                "creationtime asc", "creationtime desc", "creationtime",
                "expirationdate asc", "expirationdate desc",
                "consumeddate asc", "consumeddate desc",
                "quantity asc", "quantity desc",
                "unit asc", "unit desc",
                "state asc", "state desc",
                "productname asc", "productname desc",
                "unknowncol asc",
                "quantity sideways",
                "productname asc; DROP TABLE AppPantryItems;--",
                "   ",
                null
            };

            foreach (var sort in sortingExpressions)
            {
                var result = await _pantryAppService.GetListAsync(new GetPantryListInput
                {
                    SkipCount = 0,
                    MaxResultCount = 10,
                    Sorting = sort
                });

                result.TotalCount.ShouldBe(3);
                result.Items.Count.ShouldBe(3);
            }

            // Explicit ordering sanity checks
            var byQtyAsc = await _pantryAppService.GetListAsync(new GetPantryListInput { Sorting = "quantity asc", MaxResultCount = 10 });
            byQtyAsc.Items.Select(x => x.Quantity).ShouldBe([1m, 3m, 5m]);

            var byQtyDesc = await _pantryAppService.GetListAsync(new GetPantryListInput { Sorting = "quantity desc", MaxResultCount = 10 });
            byQtyDesc.Items.Select(x => x.Quantity).ShouldBe([5m, 3m, 1m]);

            var byNameDesc = await _pantryAppService.GetListAsync(new GetPantryListInput { Sorting = "productname desc", MaxResultCount = 10 });
            byNameDesc.Items.Select(x => x.ProductName).ShouldBe(["Gamma Beans", "Beta Bread", "Alpha Milk"]);

            // Combined filters: expired only vs non-expired only
            var expiredOnly = await _pantryAppService.GetListAsync(new GetPantryListInput { IsExpired = true, MaxResultCount = 10 });
            expiredOnly.Items.Select(x => x.Id).ShouldBe([itemA.Id]);

            var notExpired = await _pantryAppService.GetListAsync(new GetPantryListInput { IsExpired = false, MaxResultCount = 10 });
            notExpired.Items.Select(x => x.Id).ShouldNotContain(itemA.Id);
            notExpired.TotalCount.ShouldBe(2);
        }
    }

    [Fact]
    public async Task Security_AntiIdor_Should_Block_Other_Users_And_Admin_From_Accessing_Private_Pantry_Items()
    {
        var owner = await CreateUserAsync("owner_sec");
        var attacker = await CreateUserAsync("attacker_sec");
        var product = await InsertProductAsync("Secret Product", ItemCategory.DryGoods);

        PantryItemDto ownerItem;
        using (ChangeCurrentUser(owner))
        {
            ownerItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 2m,
                PrivateNotes = "Confidential owner note"
            });
        }

        // 1. Another standard user gets AbpAuthorizationException (403) on ALL item operations
        using (ChangeCurrentUser(attacker))
        {
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.GetAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.UpdateAsync(ownerItem.Id, new UpdatePantryItemDto { Quantity = 99m }));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.ConsumeAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.DeleteAsync(ownerItem.Id));
        }

        // 2. Even an administrator (role = admin) gets AbpAuthorizationException (403) on another user's private pantry (BR-003)
        var adminUser = await CreateUserAsync("admin_idor");
        using (ChangeCurrentUser(adminUser, roles: ["admin"]))
        {
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.GetAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.UpdateAsync(ownerItem.Id, new UpdatePantryItemDto { Quantity = 1m }));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.ConsumeAsync(ownerItem.Id));
            await Should.ThrowAsync<AbpAuthorizationException>(() => _pantryAppService.DeleteAsync(ownerItem.Id));
        }

        // 3. RBAC enforcement on IntegrationMetrics & AppServices + cross-user dietary preference isolation
        var allAppServices = new[]
        {
            typeof(PantryAppService),
            typeof(ProductAppService),
            typeof(DietaryPreferenceAppService),
            typeof(ExternalProductCatalogAppService),
            typeof(IntegrationMetricsAppService)
        };
        foreach (var serviceType in allAppServices)
        {
            Attribute.GetCustomAttribute(serviceType, typeof(AuthorizeAttribute)).ShouldNotBeNull(
                $"{serviceType.Name} must declare [Authorize].");
        }

        var metricsAuthorize = (AuthorizeAttribute?)Attribute.GetCustomAttribute(
            typeof(IntegrationMetricsAppService), typeof(AuthorizeAttribute));
        metricsAuthorize!.Policy.ShouldBe(SmartPantryPermissions.IntegrationMetrics.Default);

        var permissionStore = GetRequiredService<IPermissionStore>();
        await WithUnitOfWorkAsync(async () =>
        {
            (await permissionStore.IsGrantedAsync(
                SmartPantryPermissions.IntegrationMetrics.Default,
                UserPermissionValueProvider.ProviderName,
                attacker.Id.ToString())).ShouldBeFalse();
            (await permissionStore.IsGrantedAsync(
                SmartPantryPermissions.IntegrationMetrics.Default,
                RolePermissionValueProvider.ProviderName,
                "admin")).ShouldBeTrue();
        });

        using (ChangeCurrentUser(owner))
        {
            await _preferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = ["gluten"],
                ShowAlertsOnScreen = true
            });
        }

        using (ChangeCurrentUser(attacker))
        {
            await _preferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = ["lactosa"],
                ShowAlertsOnScreen = false
            });
        }

        using (ChangeCurrentUser(owner))
        {
            var ownerPrefs = await _preferenceAppService.GetMyPreferencesAsync();
            ownerPrefs.WatchedTerms.ShouldBe(["gluten"]);
            ownerPrefs.ShowAlertsOnScreen.ShouldBeTrue();
        }

        // 4. Owner's item remains completely intact
        using (ChangeCurrentUser(owner))
        {
            var intact = await _pantryAppService.GetAsync(ownerItem.Id);
            intact.Quantity.ShouldBe(2m);
            intact.PrivateNotes.ShouldBe("Confidential owner note");
            intact.State.ShouldBe(PantryItemState.Active);
        }
    }

    [Fact]
    public async Task PantryAppService_Should_Reject_Discarded_Consume_Missing_Product_And_Quantity_Overflow()
    {
        var user = await CreateUserAsync("state_edges");
        var product = await InsertProductAsync("State Product", ItemCategory.Beverages);

        var discardedItem = await WithUnitOfWorkAsync(() => _pantryItemRepository.InsertAsync(
            new PantryItem(Guid.NewGuid(), user.Id, product.Id, state: PantryItemState.Discarded),
            autoSave: true));

        using (ChangeCurrentUser(user))
        {
            // Discarded -> Consumed blocked with CannotEditClosedPantryItem (Fix P2-2)
            var ex = await Should.ThrowAsync<BusinessException>(() => _pantryAppService.ConsumeAsync(discardedItem.Id));
            ex.Code.ShouldBe(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);

            // Non-existent ProductId throws EntityNotFoundException
            await Should.ThrowAsync<EntityNotFoundException>(() => _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = Guid.NewGuid(),
                Quantity = 1m
            }));

            // Quantity overflow beyond decimal(18,2)-safe MaxQuantity rejected by ABP validation
            await Should.ThrowAsync<AbpValidationException>(() => _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = PantryConsts.MaxQuantityDecimal + 0.01m
            }));

            // Exact MaxQuantityDecimal persists cleanly in SQLite/EF Core
            var maxCreated = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = PantryConsts.MaxQuantityDecimal
            });
            maxCreated.Quantity.ShouldBe(PantryConsts.MaxQuantityDecimal);
        }
    }

    private async Task<IdentityUser> CreateUserAsync(string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userName = $"{prefix}_{suffix}";
        return await WithUnitOfWorkAsync(() => _userRepository.InsertAsync(
            new IdentityUser(Guid.NewGuid(), userName, $"{userName}@test.local"),
            autoSave: true));
    }

    private async Task<Product> InsertProductAsync(string name, ItemCategory category)
    {
        var barcode = $"779{Guid.NewGuid():N}"[..13];
        return await WithUnitOfWorkAsync(() => _productRepository.InsertAsync(
            new Product(Guid.NewGuid(), barcode, name, category, brand: "Brand"),
            autoSave: true));
    }

    private IDisposable ChangeCurrentUser(IdentityUser user, string[]? roles = null)
    {
        var claims = new List<Claim>
        {
            new(AbpClaimTypes.UserId, user.Id.ToString()),
            new(AbpClaimTypes.UserName, user.UserName),
            new(AbpClaimTypes.Email, user.Email),
        };

        if (roles is not null)
        {
            foreach (var role in roles)
            {
                claims.Add(new Claim(AbpClaimTypes.Role, role));
            }
        }

        return _principalAccessor.Change(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")));
    }

    private sealed record WorkflowSnapshot(
        string NormalizedTerms,
        ExternalProductQueryStatus LookupStatus,
        DietaryVerificationStatus DietaryStatus,
        string MatchedTerms,
        DietaryVerificationStatus UnverifiableStatus,
        bool SavedProductIdSame,
        decimal CreatedQuantity,
        bool CreatedIsExpiringSoon,
        string CreatedWarningTypes,
        string ExpirationWarningText,
        string UpdatedWarningTypes,
        PantryItemState ConsumedState,
        int ConsumedWarningCount,
        bool SecondConsumePreservedDate,
        string ClosedEditErrorCode,
        int WarningsRemainingAfterDelete,
        string EvaluationMessage);
}
