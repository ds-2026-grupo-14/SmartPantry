using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using SmartPantry.Authors;
using SmartPantry.Books;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Autofac;
using Volo.Abp.BackgroundJobs;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore.Sqlite;
using Volo.Abp.FeatureManagement;
using Volo.Abp.Identity;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;
using Volo.Abp.Testing;
using Volo.Abp.Uow;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace SmartPantry.EntityFrameworkCore;

[Collection(SmartPantryTestConsts.CollectionDefinitionName)]
public class AuditRegressionEfCoreTests : SmartPantryEntityFrameworkCoreTestBase
{
    private readonly IProductAppService _productAppService;
    private readonly IPantryAppService _pantryAppService;
    private readonly IDietaryPreferenceAppService _dietaryPreferenceAppService;
    private readonly IAuthorAppService _authorAppService;
    private readonly IBookAppService _bookAppService;
    private readonly ICurrentPrincipalAccessor _principalAccessor;
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<Product, Guid> _productRepository;

    public AuditRegressionEfCoreTests()
    {
        _productAppService = GetRequiredService<IProductAppService>();
        _pantryAppService = GetRequiredService<IPantryAppService>();
        _dietaryPreferenceAppService = GetRequiredService<IDietaryPreferenceAppService>();
        _authorAppService = GetRequiredService<IAuthorAppService>();
        _bookAppService = GetRequiredService<IBookAppService>();
        _principalAccessor = GetRequiredService<ICurrentPrincipalAccessor>();
        _pantryItemRepository = GetRequiredService<IRepository<PantryItem, Guid>>();
        _productRepository = GetRequiredService<IRepository<Product, Guid>>();
    }

    [Fact]
    public async Task ProductAppService_DeleteAsync_Should_Block_CrossUser_Cascade_Destruction_When_Referenced_In_Pantry()
    {
        var userAId = await CreateRealUserAsync("userA");
        var userBId = await CreateRealUserAsync("userB");

        var product = await _productAppService.CreateAsync(new CreateProductDto
        {
            Barcode = $"779AUDIT{Guid.NewGuid():N}"[..16],
            Name = "Leche Compartida",
            Category = ItemCategory.Dairy
        });

        PantryItemDto userAItem;
        using (_principalAccessor.Change(CreateUserPrincipal(userAId)))
        {
            userAItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 2m,
                Unit = "l"
            });
        }

        // User B attempts to delete the shared product -> MUST be blocked with ProductInUseByPantry!
        using (_principalAccessor.Change(CreateUserPrincipal(userBId)))
        {
            var ex = await Should.ThrowAsync<BusinessException>(async () =>
                await _productAppService.DeleteAsync(product.Id));

            ex.Code.ShouldBe(SmartPantryDomainErrorCodes.ProductInUseByPantry);
        }

        // Even bypassing AppService directly via repository must fail at DB FK Restrict level!
        await Should.ThrowAsync<DbUpdateException>(async () =>
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _productRepository.DeleteAsync(product.Id, autoSave: true);
            });
        });

        // Verify User A's PantryItem AND the Product both remain completely intact
        await WithUnitOfWorkAsync(async () =>
        {
            var intactProduct = await _productRepository.FindAsync(product.Id);
            intactProduct.ShouldNotBeNull();
            intactProduct.ConcurrencyStamp.ShouldNotBeNullOrWhiteSpace();
            (await _pantryItemRepository.FindAsync(userAItem.Id)).ShouldNotBeNull();
        });

        // Deleting an unreferenced product still succeeds
        var unusedProduct = await _productAppService.CreateAsync(new CreateProductDto
        {
            Barcode = $"779FREE{Guid.NewGuid():N}"[..16],
            Name = "Producto Libre",
            Category = ItemCategory.Other
        });

        await _productAppService.DeleteAsync(unusedProduct.Id);
        await WithUnitOfWorkAsync(async () =>
        {
            (await _productRepository.FindAsync(unusedProduct.Id)).ShouldBeNull();
        });
    }

    [Fact]
    public async Task PantryAppService_UpdateAsync_Should_Not_Partially_Persist_When_Domain_Validation_Fails()
    {
        var userId = await CreateRealUserAsync("atomUser");
        var product = await _productAppService.CreateAsync(new CreateProductDto
        {
            Barcode = $"779ATOM{Guid.NewGuid():N}"[..16],
            Name = "Arroz Integral",
            Category = ItemCategory.DryGoods
        });

        using (_principalAccessor.Change(CreateUserPrincipal(userId)))
        {
            var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 2m,
                Unit = "Kg",
                ExpirationDate = new DateTime(2027, 8, 15),
                PrivateNotes = "Original"
            });

            await Should.ThrowAsync<Exception>(async () =>
                await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
                {
                    Quantity = 99m,
                    Unit = "g",
                    ExpirationDate = new DateTime(1800, 1, 1),
                    PrivateNotes = "Corrupted"
                }));

            var persisted = await _pantryAppService.GetAsync(created.Id);
            persisted.Quantity.ShouldBe(2m);
            persisted.Unit.ShouldBe("Kg");
            persisted.PrivateNotes.ShouldBe("Original");
        }
    }

    [Fact]
    public async Task AuthorAndBook_AppServices_Should_Whitelist_Sorting_And_Enforce_SingleUse_DownloadToken()
    {
        // 1. Malicious Dynamic LINQ Sorting must fall back safely without throwing ParseException
        var authors = await _authorAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            Sorting = "InvalidProperty(); System.Environment.Exit(1)"
        });
        authors.ShouldNotBeNull();

        var books = await _bookAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            Sorting = "Price; DROP TABLE AppBooks--"
        });
        books.ShouldNotBeNull();

        // ProductAppService.GetListAsync must also whitelist Sorting and reject Dynamic LINQ injection
        var maliciousProducts = await _productAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            Sorting = "Invalid(); System.Environment.Exit(1)"
        });
        maliciousProducts.ShouldNotBeNull();

        foreach (var validSort in new[] { "name asc", "name desc", "barcode asc", "barcode desc", "brand asc", "brand desc", "category asc", "category desc", "nutriscore asc", "nutriscore desc", "novagroup asc", "novagroup desc", "id asc", "id desc" })
        {
            var sorted = await _productAppService.GetListAsync(new PagedAndSortedResultRequestDto
            {
                Sorting = validSort
            });
            sorted.ShouldNotBeNull();
        }

        // 2. Null or whitespace DownloadToken must throw AbpAuthorizationException (never ArgumentNullException 500)
        var authorNullEx = await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            await _authorAppService.GetListAsExcelFileAsync(new AuthorExcelDownloadDto { DownloadToken = "   " }));
        authorNullEx.Message.ShouldNotContain("   ");

        var bookInvalidEx = await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            await _bookAppService.GetListAsExcelFileAsync(new BookExcelDownloadDto { DownloadToken = "secret-token-probe" }));
        bookInvalidEx.Message.ShouldNotContain("secret-token-probe");

        // 3. Valid token works ONCE and is invalidated immediately (no replay)
        var authorToken = await _authorAppService.GetDownloadTokenAsync();
        using (var firstDownload = await _authorAppService.GetListAsExcelFileAsync(new AuthorExcelDownloadDto
               {
                   DownloadToken = authorToken.Token,
                   Sorting = "INVALID_INJECTION"
               }))
        {
            firstDownload.FileName.ShouldBe("Authors.xlsx");
        }

        await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            await _authorAppService.GetListAsExcelFileAsync(new AuthorExcelDownloadDto
            {
                DownloadToken = authorToken.Token
            }));

        var bookToken = await _bookAppService.GetDownloadTokenAsync();
        using (var firstBookDownload = await _bookAppService.GetListAsExcelFileAsync(new BookExcelDownloadDto
               {
                   DownloadToken = bookToken.Token,
                   Sorting = "INVALID_INJECTION"
               }))
        {
            firstBookDownload.FileName.ShouldBe("Books.xlsx");
        }

        await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            await _bookAppService.GetListAsExcelFileAsync(new BookExcelDownloadDto
            {
                DownloadToken = bookToken.Token
            }));
    }

    [Fact]
    public async Task DietaryPreferenceAppService_Should_Upsert_Idempotently_For_Same_User()
    {
        var userId = Guid.NewGuid();
        var userRepository = GetRequiredService<IIdentityUserRepository>();
        await WithUnitOfWorkAsync(async () =>
        {
            var user = new IdentityUser(userId, $"pref-{userId:N}", $"pref-{userId:N}@smartpantry.local");
            await userRepository.InsertAsync(user, autoSave: true);
        });

        using (_principalAccessor.Change(CreateUserPrincipal(userId)))
        {
            var first = await _dietaryPreferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = new() { "Gluten" },
                ShowAlertsOnScreen = true
            });
            first.WatchedTerms.ShouldBe(new[] { "gluten" });

            var second = await _dietaryPreferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = new() { "Gluten", "Maní" },
                ShowAlertsOnScreen = false
            });
            second.WatchedTerms.ShouldBe(new[] { "gluten", "mani" });
            second.ShowAlertsOnScreen.ShouldBeFalse();
        }
    }

    [Fact]
    public void EfCore_SqlServer_ModelSnapshot_Should_Match_Runtime_Model()
    {
        var options = new DbContextOptionsBuilder<SmartPantryDbContext>()
            .UseSqlServer("Server=.;Database=SmartPantry_ModelCheck_NoConnect")
            .Options;

        using var sqlServerDbContext = new SmartPantryDbContext(options);
        sqlServerDbContext.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    private async Task<Guid> CreateRealUserAsync(string prefix)
    {
        var userId = Guid.NewGuid();
        var userRepository = GetRequiredService<IIdentityUserRepository>();
        await WithUnitOfWorkAsync(async () =>
        {
            var userName = $"{prefix}_{userId:N}"[..Math.Min(32, prefix.Length + 9)];
            await userRepository.InsertAsync(
                new IdentityUser(userId, userName, $"{userName}@smartpantry.local"),
                autoSave: true);
        });
        return userId;
    }

    private static ClaimsPrincipal CreateUserPrincipal(Guid userId)
    {
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(AbpClaimTypes.UserId, userId.ToString()),
                new Claim(AbpClaimTypes.UserName, $"audit-{userId:N}")
            },
            "TestAuth");
        return new ClaimsPrincipal(identity);
    }
}

/// <summary>
/// Dedicated EF Core module with REAL SQLite database transactions ENABLED (no AddAlwaysDisableUnitOfWorkTransaction)
/// to verify genuine rollback isolation for requiresNew telemetry persistence (eliminating false-positive TEST-01).
/// </summary>
[DependsOn(
    typeof(AbpAutofacModule),
    typeof(AbpTestBaseModule),
    typeof(AbpBackgroundJobsAbstractionsModule),
    typeof(SmartPantryApplicationModule),
    typeof(SmartPantryEntityFrameworkCoreModule),
    typeof(AbpEntityFrameworkCoreSqliteModule)
)]
public class SmartPantryRealTransactionTestModule : AbpModule
{
    private string? _sqliteFilePath;

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAlwaysAllowAuthorization();

        Configure<AbpBackgroundJobOptions>(options => options.IsJobExecutionEnabled = false);
        Configure<FeatureManagementOptions>(options =>
        {
            options.SaveStaticFeaturesToDatabase = false;
            options.IsDynamicFeatureStoreEnabled = false;
        });
        Configure<PermissionManagementOptions>(options =>
        {
            options.SaveStaticPermissionsToDatabase = false;
            options.IsDynamicPermissionStoreEnabled = false;
        });

        _sqliteFilePath = Path.Combine(Path.GetTempPath(), $"smartpantry_tx_audit_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={_sqliteFilePath};Cache=Shared";

        using (var dbContext = new SmartPantryDbContext(
                   new DbContextOptionsBuilder<SmartPantryDbContext>()
                       .UseSqlite(connectionString)
                       .Options))
        {
            dbContext.Database.EnsureCreated();
            dbContext.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = connectionString;
        });

        context.Services.Configure<AbpDbContextOptions>(options =>
        {
            options.Configure(dbCtx => dbCtx.UseSqlite());
        });
    }

    public override void OnApplicationShutdown(ApplicationShutdownContext context)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (!string.IsNullOrEmpty(_sqliteFilePath))
        {
            TryDelete(_sqliteFilePath);
            TryDelete(_sqliteFilePath + "-wal");
            TryDelete(_sqliteFilePath + "-shm");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore best-effort temp cleanup errors on Windows file handles
        }
    }
}

public class RealTransactionTelemetryPersistenceTests : AbpIntegratedTest<SmartPantryRealTransactionTestModule>
{
    protected override void SetAbpApplicationCreationOptions(AbpApplicationCreationOptions options)
    {
        options.UseAutofac();
    }

    [Fact]
    public async Task ExternalApiCallLogger_Should_Commit_Telemetry_Even_When_Outer_Real_DbTransaction_Rolls_Back()
    {
        var callLogger = GetRequiredService<IExternalApiCallLogger>();
        var logRepository = GetRequiredService<IRepository<ExternalApiCallLog, Guid>>();
        var productRepository = GetRequiredService<IRepository<Product, Guid>>();
        var uowManager = GetRequiredService<IUnitOfWorkManager>();

        var rolledBackProductId = Guid.NewGuid();
        var rolledBackBarcode = $"779TX{Guid.NewGuid():N}"[..16];

        await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            using var outerUow = uowManager.Begin(requiresNew: true, isTransactional: true);

            // 1. Telemetry commits inside its own requiresNew + isTransactional UoW
            await callLogger.LogCallAsync(
                ExternalApiConsts.Operations.BarcodeLookup,
                ExternalApiConsts.Outcomes.RateLimitExceeded,
                httpStatusCode: 429,
                durationMs: 123,
                queryTermLength: 13);

            // 2. Outer UoW inserts a Product and saves to DB within the active SQLite transaction
            await productRepository.InsertAsync(
                new Product(rolledBackProductId, rolledBackBarcode, "Debe Revertirse", ItemCategory.Other),
                autoSave: true);

            // 3. Throw BEFORE outerUow.CompleteAsync() -> triggers genuine SQL ROLLBACK
            throw new InvalidOperationException("Simulated business failure causing outer transaction rollback");
        });

        using (var verifyUow = uowManager.Begin(requiresNew: true, isTransactional: false))
        {
            // Proof #1: Real DB transaction was active and rolled back the outer Product insert!
            var rolledBackProduct = await productRepository.FindAsync(rolledBackProductId);
            rolledBackProduct.ShouldBeNull();

            // Proof #2: Inner requiresNew telemetry transaction genuinely survived the outer rollback!
            var logs = await logRepository.GetListAsync();
            logs.ShouldContain(x =>
                x.OperationType == ExternalApiConsts.Operations.BarcodeLookup &&
                x.OutcomeStatus == ExternalApiConsts.Outcomes.RateLimitExceeded &&
                x.HttpStatusCode == 429 &&
                x.DurationMs == 123);

            await verifyUow.CompleteAsync();
        }
    }
}
