using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.IntegrationMetrics;
using SmartPantry.Localization;
using SmartPantry.OpenFoodFacts;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using SmartPantry.RateLimiting;
using SmartPantry.Workers;
using Volo.Abp;
using Volo.Abp.BackgroundWorkers;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Guids;
using Volo.Abp.Linq;
using Volo.Abp.ObjectMapping;
using Volo.Abp.Threading;
using Volo.Abp.Timing;
using Volo.Abp.Uow;
using Volo.Abp.Users;
using Xunit;

namespace SmartPantry;

public class AggressiveApplicationAndResilienceTests
{
    public static TheoryData<string> MultiLanguageCultures() => new()
    {
        "es",
        "es-AR",
        "en",
        "en-US",
        "de-DE",
        "tr-TR",
        "ar-SA"
    };

    [Theory]
    [MemberData(nameof(MultiLanguageCultures))]
    public void Dto_DataAnnotations_And_IValidatableObject_Should_Be_Culture_Invariant(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            // CreatePantryItemDto boundaries
            ValidateDto(new CreatePantryItemDto
            {
                ProductId = Guid.NewGuid(),
                Quantity = 0.01m,
                Unit = "kg",
                ExpirationDate = new DateTime(2026, 12, 31),
                PrivateNotes = new string('n', PantryConsts.MaxPrivateNotesLength)
            }).ShouldBeEmpty();

            ValidateDto(new CreatePantryItemDto
            {
                ProductId = Guid.NewGuid(),
                Quantity = PantryConsts.MaxQuantityDecimal
            }).ShouldBeEmpty();

            // Property-level DataAnnotations (3 errors) and IValidatableObject (2 errors)
            ValidateDto(new CreatePantryItemDto
            {
                ProductId = Guid.NewGuid(),
                Quantity = 0m,
                Unit = new string('u', PantryConsts.MaxUnitLength + 1),
                ExpirationDate = new DateTime(2026, 12, 31),
                PrivateNotes = new string('n', PantryConsts.MaxPrivateNotesLength + 1)
            }).Count.ShouldBe(3);

            ValidateDto(new CreatePantryItemDto
            {
                ProductId = Guid.Empty,
                Quantity = 1m,
                ExpirationDate = new DateTime(1899, 12, 31)
            }).Count.ShouldBe(2);

            ValidateDto(new CreatePantryItemDto
            {
                ProductId = Guid.NewGuid(),
                Quantity = PantryConsts.MaxQuantityDecimal + 1m
            }).ShouldNotBeEmpty();

            // UpdatePantryItemDto & ConsumePantryItemDto
            ValidateDto(new UpdatePantryItemDto
            {
                Quantity = -0.01m,
                Unit = new string('u', PantryConsts.MaxUnitLength + 1),
                PrivateNotes = new string('n', PantryConsts.MaxPrivateNotesLength + 1)
            }).Count.ShouldBe(3);

            ValidateDto(new UpdatePantryItemDto
            {
                Quantity = PantryConsts.MaxQuantityDecimal + 1m
            }).Count.ShouldBe(1);

            ValidateDto(new UpdatePantryItemDto
            {
                Quantity = 1m,
                ExpirationDate = new DateTime(2101, 1, 1)
            }).Count.ShouldBe(1);

            ValidateDto(new ConsumePantryItemDto
            {
                ConsumedDate = new DateTime(1899, 1, 1)
            }).Count.ShouldBe(1);

            ValidateDto(new ConsumePantryItemDto
            {
                ConsumedDate = new DateTime(2026, 5, 1)
            }).ShouldBeEmpty();

            // UpdateDietaryPreferenceDto: exact max (30) passes, 31 fails, and concurrent invalid terms report deterministically
            var exactMaxTerms = Enumerable.Range(1, PreferenceConsts.MaxWatchedTermsCount)
                .Select(i => $"term{i:D2}")
                .ToList();
            ValidateDto(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = exactMaxTerms,
                ShowAlertsOnScreen = true
            }).ShouldBeEmpty();

            var thirtyValidPlusOneShort = exactMaxTerms.Append("x").ToList();
            var prefErrors = ValidateDto(new UpdateDietaryPreferenceDto
            {
                WatchedTerms = thirtyValidPlusOneShort,
                ShowAlertsOnScreen = true
            });
            prefErrors.Count.ShouldBe(2);
            prefErrors.ShouldContain(e => e.ErrorMessage != null && e.ErrorMessage.Contains("2"));
            prefErrors.ShouldContain(e => e.ErrorMessage != null && e.ErrorMessage.Contains("30"));

            // SaveExternalProductDto, CreateProductDto, UpdateProductDto, CreateManualProductDto
            ValidateDto(new SaveExternalProductDto
            {
                Barcode = "7790895000997",
                Name = "Valid",
                Category = ItemCategory.Snacks,
                ImageUrl = "https://images.openfoodfacts.org/test.jpg",
                NutriScore = "e",
                NovaGroup = 4
            }).ShouldBeEmpty();

            ValidateDto(new SaveExternalProductDto
            {
                Barcode = "7790895000997",
                Name = "Invalid",
                Category = ItemCategory.Undefined,
                NutriScore = "i",
                NovaGroup = 5
            }).Count.ShouldBe(3);

            ValidateDto(new SaveExternalProductDto
            {
                Barcode = "7790895000997",
                Name = "InvalidImage",
                Category = ItemCategory.Snacks,
                ImageUrl = "http://insecure.example.com/img.png"
            }).Count.ShouldBe(1);

            ValidateDto(new CreateManualProductDto
            {
                Barcode = "779-ABC",
                Name = "Homemade",
                Category = ItemCategory.Bakery
            }).ShouldNotBeEmpty();

            ValidateDto(new CreateManualProductDto
            {
                Barcode = null,
                Name = "Homemade",
                Category = ItemCategory.Bakery
            }).ShouldBeEmpty();

            // GetExternalProductByBarcodeDto & SearchExternalProductsDto
            ValidateDto(new GetExternalProductByBarcodeDto { Barcode = "   " }).ShouldNotBeEmpty();
            ValidateDto(new GetExternalProductByBarcodeDto { Barcode = "12345abc" }).ShouldNotBeEmpty();
            ValidateDto(new GetExternalProductByBarcodeDto { Barcode = " 7790895000997 " }).ShouldBeEmpty();
            ValidateDto(new SearchExternalProductsDto { Query = " a ", SkipCount = 0, MaxResultCount = 10 }).ShouldNotBeEmpty();
            ValidateDto(new SearchExternalProductsDto { Query = "yogur", SkipCount = -1, MaxResultCount = 51 }).Count.ShouldBeGreaterThanOrEqualTo(2);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public async Task ProductAppService_SaveFromExternal_Should_Handle_Concurrent_Insert_Race_And_Selective_Backfill()
    {
        var repository = Substitute.For<IRepository<Product, Guid>>();
        var uowManager = Substitute.For<IUnitOfWorkManager>();
        var uow = Substitute.For<IUnitOfWork>();
        uowManager.Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>()).Returns(uow);

        var mapper = Substitute.For<IObjectMapper>();
        mapper.Map<Product, ProductDto>(Arg.Any<Product>()).Returns(ci =>
        {
            var p = ci.Arg<Product>();
            return new ProductDto
            {
                Id = p.Id,
                Barcode = p.Barcode,
                Name = p.Name,
                Category = p.Category,
                Brand = p.Brand,
                Quantity = p.Quantity,
                Ingredients = p.Ingredients,
                Allergens = p.Allergens,
                ExternalCategories = p.ExternalCategories,
                ImageUrl = p.ImageUrl,
                NutriScore = p.NutriScore,
                NovaGroup = p.NovaGroup
            };
        });

        var service = CreateProductAppService(repository, uowManager, mapper);

        // 1. Concurrent insert race: initial FindAsync returns null, InsertAsync throws unique conflict,
        //    catch block finds the winning concurrent record and merges missing metadata!
        var concurrentWinner = new Product(Guid.NewGuid(), "7790001112223", "Winner", ItemCategory.Dairy);
        repository.FindAsync(Arg.Any<Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns((Product?)null, concurrentWinner);
        repository.InsertAsync(Arg.Any<Product>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Simulated UNIQUE constraint race"));

        var recovered = await service.SaveFromExternalAsync(new SaveExternalProductDto
        {
            Barcode = "7790001112223",
            Name = "Loser Name Should Not Overwrite",
            Category = ItemCategory.Snacks,
            Brand = "Filled Brand",
            Quantity = "500 g",
            Ingredients = "Leche",
            Allergens = "en:milk",
            ExternalCategories = "Lácteos",
            ImageUrl = "https://images.openfoodfacts.org/winner.jpg",
            NutriScore = "b",
            NovaGroup = 2
        });

        recovered.Id.ShouldBe(concurrentWinner.Id);
        recovered.Name.ShouldBe("Winner");
        recovered.Brand.ShouldBe("Filled Brand");
        recovered.Quantity.ShouldBe("500 g");
        recovered.Ingredients.ShouldBe("Leche");
        recovered.Allergens.ShouldBe("en:milk");
        recovered.ExternalCategories.ShouldBe("Lácteos");
        recovered.ImageUrl.ShouldBe("https://images.openfoodfacts.org/winner.jpg");
        recovered.NutriScore.ShouldBe("B");
        recovered.NovaGroup.ShouldBe(2);
        await repository.Received(1).UpdateAsync(concurrentWinner, autoSave: true, Arg.Any<CancellationToken>());

        // 2. Genuine DB outage when product STILL does not exist -> rethrows original exception
        repository.FindAsync(Arg.Any<Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns((Product?)null, (Product?)null);
        await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SaveFromExternalAsync(new SaveExternalProductDto
            {
                Barcode = "7790009998887",
                Name = "Outage",
                Category = ItemCategory.Other
            }));

        // 3. Individual field backfill branches (one optional field missing at a time)
        var baseDto = () => new SaveExternalProductDto
        {
            Barcode = "7790001112223",
            Name = "New",
            Category = ItemCategory.Other,
            Brand = "B",
            Quantity = "100g",
            Ingredients = "I",
            Allergens = "A",
            ExternalCategories = "E",
            ImageUrl = "https://images.openfoodfacts.org/a.jpg",
            NutriScore = "A",
            NovaGroup = 1
        };

        var partialVariants = new[]
        {
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, null, "100g", "I", "A", "E", "https://images.openfoodfacts.org/a.jpg", "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", null, "I", "A", "E", "https://images.openfoodfacts.org/a.jpg", "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", null, "A", "E", "https://images.openfoodfacts.org/a.jpg", "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", "I", null, "E", "https://images.openfoodfacts.org/a.jpg", "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", "I", "A", null, "https://images.openfoodfacts.org/a.jpg", "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", "I", "A", "E", null, "A", 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", "I", "A", "E", "https://images.openfoodfacts.org/a.jpg", null, 1),
            new Product(Guid.NewGuid(), "7790001112223", "P", ItemCategory.Other, "B", "100g", "I", "A", "E", "https://images.openfoodfacts.org/a.jpg", "A", null),
        };

        foreach (var variant in partialVariants)
        {
            repository.ClearReceivedCalls();
            repository.FindAsync(Arg.Any<Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(variant);

            var updated = await service.SaveFromExternalAsync(baseDto());
            updated.Brand.ShouldBe("B");
            updated.Quantity.ShouldBe("100g");
            updated.Ingredients.ShouldBe("I");
            updated.Allergens.ShouldBe("A");
            updated.ExternalCategories.ShouldBe("E");
            updated.ImageUrl.ShouldBe("https://images.openfoodfacts.org/a.jpg");
            updated.NutriScore.ShouldBe("A");
            updated.NovaGroup.ShouldBe(1);
            await repository.Received(1).UpdateAsync(variant, autoSave: true, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task ProductAppService_CreateManualAsync_Should_Use_Fallback_Barcode_After_Five_Collisions()
    {
        var repository = Substitute.For<IRepository<Product, Guid>>();
        var uowManager = Substitute.For<IUnitOfWorkManager>();
        var mapper = Substitute.For<IObjectMapper>();
        mapper.Map<Product, ProductDto>(Arg.Any<Product>()).Returns(ci => new ProductDto
        {
            Id = ci.Arg<Product>().Id,
            Barcode = ci.Arg<Product>().Barcode,
            Name = ci.Arg<Product>().Name,
            Category = ci.Arg<Product>().Category
        });

        // Simulate collision on all 5 primary generation attempts -> forces fallback long suffix branch
        var existingCollision = new Product(Guid.NewGuid(), "MANUAL-000000000001", "Existing", ItemCategory.Other);
        repository.FindAsync(Arg.Any<Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(existingCollision);

        var service = CreateProductAppService(repository, uowManager, mapper);
        var created = await service.CreateManualAsync(new CreateManualProductDto
        {
            Barcode = null,
            Name = "Pan Casero",
            Category = ItemCategory.Bakery
        });

        created.Barcode.ShouldStartWith(ProductConsts.ManualBarcodePrefix);
        created.Barcode.Length.ShouldBe(ProductConsts.MaxBarcodeLength);
        await repository.Received(5).FindAsync(Arg.Any<Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PantryAppService_Should_Reject_Consuming_Discarded_Item_And_Deactivate_Warning_When_Product_Missing()
    {
        var userId = Guid.NewGuid();
        var discardedItem = new PantryItem(Guid.NewGuid(), userId, Guid.NewGuid(), state: PantryItemState.Discarded);
        var activeOrphanItem = new PantryItem(Guid.NewGuid(), userId, Guid.NewGuid(), expirationDate: DateTime.Today.AddDays(1), state: PantryItemState.Active);
        var dietaryWarning = new PantryItemWarning(Guid.NewGuid(), activeOrphanItem.Id, PreferenceConsts.DietaryPreferenceWarningType, "Warning", isActive: true);

        var pantryRepo = Substitute.For<IRepository<PantryItem, Guid>>();
        var productRepo = Substitute.For<IRepository<Product, Guid>>();
        var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
        var preferenceRepo = Substitute.For<IRepository<UserDietaryPreference, Guid>>();

        pantryRepo.GetAsync(discardedItem.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(discardedItem);
        pantryRepo.GetAsync(activeOrphanItem.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(activeOrphanItem);
        productRepo.FindAsync(activeOrphanItem.ProductId, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns((Product?)null);

        warningRepo.GetListAsync(Arg.Any<Expression<Func<PantryItemWarning, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItemWarning>()));
        warningRepo.FindAsync(Arg.Any<Expression<Func<PantryItemWarning, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(dietaryWarning);

        var expirationManager = new PantryExpirationManager(pantryRepo, productRepo, warningRepo);
        var dietaryManager = new DietaryWarningManager(warningRepo);

        var service = CreatePantryAppService(userId, pantryRepo, productRepo, warningRepo, preferenceRepo, expirationManager, dietaryManager);

        // 1. Discarded -> Consumed is an illegal transition (P2-2)
        var ex = await Should.ThrowAsync<BusinessException>(() => service.ConsumeAsync(discardedItem.Id));
        ex.Code.ShouldBe(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);

        // 2. Active item whose Product was deleted -> ConsumeAsync still deactivates active dietary warning
        var consumedDto = await service.ConsumeAsync(activeOrphanItem.Id, new ConsumePantryItemDto
        {
            ConsumedDate = new DateTime(2026, 11, 20)
        });

        consumedDto.State.ShouldBe(PantryItemState.Consumed);
        consumedDto.ProductName.ShouldBe(string.Empty);
        dietaryWarning.IsActive.ShouldBeFalse();
        await warningRepo.Received(1).UpdateAsync(dietaryWarning, autoSave: true, Arg.Any<CancellationToken>());

        // 3. UpdateAsync on active item with missing product falls back cleanly to ItemCategory.Undefined
        var activeOrphan2 = new PantryItem(Guid.NewGuid(), userId, Guid.NewGuid(), state: PantryItemState.Active);
        pantryRepo.GetAsync(activeOrphan2.Id, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(activeOrphan2);
        productRepo.FindAsync(activeOrphan2.ProductId, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns((Product?)null);

        var updatedDto = await service.UpdateAsync(activeOrphan2.Id, new UpdatePantryItemDto
        {
            Quantity = 2m,
            Unit = "kg",
            ExpirationDate = null,
            PrivateNotes = "Still works"
        });
        updatedDto.PrivateNotes.ShouldBe("Still works");
    }

    [Fact]
    public async Task IntegrationMetricsAppService_Should_Handle_Null_Input_And_Both_Clock_Kinds()
    {
        var nowUtc = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        var logs = new List<ExternalApiCallLog>
        {
            new(Guid.NewGuid(), ExternalApiConsts.Operations.BarcodeLookup, ExternalApiConsts.Outcomes.Found, 200, 120, 13)
        };
        typeof(ExternalApiCallLog).GetProperty(nameof(ExternalApiCallLog.CreationTime))!
            .SetValue(logs[0], nowUtc.AddHours(-1));

        var logRepo = Substitute.For<IRepository<ExternalApiCallLog, Guid>>();
        logRepo.GetQueryableAsync().Returns(Task.FromResult(logs.AsQueryable()));

        var asyncExecuter = DispatchProxy.Create<IAsyncQueryableExecuter, SyncQueryableExecuterProxy>();

        // 1. Clock.Kind == Utc + null input + explicit Utc/Local inputs
        var utcClock = Substitute.For<IClock>();
        utcClock.Kind.Returns(DateTimeKind.Utc);
        utcClock.Now.Returns(nowUtc);
        utcClock.Normalize(Arg.Any<DateTime>()).Returns(ci =>
        {
            var dt = ci.Arg<DateTime>();
            return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        });

        var utcService = CreateIntegrationMetricsAppService(logRepo, utcClock, asyncExecuter);
        var defaultSummary = await utcService.GetSummaryAsync(null!);
        defaultSummary.TotalCalls.ShouldBe(1);
        defaultSummary.FromUtc.ShouldBe(nowUtc.AddDays(-7));
        defaultSummary.ToUtc.ShouldBe(nowUtc);

        var explicitUtcSummary = await utcService.GetSummaryAsync(new GetIntegrationMetricsInput
        {
            FromUtc = nowUtc.AddHours(-2),
            ToUtc = nowUtc
        });
        explicitUtcSummary.TotalCalls.ShouldBe(1);

        // 2. Clock.Kind == Unspecified with Utc input (converts to Local) and Unspecified input (keeps value)
        var localClock = Substitute.For<IClock>();
        localClock.Kind.Returns(DateTimeKind.Unspecified);
        localClock.Now.Returns(nowUtc.ToLocalTime());

        var localService = CreateIntegrationMetricsAppService(logRepo, localClock, asyncExecuter);
        var localSummary = await localService.GetSummaryAsync(new GetIntegrationMetricsInput
        {
            FromUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Unspecified),
            ToUtc = nowUtc.AddDays(1)
        });
        localSummary.FromUtc.Kind.ShouldBe(DateTimeKind.Unspecified);
        localSummary.ToUtc.Kind.ShouldBe(DateTimeKind.Local);
    }

    [Theory]
    [MemberData(nameof(MultiLanguageCultures))]
    public async Task OpenFoodFactsProductCatalogClient_Should_Handle_Hostile_Payloads_And_Log_NotFound_For_Blank_Code_Hits(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            // 1. Search hits with ONLY blank barcodes -> returns empty AND logs NotFound (Fix P2-3)
            var callLogger = Substitute.For<IExternalApiCallLogger>();
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"count":2,"hits":[{"code":null,"product_name":"Ghost"},{"code":"   ","product_name":"Blank"}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
            var client = CreateOffClient(handler, callLogger);

            var searchResult = await client.SearchByTextAsync("ghost", skipCount: -10, maxResultCount: 0);
            searchResult.TotalCount.ShouldBe(0);
            searchResult.Items.ShouldBeEmpty();
            await callLogger.Received(1).LogCallAsync(
                ExternalApiConsts.Operations.TextSearch,
                ExternalApiConsts.Outcomes.NotFound,
                200,
                Arg.Any<int>(),
                5);

            // 2. Caller-initiated cancellation rethrows WITHOUT logging telemetry
            callLogger.ClearReceivedCalls();
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var cancelHandler = new StubHttpMessageHandler((_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var cancelClient = CreateOffClient(cancelHandler, callLogger);
            await Should.ThrowAsync<OperationCanceledException>(() => cancelClient.GetByBarcodeAsync("7790895000997", cts.Token));
            await callLogger.DidNotReceiveWithAnyArgs().LogCallAsync(default!, default!, default, default, default);

            // 3. Non-JSON WAF HTML response -> ServiceUnavailableException
            var htmlHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><body>Blocked</body></html>", Encoding.UTF8, "text/html")
            });
            var htmlClient = CreateOffClient(htmlHandler, callLogger);
            await Should.ThrowAsync<ServiceUnavailableException>(() => htmlClient.GetByBarcodeAsync("7790895000997"));

            // 4. Logger failure never breaks successful barcode response
            var failingLogger = Substitute.For<IExternalApiCallLogger>();
            failingLogger.LogCallAsync(default!, default!, default, default, default)
                .ThrowsAsyncForAnyArgs(new InvalidOperationException("Telemetry DB down"));
            var arrayPayloadHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"status":"success","product":{"code":"7790895000997","product_name":"Galletitas","brands":["Bagley",""],"categories":["Snacks","Dulces"],"ingredients_text":"Harina","allergens":"","image_front_url":"http://insecure.com/a.jpg","image_url":"https://images.openfoodfacts.org/fallback.jpg","nutriscore_grade":"d","nova_group":"3"}}""",
                    Encoding.UTF8,
                    "application/json")
            });
            var resilientClient = CreateOffClient(arrayPayloadHandler, failingLogger);
            var product = await resilientClient.GetByBarcodeAsync("7790895000997");
            product.ShouldNotBeNull();
            product.Brand.ShouldBe("Bagley");
            product.Category.ShouldBe("Snacks, Dulces");
            product.Allergens.ShouldBeNull();
            product.ImageUrl.ShouldBe("https://images.openfoodfacts.org/fallback.jpg");
            product.NutriScore.ShouldBe("D");
            product.NovaGroup.ShouldBe(3);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Theory]
    [InlineData("es", "Se superó el límite")]
    [InlineData("en", "External catalog rate limit exceeded")]
    [InlineData("de-DE", "External catalog rate limit exceeded")]
    public async Task ExternalCatalogRateLimitPolicy_Should_Write_Invariant_429_And_RetryAfter_Across_Cultures(
        string cultureName,
        string expectedLocalizedMessage)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            var localizer = Substitute.For<IStringLocalizer<SmartPantryResource>>();
            localizer[ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode].Returns(
                new LocalizedString(
                    ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode,
                    expectedLocalizedMessage,
                    resourceNotFound: false));

            var services = new ServiceCollection()
                .AddSingleton(localizer)
                .BuildServiceProvider();

            var httpContext = new DefaultHttpContext
            {
                RequestServices = services
            };
            httpContext.Request.Path = "/api/app/external-product-catalog/search";
            httpContext.Response.Body = new MemoryStream();

            var lease = new FakeRejectedLease(TimeSpan.FromSeconds(12.3));
            await ExternalCatalogRateLimitPolicy.WriteRejectedResponseAsync(
                new OnRejectedContext { HttpContext = httpContext, Lease = lease },
                CancellationToken.None);

            httpContext.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
            httpContext.Response.Headers.RetryAfter.ToString().ShouldBe("13");

            httpContext.Response.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(httpContext.Response.Body);
            doc.RootElement.GetProperty("error").GetProperty("code").GetString()
                .ShouldBe(ExternalCatalogRateLimitConsts.RateLimitExceededErrorCode);
            doc.RootElement.GetProperty("error").GetProperty("message").GetString()
                .ShouldBe(expectedLocalizedMessage);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public async Task ExpirationWarningWorker_Should_Execute_Inside_Transactional_Uow_And_Swallow_Transient_Failures()
    {
        var uowManager = Substitute.For<IUnitOfWorkManager>();
        var uow = Substitute.For<IUnitOfWork>();
        uowManager.Begin(Arg.Any<AbpUnitOfWorkOptions>(), Arg.Any<bool>()).Returns(uow);

        var itemRepo = Substitute.For<IRepository<PantryItem, Guid>>();
        itemRepo.GetListAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItem>()));
        itemRepo.GetListAsync(Arg.Any<Expression<Func<PantryItem, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItem>()));
        var productRepo = Substitute.For<IRepository<Product, Guid>>();
        var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
        warningRepo.GetListAsync(Arg.Any<Expression<Func<PantryItemWarning, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<PantryItemWarning>()));
        var expirationManager = new PantryExpirationManager(itemRepo, productRepo, warningRepo);

        var services = new ServiceCollection()
            .AddSingleton(uowManager)
            .AddSingleton(expirationManager)
            .BuildServiceProvider();

        var worker = new TestableExpirationWarningWorker(
            new AbpAsyncTimer(),
            services.GetRequiredService<IServiceScopeFactory>());

        var workerLazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        workerLazyProvider.LazyGetService<ILoggerFactory>().Returns(NullLoggerFactory.Instance);
        workerLazyProvider.LazyGetService<ILoggerFactory>(Arg.Any<Func<IServiceProvider, object>>())
            .Returns(NullLoggerFactory.Instance);
        worker.LazyServiceProvider = workerLazyProvider;

        // 1. Happy path completes UoW transactionally
        await worker.ExecuteOnceAsync(services);
        await uow.Received(1).CompleteAsync(Arg.Any<CancellationToken>());

        // 2. Transient DB failure is caught and logged without crashing background timer
        itemRepo.GetListAsync(Arg.Any<Expression<Func<PantryItem, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Transient SQL timeout"));
        await Should.NotThrowAsync(() => worker.ExecuteOnceAsync(services));
    }

    private static List<ValidationResult> ValidateDto(object dto)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(dto, new ValidationContext(dto), results, validateAllProperties: true);
        return results;
    }

    private static ProductAppService CreateProductAppService(
        IRepository<Product, Guid> repository,
        IUnitOfWorkManager uowManager,
        IObjectMapper mapper)
    {
        var lazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyProvider.LazyGetRequiredService<IUnitOfWorkManager>().Returns(uowManager);
        lazyProvider.LazyGetRequiredService<IGuidGenerator>().Returns(SimpleGuidGenerator.Instance);
        lazyProvider.LazyGetRequiredService<IObjectMapper>().Returns(mapper);
        lazyProvider.LazyGetService<IObjectMapper>().Returns(mapper);
        lazyProvider.LazyGetService<IObjectMapper>(Arg.Any<Func<IServiceProvider, object>>()).Returns(mapper);

        var service = new ProductAppService(repository)
        {
            LazyServiceProvider = lazyProvider
        };
        return service;
    }

    private static PantryAppService CreatePantryAppService(
        Guid currentUserId,
        IRepository<PantryItem, Guid> pantryRepo,
        IRepository<Product, Guid> productRepo,
        IRepository<PantryItemWarning, Guid> warningRepo,
        IRepository<UserDietaryPreference, Guid> preferenceRepo,
        PantryExpirationManager expirationManager,
        DietaryWarningManager dietaryManager)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Id.Returns(currentUserId);
        currentUser.IsAuthenticated.Returns(true);

        var lazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyProvider.LazyGetRequiredService<ICurrentUser>().Returns(currentUser);
        lazyProvider.LazyGetRequiredService<IGuidGenerator>().Returns(SimpleGuidGenerator.Instance);
        lazyProvider.LazyGetRequiredService<IUnitOfWorkManager>().Returns(Substitute.For<IUnitOfWorkManager>());

        return new PantryAppService(
            pantryRepo,
            productRepo,
            warningRepo,
            preferenceRepo,
            expirationManager,
            dietaryManager)
        {
            LazyServiceProvider = lazyProvider
        };
    }

    private static IntegrationMetricsAppService CreateIntegrationMetricsAppService(
        IRepository<ExternalApiCallLog, Guid> logRepo,
        IClock clock,
        IAsyncQueryableExecuter asyncExecuter)
    {
        var lazyProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyProvider.LazyGetRequiredService<IClock>().Returns(clock);
        lazyProvider.LazyGetRequiredService<IAsyncQueryableExecuter>().Returns(asyncExecuter);

        return new IntegrationMetricsAppService(logRepo)
        {
            LazyServiceProvider = lazyProvider
        };
    }

    private static OpenFoodFactsProductCatalogClient CreateOffClient(
        HttpMessageHandler handler,
        IExternalApiCallLogger callLogger)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://world.openfoodfacts.org/")
        };
        var options = Options.Create(new OpenFoodFactsOptions
        {
            BaseUrl = "https://world.openfoodfacts.org/",
            SearchBaseUrl = "https://search.openfoodfacts.org/",
            UserAgent = "SmartPantryTest/1.0",
            TimeoutSeconds = 5
        });
        return new OpenFoodFactsProductCatalogClient(
            httpClient,
            options,
            callLogger,
            Substitute.For<ILogger<OpenFoodFactsProductCatalogClient>>());
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            : this((req, _) => responder(req))
        {
        }

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request, cancellationToken));
    }

    private sealed class FakeRejectedLease : RateLimitLease
    {
        private readonly TimeSpan _retryAfter;

        public FakeRejectedLease(TimeSpan retryAfter) => _retryAfter = retryAfter;
        public override bool IsAcquired => false;
        public override IEnumerable<string> MetadataNames => [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (metadataName == MetadataName.RetryAfter.Name)
            {
                metadata = _retryAfter;
                return true;
            }

            metadata = null;
            return false;
        }
    }

    public class SyncQueryableExecuterProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IAsyncQueryableExecuter.ToListAsync) && args is { Length: >= 1 })
            {
                var elementType = targetMethod.GetGenericArguments()[0];
                var toList = typeof(Enumerable).GetMethod(nameof(Enumerable.ToList))!.MakeGenericMethod(elementType);
                var list = toList.Invoke(null, [args[0]]);
                var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(list!.GetType());
                return fromResult.Invoke(null, [list]);
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    private sealed class TestableExpirationWarningWorker : ExpirationWarningWorker
    {
        public TestableExpirationWarningWorker(AbpAsyncTimer timer, IServiceScopeFactory scopeFactory)
            : base(timer, scopeFactory)
        {
        }

        public Task ExecuteOnceAsync(IServiceProvider serviceProvider)
            => DoWorkAsync(new PeriodicBackgroundWorkerContext(serviceProvider, CancellationToken.None));
    }
}
