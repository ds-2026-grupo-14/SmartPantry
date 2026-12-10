using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Guids;
using Xunit;

namespace SmartPantry;

public class AggressiveDomainAndI18nInvarianceTests
{
    public static TheoryData<string> SupportedAndHostileCultures() => new()
    {
        "es",
        "es-AR",
        "en",
        "en-US",
        "de-DE",
        "tr-TR",
        "ar-SA",
        "sv-SE",
        "fi-FI"
    };

    private static void RunWithCulture(string cultureName, Action action)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static async Task RunWithCultureAsync(string cultureName, Func<Task> action)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            await action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Theory]
    [MemberData(nameof(SupportedAndHostileCultures))]
    public void Product_Setters_And_Update_Should_Enforce_All_Boundaries_Invariantly_Across_Cultures(string cultureName)
    {
        RunWithCulture(cultureName, () =>
        {
            var maxBarcode = new string('7', ProductConsts.MaxBarcodeLength);
            var maxName = new string('A', ProductConsts.MaxNameLength);
            var maxBrand = new string('B', ProductConsts.MaxBrandLength);
            var maxQuantity = new string('Q', ProductConsts.MaxQuantityLength);
            var maxIngredients = new string('I', ProductConsts.MaxIngredientsLength);
            var maxAllergens = new string('L', ProductConsts.MaxAllergensLength);
            var maxExtCat = new string('C', ProductConsts.MaxExternalCategoriesLength);
            var maxHttpsUrl = "https://images.openfoodfacts.org/" + new string('x', ProductConsts.MaxImageUrlLength - 33);

            var product = new Product(
                Guid.NewGuid(),
                $"  {maxBarcode}  ",
                $"  {maxName}  ",
                ItemCategory.Dairy,
                $" {maxBrand} ",
                $" {maxQuantity} ",
                $" {maxIngredients} ",
                $" {maxAllergens} ",
                $" {maxExtCat} ",
                $" {maxHttpsUrl} ",
                " a ",
                1);

            product.Barcode.ShouldBe(maxBarcode);
            product.Name.ShouldBe(maxName);
            product.Brand.ShouldBe(maxBrand);
            product.Quantity.ShouldBe(maxQuantity);
            product.Ingredients.ShouldBe(maxIngredients);
            product.Allergens.ShouldBe(maxAllergens);
            product.ExternalCategories.ShouldBe(maxExtCat);
            product.ImageUrl.ShouldBe(maxHttpsUrl);
            product.NutriScore.ShouldBe("A");
            product.NovaGroup.ShouldBe(1);

            // Update normalizing blank optional fields to null
            product.Update(
                "Updated Name",
                ItemCategory.Other,
                brand: "   ",
                quantity: "",
                ingredients: "\t\n",
                allergens: "   ",
                externalCategories: " ",
                imageUrl: " ",
                nutriScore: " ",
                novaGroup: null);

            product.Name.ShouldBe("Updated Name");
            product.Category.ShouldBe(ItemCategory.Other);
            product.Brand.ShouldBeNull();
            product.Quantity.ShouldBeNull();
            product.Ingredients.ShouldBeNull();
            product.Allergens.ShouldBeNull();
            product.ExternalCategories.ShouldBeNull();
            product.ImageUrl.ShouldBeNull();
            product.NutriScore.ShouldBeNull();
            product.NovaGroup.ShouldBeNull();

            // Update boundary rejections (closing every overflow branch in Update + setters)
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, brand: new string('b', ProductConsts.MaxBrandLength + 1)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, quantity: new string('q', ProductConsts.MaxQuantityLength + 1)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, ingredients: new string('i', ProductConsts.MaxIngredientsLength + 1)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, allergens: new string('a', ProductConsts.MaxAllergensLength + 1)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, externalCategories: new string('c', ProductConsts.MaxExternalCategoriesLength + 1)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, imageUrl: "http://insecure.example.com/a.jpg"));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, imageUrl: "javascript:alert(1)"));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, imageUrl: "https://example.com/" + new string('u', ProductConsts.MaxImageUrlLength)));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, nutriScore: "i"));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, nutriScore: "F"));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, novaGroup: 0));
            Should.Throw<ArgumentException>(() => product.Update("Valid", ItemCategory.Dairy, novaGroup: 5));

            // Direct setter boundary rejections
            Should.Throw<ArgumentException>(() => product.SetBarcode(new string('1', ProductConsts.MaxBarcodeLength + 1)));
            Should.Throw<ArgumentException>(() => product.SetName(new string('n', ProductConsts.MaxNameLength + 1)));
            Should.Throw<ArgumentException>(() => product.SetCategory(ItemCategory.Undefined));
            Should.Throw<ArgumentException>(() => product.SetCategory((ItemCategory)999));
            Should.Throw<ArgumentException>(() => product.SetBrand(new string('b', ProductConsts.MaxBrandLength + 1)));
            Should.Throw<ArgumentException>(() => product.SetQuantity(new string('q', ProductConsts.MaxQuantityLength + 1)));
            Should.Throw<ArgumentException>(() => product.SetIngredients(new string('i', ProductConsts.MaxIngredientsLength + 1)));
            Should.Throw<ArgumentException>(() => product.SetAllergens(new string('a', ProductConsts.MaxAllergensLength + 1)));

            // Nutri-Score A..E and NovaGroup 1..4 all succeed regardless of Turkish/other culture casing
            foreach (var grade in new[] { "a", "b", "c", "d", "e", "A", "B", "C", "D", "E" })
            {
                product.SetNutriScore(grade);
                product.NutriScore.ShouldBe(grade.ToUpperInvariant());
            }

            foreach (var nova in new[] { 1, 2, 3, 4 })
            {
                product.SetNovaGroup(nova);
                product.NovaGroup.ShouldBe(nova);
            }
        });
    }

    [Theory]
    [MemberData(nameof(SupportedAndHostileCultures))]
    public void PantryItem_And_Warning_Should_Enforce_All_Invariants_And_Boundaries_Across_Cultures(string cultureName)
    {
        RunWithCulture(cultureName, () =>
        {
            var userId = Guid.NewGuid();
            var productId = Guid.NewGuid();

            // Empty Guid guards
            Should.Throw<BusinessException>(() => new PantryItem(Guid.NewGuid(), Guid.Empty, productId))
                .Code.ShouldBe("SmartPantry:PantryItem:InvalidUserId");

            Should.Throw<BusinessException>(() => new PantryItem(Guid.NewGuid(), userId, Guid.Empty))
                .Code.ShouldBe("SmartPantry:PantryItem:InvalidProductId");

            Should.Throw<BusinessException>(() => new PantryItemWarning(Guid.NewGuid(), Guid.Empty, "Expiration", "Msg"))
                .Code.ShouldBe("SmartPantry:PantryItemWarning:InvalidPantryItemId");

            // Consumed state with valid and invalid consumedDate in constructor
            var consumed = new PantryItem(
                Guid.NewGuid(),
                userId,
                productId,
                expirationDate: new DateTime(2024, 2, 29, 23, 59, 59),
                state: PantryItemState.Consumed,
                quantity: PantryConsts.MaxQuantityDecimal,
                unit: new string('u', PantryConsts.MaxUnitLength),
                privateNotes: "<script>alert('xss')</script> 🥛 café",
                consumedDate: new DateTime(2026, 11, 5, 14, 30, 0));

            consumed.ExpirationDate.ShouldBe(new DateTime(2024, 2, 29));
            consumed.ConsumedDate.ShouldBe(new DateTime(2026, 11, 5));
            consumed.Quantity.ShouldBe(PantryConsts.MaxQuantityDecimal);
            consumed.Unit!.Length.ShouldBe(PantryConsts.MaxUnitLength);
            consumed.PrivateNotes.ShouldBe("<script>alert('xss')</script> 🥛 café");

            Should.Throw<BusinessException>(() => new PantryItem(
                    Guid.NewGuid(),
                    userId,
                    productId,
                    state: PantryItemState.Consumed,
                    consumedDate: new DateTime(1899, 12, 31)))
                .Code.ShouldBe("SmartPantry:PantryItem:InvalidConsumedDate");

            // Upper quantity overflow protection (prevents SQL decimal(18,2) overflow)
            Should.Throw<BusinessException>(() => consumed.SetQuantity(PantryConsts.MaxQuantityDecimal + 0.01m))
                .Code.ShouldBe("SmartPantry:PantryItem:InvalidQuantity");

            Should.Throw<BusinessException>(() => consumed.SetQuantity(decimal.MaxValue))
                .Code.ShouldBe("SmartPantry:PantryItem:InvalidQuantity");

            // Exact calendar boundaries
            consumed.SetExpirationDate(new DateTime(PantryConsts.MinCalendarYear, 1, 1));
            consumed.ExpirationDate.ShouldBe(new DateTime(1900, 1, 1));
            consumed.SetExpirationDate(new DateTime(PantryConsts.MaxCalendarYear, 12, 31));
            consumed.ExpirationDate.ShouldBe(new DateTime(2100, 12, 31));

            // Consume without date clears ConsumedDate
            consumed.Consume(null);
            consumed.State.ShouldBe(PantryItemState.Consumed);
            consumed.ConsumedDate.ShouldBeNull();

            // PantryItemWarning max bounds & invalid arguments
            var validWarning = new PantryItemWarning(
                Guid.NewGuid(),
                consumed.Id,
                new string('T', PantryWarningConsts.MaxWarningTypeLength),
                new string('M', PantryWarningConsts.MaxMessageLength));
            validWarning.IsActive.ShouldBeTrue();
            validWarning.Deactivate();
            validWarning.IsActive.ShouldBeFalse();
            validWarning.Reactivate("Updated");
            validWarning.IsActive.ShouldBeTrue();
            validWarning.Message.ShouldBe("Updated");

            Should.Throw<ArgumentException>(() => new PantryItemWarning(Guid.NewGuid(), consumed.Id, " ", "msg"));
            Should.Throw<ArgumentException>(() => new PantryItemWarning(Guid.NewGuid(), consumed.Id, "Expiration", " "));
            Should.Throw<ArgumentException>(() => validWarning.UpdateMessage(new string('X', PantryWarningConsts.MaxMessageLength + 1)));
        });
    }

    [Theory]
    [MemberData(nameof(SupportedAndHostileCultures))]
    public async Task PantryExpirationManager_Should_Cover_Empty_MissingProduct_AllCategories_And_Invariant_Dates(string cultureName)
    {
        await RunWithCultureAsync(cultureName, async () =>
        {
            var itemsDb = new List<PantryItem>();
            var productsDb = new List<Product>();
            var warningsDb = new List<PantryItemWarning>();

            var itemRepo = Substitute.For<IRepository<PantryItem, Guid>>();
            var productRepo = Substitute.For<IRepository<Product, Guid>>();
            var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
            var guidGen = Substitute.For<IGuidGenerator>();
            guidGen.Create().Returns(_ => Guid.NewGuid());

            itemRepo.GetListAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(itemsDb.ToList()));
            itemRepo.GetListAsync(Arg.Any<System.Linq.Expressions.Expression<Func<PantryItem, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var pred = ci.ArgAt<System.Linq.Expressions.Expression<Func<PantryItem, bool>>>(0).Compile();
                    return Task.FromResult(itemsDb.Where(pred).ToList());
                });
            productRepo.GetListAsync(Arg.Any<System.Linq.Expressions.Expression<Func<Product, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var pred = ci.ArgAt<System.Linq.Expressions.Expression<Func<Product, bool>>>(0).Compile();
                    return Task.FromResult(productsDb.Where(pred).ToList());
                });
            warningRepo.GetListAsync(Arg.Any<System.Linq.Expressions.Expression<Func<PantryItemWarning, bool>>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var pred = ci.ArgAt<System.Linq.Expressions.Expression<Func<PantryItemWarning, bool>>>(0).Compile();
                    return Task.FromResult(warningsDb.Where(pred).ToList());
                });
            warningRepo.InsertAsync(Arg.Any<PantryItemWarning>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var w = ci.ArgAt<PantryItemWarning>(0);
                    warningsDb.Add(w);
                    return Task.FromResult(w);
                });
            warningRepo.UpdateAsync(Arg.Any<PantryItemWarning>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult(ci.ArgAt<PantryItemWarning>(0)));

            var manager = new PantryExpirationManager(itemRepo, productRepo, warningRepo, guidGen);

            // 1. Empty pantry returns 0 immediately
            (await manager.ProcessExpirationsAsync(new DateTime(2026, 10, 10))).ShouldBe(0);

            // 2. All 14 ItemCategory values return deterministic thresholds regardless of culture
            manager.GetThresholdDays(ItemCategory.Dairy).ShouldBe(2);
            manager.GetThresholdDays(ItemCategory.MeatAndFish).ShouldBe(2);
            manager.GetThresholdDays(ItemCategory.Bakery).ShouldBe(3);
            manager.GetThresholdDays(ItemCategory.FruitsAndVegetables).ShouldBe(3);
            manager.GetThresholdDays(ItemCategory.DryGoods).ShouldBe(7);
            manager.GetThresholdDays(ItemCategory.CannedGoods).ShouldBe(7);
            manager.GetThresholdDays(ItemCategory.Pasta).ShouldBe(7);
            foreach (var fallbackCategory in new[]
            {
                ItemCategory.Undefined,
                ItemCategory.Beverages,
                ItemCategory.Snacks,
                ItemCategory.Condiments,
                ItemCategory.Frozen,
                ItemCategory.Cleaning,
                ItemCategory.Other
            })
            {
                manager.GetThresholdDays(fallbackCategory).ShouldBe(PantryWarningConsts.DefaultThresholdDays);
            }

            // 3. Item with missing Product falls back to DefaultThresholdDays = 3 and formats date with '/'
            var today = new DateTime(2026, 10, 10);
            var orphanItem = new PantryItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), today.AddDays(3));
            var beyondThresholdOrphan = new PantryItem(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), today.AddDays(4));
            itemsDb.Add(orphanItem);
            itemsDb.Add(beyondThresholdOrphan);

            var activeCount = await manager.ProcessExpirationsAsync(today);
            activeCount.ShouldBe(1);
            warningsDb.Count.ShouldBe(1);
            warningsDb[0].PantryItemId.ShouldBe(orphanItem.Id);
            warningsDb[0].Message.ShouldBe("Próximo a vencer el 13/10/2026");

            // 4. Null referenceLocalDate exercises GetArgentinaLocalDate()
            var localToday = manager.GetArgentinaLocalDate();
            localToday.TimeOfDay.ShouldBe(TimeSpan.Zero);
            await manager.ProcessExpirationsAsync(referenceLocalDate: null);
        });
    }

    [Theory]
    [MemberData(nameof(SupportedAndHostileCultures))]
    public async Task DietaryWarningManager_And_Normalizer_Should_Be_Culture_Invariant_Across_Full_Combinatorial_Matrix(string cultureName)
    {
        await RunWithCultureAsync(cultureName, async () =>
        {
            var warningRepo = Substitute.For<IRepository<PantryItemWarning, Guid>>();
            var manager = new DietaryWarningManager(warningRepo);
            var userId = Guid.NewGuid();

            // Turkish-I, accents, Unicode combining diacritics, semicolons, multi-spaces
            DietaryTermNormalizer.NormalizeTerm("  Maní;  Tostado\t").ShouldBe("mani tostado");
            DietaryTermNormalizer.NormalizeTerm("İSTANBUL").ShouldBe("istanbul");
            DietaryTermNormalizer.NormalizeTerm("GLUTEN").ShouldBe("gluten");
            DietaryTermNormalizer.NormalizeTerm(";;;").ShouldBe(string.Empty);

            var activePref = new UserDietaryPreference(Guid.NewGuid(), userId, ["Maní", "Gluten", "Leche"], showAlertsOnScreen: true);
            var disabledPref = new UserDietaryPreference(Guid.NewGuid(), userId, ["gluten"], showAlertsOnScreen: false);
            var emptyPref = new UserDietaryPreference(Guid.NewGuid(), userId, Array.Empty<string>(), showAlertsOnScreen: true);

            // Combinatorial matrix over (preference state) x (ingredients present?) x (allergens present?) x (match?)
            manager.Evaluate("Harina", "en:gluten", null).Status.ShouldBe(DietaryVerificationStatus.NotConfigured);
            manager.Evaluate("Harina", "en:gluten", disabledPref).Status.ShouldBe(DietaryVerificationStatus.NotConfigured);
            manager.Evaluate("Harina", "en:gluten", emptyPref).Status.ShouldBe(DietaryVerificationStatus.NotConfigured);

            // Match in ingredients even when allergens is null -> Warning (BR-002)
            var matchIngredientsOnly = manager.Evaluate("Pasta de MANÍ", null, activePref);
            matchIngredientsOnly.Status.ShouldBe(DietaryVerificationStatus.Warning);
            matchIngredientsOnly.MatchedTerms.ShouldBe(["mani"]);

            // Match in allergens even when ingredients is null -> Warning (BR-002)
            var matchAllergensOnly = manager.Evaluate(null, "en:gluten, leche", activePref);
            matchAllergensOnly.Status.ShouldBe(DietaryVerificationStatus.Warning);
            matchAllergensOnly.MatchedTerms.ShouldBe(["gluten", "leche"]);

            // No match + missing ingredients OR missing allergens -> Unverifiable (NEVER Compatible!)
            manager.Evaluate(null, "soja", activePref).Status.ShouldBe(DietaryVerificationStatus.Unverifiable);
            manager.Evaluate("Agua, azúcar", null, activePref).Status.ShouldBe(DietaryVerificationStatus.Unverifiable);
            manager.Evaluate("   ", "   ", activePref).Status.ShouldBe(DietaryVerificationStatus.Unverifiable);

            // Both present + no match -> Compatible
            var compatible = manager.Evaluate("Agua mineral, sal marina", "ninguno", activePref);
            compatible.Status.ShouldBe(DietaryVerificationStatus.Compatible);
            compatible.MatchedTerms.ShouldBeEmpty();

            // SyncItemsDietaryWarningsAsync with empty items returns 0 without hitting DB
            var syncedEmpty = await manager.SyncItemsDietaryWarningsAsync(
                Array.Empty<PantryItem>(),
                new Dictionary<Guid, Product>(),
                activePref);
            syncedEmpty.ShouldBe(0);
            await warningRepo.DidNotReceiveWithAnyArgs().GetListAsync(
                Arg.Any<System.Linq.Expressions.Expression<Func<PantryItemWarning, bool>>>(),
                default,
                default);

            // SyncItemsDietaryWarningsAsync with missing product in dictionary treats composition as missing -> Unverifiable
            var orphanItem = new PantryItem(Guid.NewGuid(), userId, Guid.NewGuid(), state: PantryItemState.Active);
            warningRepo.GetListAsync(
                    Arg.Any<System.Linq.Expressions.Expression<Func<PantryItemWarning, bool>>>(),
                    Arg.Any<bool>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new List<PantryItemWarning>()));

            var syncedMissingProduct = await manager.SyncItemsDietaryWarningsAsync(
                [orphanItem],
                new Dictionary<Guid, Product>(),
                activePref);
            syncedMissingProduct.ShouldBe(1);
            await warningRepo.Received(1).InsertAsync(
                Arg.Is<PantryItemWarning>(w =>
                    w.PantryItemId == orphanItem.Id &&
                    w.Message == DietaryWarningManager.UnverifiableWarningMessage),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public void ExternalApiCallLog_Should_Enforce_All_Boundaries()
    {
        var validMin = new ExternalApiCallLog(
            Guid.NewGuid(),
            ExternalApiConsts.Operations.BarcodeLookup,
            ExternalApiConsts.Outcomes.Found,
            httpStatusCode: 100,
            durationMs: 0,
            queryTermLength: 0);
        validMin.HttpStatusCode.ShouldBe(100);
        validMin.DurationMs.ShouldBe(0);

        var validMax = new ExternalApiCallLog(
            Guid.NewGuid(),
            ExternalApiConsts.Operations.TextSearch,
            ExternalApiConsts.Outcomes.ServiceUnavailable,
            httpStatusCode: 599,
            durationMs: int.MaxValue,
            queryTermLength: int.MaxValue);
        validMax.HttpStatusCode.ShouldBe(599);

        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "", "Found", 200, 10, 5))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidOperationType");
        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "BarcodeLookup", "Unknown", 200, 10, 5))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidOutcomeStatus");
        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "BarcodeLookup", "Found", 99, 10, 5))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidHttpStatusCode");
        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "BarcodeLookup", "Found", 600, 10, 5))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:InvalidHttpStatusCode");
        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "BarcodeLookup", "Found", 200, -1, 5))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:NegativeDuration");
        Should.Throw<BusinessException>(() => new ExternalApiCallLog(Guid.NewGuid(), "BarcodeLookup", "Found", 200, 10, -1))
            .Code.ShouldBe("SmartPantry:ExternalApiCallLog:NegativeQueryLength");
    }

    [Fact]
    public void All_SmartPantry_Domain_Error_Codes_And_Placeholders_Should_Have_Parity_Between_Es_And_En()
    {
        var esTexts = LoadLocalizationTexts("es.json");
        var enTexts = LoadLocalizationTexts("en.json");

        var requiredErrorCodes = new[]
        {
            SmartPantryDomainErrorCodes.DuplicateProductBarcode,
            SmartPantryDomainErrorCodes.CannotEditClosedPantryItem,
            "SmartPantry:PantryItem:InvalidQuantity",
            "SmartPantry:PantryItem:InvalidUserId",
            "SmartPantry:PantryItem:InvalidProductId",
            "SmartPantry:PantryItem:UnitTooLong",
            "SmartPantry:PantryItem:InvalidExpirationDate",
            "SmartPantry:PantryItem:NotesTooLong",
            "SmartPantry:PantryItem:InvalidConsumedDate",
            "SmartPantry:PantryItemWarning:InvalidPantryItemId",
            "SmartPantry:UserDietaryPreference:InvalidUserId",
            "SmartPantry:UserDietaryPreference:TermTooShort",
            "SmartPantry:UserDietaryPreference:TermTooLong",
            "SmartPantry:UserDietaryPreference:TooManyWatchedTerms",
            "SmartPantry:UserDietaryPreference:WatchedTermsOverflow",
            "SmartPantry:ExternalApiCallLog:InvalidOperationType",
            "SmartPantry:ExternalApiCallLog:InvalidOutcomeStatus",
            "SmartPantry:ExternalApiCallLog:InvalidHttpStatusCode",
            "SmartPantry:ExternalApiCallLog:NegativeDuration",
            "SmartPantry:ExternalApiCallLog:NegativeQueryLength",
            "SmartPantry:IntegrationMetrics:InvalidDateRange",
            "SmartPantry:ExternalCatalog:RateLimitExceeded",
        };

        foreach (var code in requiredErrorCodes)
        {
            esTexts.ShouldContainKey(code);
            esTexts[code].ShouldNotBeNullOrWhiteSpace();
            enTexts.ShouldContainKey(code);
            enTexts[code].ShouldNotBeNullOrWhiteSpace();
        }

        // Placeholder parity ({0}, {1}, ...) across ALL shared keys in es.json and en.json
        var placeholderRegex = new Regex(@"\{\d+\}", RegexOptions.Compiled);
        var sharedKeys = esTexts.Keys.Intersect(enTexts.Keys, StringComparer.Ordinal);
        foreach (var key in sharedKeys)
        {
            var esPlaceholders = placeholderRegex.Matches(esTexts[key]).Select(m => m.Value).OrderBy(x => x).ToList();
            var enPlaceholders = placeholderRegex.Matches(enTexts[key]).Select(m => m.Value).OrderBy(x => x).ToList();
            esPlaceholders.ShouldBe(enPlaceholders, $"Placeholder mismatch between es.json and en.json for key '{key}'.");
        }
    }

    private static Dictionary<string, string> LoadLocalizationTexts(string fileName)
    {
        var assembly = typeof(SmartPantryDomainSharedModule).Assembly;
        var resourceSuffix = $".Localization.SmartPantry.{fileName}";
        var resourceName = assembly
            .GetManifestResourceNames()
            .Single(name => name.EndsWith(resourceSuffix, StringComparison.Ordinal));

        using Stream stream = assembly.GetManifestResourceStream(resourceName)!;
        using var document = JsonDocument.Parse(stream);
        var textsProperty = document.RootElement
            .EnumerateObject()
            .Single(prop => string.Equals(prop.Name, "texts", StringComparison.OrdinalIgnoreCase));

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in textsProperty.Value.EnumerateObject())
        {
            result.Add(entry.Name, entry.Value.GetString() ?? string.Empty);
        }

        return result;
    }
}
