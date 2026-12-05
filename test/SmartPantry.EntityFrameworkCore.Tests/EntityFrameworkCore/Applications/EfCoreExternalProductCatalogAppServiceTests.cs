using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Validation;
using Xunit;

namespace SmartPantry.EntityFrameworkCore.Applications;

[Collection(SmartPantryTestConsts.CollectionDefinitionName)]
public class EfCoreExternalProductCatalogAppServiceTests : SmartPantryEntityFrameworkCoreTestBase
{
    private readonly IExternalProductCatalogClient _externalClient;
    private readonly IExternalProductCatalogAppService _catalogAppService;
    private readonly IProductAppService _productAppService;
    private readonly IDietaryPreferenceAppService _dietaryPreferenceAppService;

    public EfCoreExternalProductCatalogAppServiceTests()
    {
        _externalClient = GetRequiredService<IExternalProductCatalogClient>();
        _catalogAppService = GetRequiredService<IExternalProductCatalogAppService>();
        _productAppService = GetRequiredService<IProductAppService>();
        _dietaryPreferenceAppService = GetRequiredService<IDietaryPreferenceAppService>();
    }

    protected override void AfterAddApplication(IServiceCollection services)
    {
        base.AfterAddApplication(services);
        services.AddSingleton(Substitute.For<IExternalProductCatalogClient>());
    }

    [Fact]
    public async Task Should_Batch_Enrich_InternalProductIds_From_Sqlite_On_SearchAsync()
    {
        // Arrange
        const string savedBarcode = "7791337601015";
        const string unsavedBarcode = "7790895000997";

        var savedProduct = await _productAppService.SaveFromExternalAsync(new SaveExternalProductDto
        {
            Barcode = savedBarcode,
            Name = "Natural Yogurt",
            Category = ItemCategory.Dairy,
            Brand = "Test Dairy"
        });

        _externalClient
            .SearchByTextAsync("yogurt", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount)
            .Returns(new PagedResultDto<ExternalProductDto>(
                2,
                [
                    new ExternalProductDto { Barcode = savedBarcode, Name = "Natural Yogurt" },
                    new ExternalProductDto { Barcode = unsavedBarcode, Name = "Chocolate Cookies" }
                ]));

        // Act
        var result = await _catalogAppService.SearchAsync(new SearchExternalProductsDto
        {
            Query = "yogurt",
            SkipCount = 0,
            MaxResultCount = ExternalCatalogConsts.DefaultSearchMaxResultCount
        });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Results.ShouldNotBeNull();
        result.Results.TotalCount.ShouldBe(2);
        result.Results.Items.Count.ShouldBe(2);

        var savedItem = result.Results.Items.Single(x => x.Barcode == savedBarcode);
        savedItem.InternalProductId.ShouldBe(savedProduct.Id);
        savedItem.DietaryEvaluation.ShouldNotBeNull();
        savedItem.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);

        var unsavedItem = result.Results.Items.Single(x => x.Barcode == unsavedBarcode);
        unsavedItem.InternalProductId.ShouldBeNull();
        unsavedItem.DietaryEvaluation.ShouldNotBeNull();
        unsavedItem.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
    }

    [Fact]
    public async Task Should_Resolve_InternalProductId_From_Sqlite_On_GetByBarcodeAsync()
    {
        // Arrange
        const string savedBarcode = "7790895000997";

        var savedProduct = await _productAppService.SaveFromExternalAsync(new SaveExternalProductDto
        {
            Barcode = savedBarcode,
            Name = "Chocolate Cookies",
            Category = ItemCategory.Snacks,
            Brand = "Bagley"
        });

        _externalClient
            .GetByBarcodeAsync(savedBarcode)
            .Returns(new ExternalProductDto
            {
                Barcode = savedBarcode,
                Name = "Chocolate Cookies"
            });

        // Act
        var result = await _catalogAppService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto
        {
            Barcode = savedBarcode
        });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        result.Product.Barcode.ShouldBe(savedBarcode);
        result.Product.InternalProductId.ShouldBe(savedProduct.Id);
        result.Product.DietaryEvaluation.ShouldNotBeNull();
        result.Product.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
    }

    public static TheoryData<string, int, int> InvalidSearchInputs() => new()
    {
        { string.Empty, 0, ExternalCatalogConsts.DefaultSearchMaxResultCount },
        { new string('a', ExternalCatalogConsts.MinSearchQueryLength - 1), 0, ExternalCatalogConsts.DefaultSearchMaxResultCount },
        { $" {new string('a', ExternalCatalogConsts.MinSearchQueryLength - 1)} ", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount },
        { new string('a', ExternalCatalogConsts.MaxSearchQueryLength + 1), 0, ExternalCatalogConsts.DefaultSearchMaxResultCount },
        { "yogurt", -1, ExternalCatalogConsts.DefaultSearchMaxResultCount },
        { "yogurt", 0, ExternalCatalogConsts.MinSearchMaxResultCount - 1 },
        { "yogurt", 0, ExternalCatalogConsts.MaxSearchMaxResultCount + 1 }
    };

    [Theory]
    [MemberData(nameof(InvalidSearchInputs))]
    public async Task Should_Reject_Invalid_SearchExternalProductsDto_Through_Abp_Validation(
        string query,
        int skipCount,
        int maxResultCount)
    {
        // Arrange
        var input = new SearchExternalProductsDto
        {
            Query = query,
            SkipCount = skipCount,
            MaxResultCount = maxResultCount
        };

        // Act & Assert
        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _catalogAppService.SearchAsync(input);
        });

        await _externalClient.DidNotReceive().SearchByTextAsync(
            Arg.Any<string>(),
            Arg.Any<int>(),
            Arg.Any<int>());
    }

    [Fact]
    public async Task Should_Evaluate_User_Dietary_Preferences_From_Sqlite_On_GetByBarcodeAsync_And_SearchAsync()
    {
        // Arrange
        var userRepository = GetRequiredService<IRepository<IdentityUser, Guid>>();
        var currentPrincipalAccessor = GetRequiredService<ICurrentPrincipalAccessor>();
        var user = await WithUnitOfWorkAsync(async () =>
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var userName = $"catalog_diet_{suffix}";
            return await userRepository.InsertAsync(
                new IdentityUser(Guid.NewGuid(), userName, $"{userName}@test.local"),
                autoSave: true);
        });

        var identity = new ClaimsIdentity(
        [
            new Claim(AbpClaimTypes.UserId, user.Id.ToString()),
            new Claim(AbpClaimTypes.UserName, user.UserName),
            new Claim(AbpClaimTypes.Email, user.Email)
        ]);

        using var _ = currentPrincipalAccessor.Change(new ClaimsPrincipal(identity));

        await _dietaryPreferenceAppService.UpdateMyPreferencesAsync(new UpdateDietaryPreferenceDto
        {
            WatchedTerms = ["leche"],
            ShowAlertsOnScreen = true
        });

        const string warningBarcode = "3017620422003";
        const string unverifiableBarcode = "7790000000099";

        _externalClient
            .GetByBarcodeAsync(warningBarcode)
            .Returns(new ExternalProductDto
            {
                Barcode = warningBarcode,
                Name = "Nutella",
                Ingredients = "Azúcar, aceite de palma, avellanas, leche descremada en polvo",
                Allergens = "en:milk"
            });

        _externalClient
            .SearchByTextAsync("leche", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount)
            .Returns(new PagedResultDto<ExternalProductDto>(
                2,
                [
                    new ExternalProductDto
                    {
                        Barcode = warningBarcode,
                        Name = "Nutella",
                        Ingredients = "Leche en polvo",
                        Allergens = "en:milk"
                    },
                    new ExternalProductDto
                    {
                        Barcode = unverifiableBarcode,
                        Name = "Producto sin ingredientes",
                        Ingredients = null,
                        Allergens = null
                    }
                ]));

        // Act
        var barcodeResult = await _catalogAppService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto
        {
            Barcode = $"  {warningBarcode}  "
        });
        var searchResult = await _catalogAppService.SearchAsync(new SearchExternalProductsDto
        {
            Query = "leche"
        });

        // Assert
        barcodeResult.Status.ShouldBe(ExternalProductQueryStatus.Found);
        barcodeResult.Product.ShouldNotBeNull();
        barcodeResult.Product.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Warning);
        barcodeResult.Product.DietaryEvaluation.MatchedTerms.ShouldContain("leche");
        barcodeResult.Product.DietaryEvaluation.InformationalMessage.ShouldNotBeNullOrWhiteSpace();

        searchResult.Status.ShouldBe(ExternalProductQueryStatus.Found);
        var warningItem = searchResult.Results.Items.Single(x => x.Barcode == warningBarcode);
        warningItem.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Warning);
        warningItem.DietaryEvaluation.MatchedTerms.ShouldContain("leche");

        var unverifiableItem = searchResult.Results.Items.Single(x => x.Barcode == unverifiableBarcode);
        unverifiableItem.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Unverifiable);
        unverifiableItem.DietaryEvaluation.MatchedTerms.ShouldBeEmpty();
    }
}
