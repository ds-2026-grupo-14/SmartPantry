using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Localization;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using SmartPantry.Localization;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp.Application.Dtos;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Threading;
using Volo.Abp.Users;
using Xunit;

namespace SmartPantry.ExternalProductCatalog;

public class ExternalProductCatalogAppServiceTests
{
    private readonly Guid _currentUserId = Guid.NewGuid();
    private readonly IExternalProductCatalogAppService _appService;
    private readonly IExternalProductCatalogClient _mockExternalClient;
    private readonly IRepository<Product, Guid> _mockProductRepository;
    private readonly IRepository<UserDietaryPreference, Guid> _mockPreferenceRepository;
    private readonly ICancellationTokenProvider _mockCancellationTokenProvider;
    private readonly List<Product> _seededProducts = [];
    private UserDietaryPreference? _currentUserPreference;

    public ExternalProductCatalogAppServiceTests()
    {
        _mockExternalClient = Substitute.For<IExternalProductCatalogClient>();
        _mockProductRepository = Substitute.For<IRepository<Product, Guid>>();
        _mockPreferenceRepository = Substitute.For<IRepository<UserDietaryPreference, Guid>>();
        _mockCancellationTokenProvider = Substitute.For<ICancellationTokenProvider>();
        _mockCancellationTokenProvider.Token.Returns(CancellationToken.None);

        _mockProductRepository
            .GetListAsync(
                Arg.Any<Expression<Func<Product, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo => _seededProducts
                .Where(callInfo.ArgAt<Expression<Func<Product, bool>>>(0).Compile())
                .ToList());

        _mockPreferenceRepository
            .FindAsync(
                Arg.Any<Expression<Func<UserDietaryPreference, bool>>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                if (_currentUserPreference is null)
                {
                    return null;
                }

                var predicate = callInfo.ArgAt<Expression<Func<UserDietaryPreference, bool>>>(0).Compile();
                return predicate(_currentUserPreference) ? _currentUserPreference : null;
            });

        var warningRepository = Substitute.For<IRepository<PantryItemWarning, Guid>>();
        var dietaryWarningManager = new DietaryWarningManager(warningRepository);

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.Id.Returns(_currentUserId);

        var localizer = Substitute.For<IStringLocalizer>();
        localizer[Arg.Any<string>()].Returns(ci => new LocalizedString(ci.Arg<string>(), ci.Arg<string>()));
        localizer[Arg.Any<string>(), Arg.Any<object[]>()].Returns(ci =>
        {
            var key = ci.ArgAt<string>(0);
            var args = ci.ArgAt<object[]>(1);
            return new LocalizedString(key, $"{key}:{string.Join(",", args)}");
        });

        var localizerFactory = Substitute.For<IStringLocalizerFactory>();
        localizerFactory.Create(typeof(SmartPantryResource)).Returns(localizer);

        var lazyServiceProvider = Substitute.For<IAbpLazyServiceProvider>();
        lazyServiceProvider.LazyGetRequiredService<ICurrentUser>().Returns(currentUser);
        lazyServiceProvider.LazyGetRequiredService<IStringLocalizerFactory>().Returns(localizerFactory);

        var appService = new ExternalProductCatalogAppService(
            _mockExternalClient,
            _mockProductRepository,
            _mockPreferenceRepository,
            dietaryWarningManager,
            _mockCancellationTokenProvider)
        {
            LazyServiceProvider = lazyServiceProvider
        };

        _appService = appService;
    }

    [Fact]
    public async Task Should_Return_Found_When_Product_Exists()
    {
        // Arrange
        var barcode = "123456789012";
        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Returns(new ExternalProductDto { Barcode = barcode });
        var input = new GetExternalProductByBarcodeDto { Barcode = barcode };

        // Act
        var result = await _appService.GetByBarcodeAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        result.Product.Barcode.ShouldBe(barcode);
    }

    [Fact]
    public async Task Should_Return_Found_With_Missing_Fields_When_Product_Has_Partial_Data()
    {
        // Arrange
        var barcode = "123456789012";
        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Returns(new ExternalProductDto
            {
                Barcode = barcode,
                Name = "Agua Mineral",
                Brand = null,
                Ingredients = null
            });
        var input = new GetExternalProductByBarcodeDto { Barcode = barcode };

        // Act
        var result = await _appService.GetByBarcodeAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        result.Product.Barcode.ShouldBe(barcode);
        result.Product.Name.ShouldBe("Agua Mineral");
        result.Product.Brand.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Return_NotFound_When_Product_Does_Not_Exist()
    {
        // Arrange
        var barcode = "123456789012";
        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Returns((ExternalProductDto?)null);
        var input = new GetExternalProductByBarcodeDto { Barcode = barcode };

        // Act
        var result = await _appService.GetByBarcodeAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.NotFound);
        result.Product.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Return_RateLimitExceeded_When_Client_Throws_Exception()
    {
        // Arrange
        var barcode = "123456789012";
        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Throws(new RateLimitExceededException());
        var input = new GetExternalProductByBarcodeDto { Barcode = barcode };

        // Act
        var result = await _appService.GetByBarcodeAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.RateLimitExceeded);
        result.Product.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Return_ServiceUnavailable_When_Client_Throws_Exception()
    {
        // Arrange
        var barcode = "123456789012";
        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Throws(new ServiceUnavailableException());
        var input = new GetExternalProductByBarcodeDto { Barcode = barcode };

        // Act
        var result = await _appService.GetByBarcodeAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.ServiceUnavailable);
        result.Product.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Resolve_InternalProductId_And_Set_NotConfigured_DietaryEvaluation_On_GetByBarcodeAsync_When_Saved()
    {
        // Arrange
        const string barcode = "7790895000997";
        var savedProduct = new Product(
            Guid.NewGuid(),
            barcode,
            "Chocolate Cookies",
            ItemCategory.Snacks);
        _seededProducts.Add(savedProduct);

        _mockExternalClient
            .GetByBarcodeAsync(barcode, Arg.Any<CancellationToken>())
            .Returns(new ExternalProductDto
            {
                Barcode = barcode,
                Name = "Chocolate Cookies"
            });

        // Act
        var result = await _appService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto { Barcode = barcode });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        result.Product.InternalProductId.ShouldBe(savedProduct.Id);
        result.Product.DietaryEvaluation.ShouldNotBeNull();
        result.Product.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
        result.Product.DietaryEvaluation.MatchedTerms.ShouldBeEmpty();
    }

    [Fact]
    public async Task Should_Return_Null_InternalProductId_And_Set_NotConfigured_DietaryEvaluation_On_GetByBarcodeAsync_When_Unsaved()
    {
        // Arrange
        _seededProducts.Add(new Product(
            Guid.NewGuid(),
            "7790000000001",
            "Other Product",
            ItemCategory.Other));

        const string unsavedBarcode = "7790895000998";
        _mockExternalClient
            .GetByBarcodeAsync(unsavedBarcode, Arg.Any<CancellationToken>())
            .Returns(new ExternalProductDto
            {
                Barcode = unsavedBarcode,
                Name = "Unsaved Soda"
            });

        // Act
        var result = await _appService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto { Barcode = unsavedBarcode });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Product.ShouldNotBeNull();
        result.Product.InternalProductId.ShouldBeNull();
        result.Product.DietaryEvaluation.ShouldNotBeNull();
        result.Product.DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
        result.Product.DietaryEvaluation.MatchedTerms.ShouldBeEmpty();
    }

    [Fact]
    public async Task Should_Return_Paginated_Results_With_Resolved_InternalProductIds_On_SearchAsync()
    {
        // Arrange
        const string savedBarcode = "7791337601015";
        const string unsavedBarcode = "7790895000997";

        var savedProduct = new Product(
            Guid.NewGuid(),
            savedBarcode,
            "Natural Yogurt",
            ItemCategory.Dairy);
        _seededProducts.Add(savedProduct);
        _seededProducts.Add(new Product(
            Guid.NewGuid(),
            "7799999999999",
            "Unrelated Product",
            ItemCategory.Other));

        var externalItems = new List<ExternalProductDto>
        {
            new() { Barcode = savedBarcode, Name = "Natural Yogurt" },
            new() { Barcode = unsavedBarcode, Name = "Chocolate Cookies" }
        };

        _mockExternalClient
            .SearchByTextAsync("yogurt", 10, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResultDto<ExternalProductDto>(28, externalItems));

        var input = new SearchExternalProductsDto
        {
            Query = "  yogurt  ",
            SkipCount = 10,
            MaxResultCount = 20
        };

        // Act
        var result = await _appService.SearchAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Results.ShouldNotBeNull();
        result.Results.TotalCount.ShouldBe(28);
        result.Results.Items.Count.ShouldBe(2);

        result.Results.Items[0].Barcode.ShouldBe(savedBarcode);
        result.Results.Items[0].InternalProductId.ShouldBe(savedProduct.Id);
        result.Results.Items[0].DietaryEvaluation.ShouldNotBeNull();
        result.Results.Items[0].DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
        result.Results.Items[0].DietaryEvaluation.MatchedTerms.ShouldBeEmpty();

        result.Results.Items[1].Barcode.ShouldBe(unsavedBarcode);
        result.Results.Items[1].InternalProductId.ShouldBeNull();
        result.Results.Items[1].DietaryEvaluation.ShouldNotBeNull();
        result.Results.Items[1].DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.NotConfigured);
        result.Results.Items[1].DietaryEvaluation.MatchedTerms.ShouldBeEmpty();

        await _mockExternalClient.Received(1).SearchByTextAsync("yogurt", 10, 20, Arg.Any<CancellationToken>());
        await _mockProductRepository.Received(1).GetListAsync(
            Arg.Any<Expression<Func<Product, bool>>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_Return_Empty_Results_Without_Querying_Product_Repository_On_SearchAsync()
    {
        // Arrange
        _mockExternalClient
            .SearchByTextAsync("nonexistent", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount, Arg.Any<CancellationToken>())
            .Returns(new PagedResultDto<ExternalProductDto>(0, []));

        var input = new SearchExternalProductsDto
        {
            Query = "nonexistent",
            SkipCount = 0,
            MaxResultCount = ExternalCatalogConsts.DefaultSearchMaxResultCount
        };

        // Act
        var result = await _appService.SearchAsync(input);

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Results.ShouldNotBeNull();
        result.Results.TotalCount.ShouldBe(0);
        result.Results.Items.ShouldBeEmpty();

        await _mockProductRepository.DidNotReceive().GetListAsync(
            Arg.Any<Expression<Func<Product, bool>>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_Return_RateLimitExceeded_With_Empty_Results_On_SearchAsync()
    {
        // Arrange
        _mockExternalClient
            .SearchByTextAsync("yogurt", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount, Arg.Any<CancellationToken>())
            .Throws(new RateLimitExceededException());

        // Act
        var result = await _appService.SearchAsync(new SearchExternalProductsDto { Query = "yogurt" });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.RateLimitExceeded);
        result.Results.ShouldNotBeNull();
        result.Results.TotalCount.ShouldBe(0);
        result.Results.Items.ShouldBeEmpty();

        await _mockProductRepository.DidNotReceive().GetListAsync(
            Arg.Any<Expression<Func<Product, bool>>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_Return_ServiceUnavailable_With_Empty_Results_On_SearchAsync()
    {
        // Arrange
        _mockExternalClient
            .SearchByTextAsync("yogurt", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount, Arg.Any<CancellationToken>())
            .Throws(new ServiceUnavailableException());

        // Act
        var result = await _appService.SearchAsync(new SearchExternalProductsDto { Query = "yogurt" });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.ServiceUnavailable);
        result.Results.ShouldNotBeNull();
        result.Results.TotalCount.ShouldBe(0);
        result.Results.Items.ShouldBeEmpty();

        await _mockProductRepository.DidNotReceive().GetListAsync(
            Arg.Any<Expression<Func<Product, bool>>>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_Propagate_CancellationToken_From_Provider_On_GetByBarcodeAsync_And_SearchAsync()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        _mockCancellationTokenProvider.Token.Returns(token);

        _mockExternalClient
            .GetByBarcodeAsync("123456", token)
            .Returns(new ExternalProductDto { Barcode = "123456" });
        _mockExternalClient
            .SearchByTextAsync("milk", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount, token)
            .Returns(new PagedResultDto<ExternalProductDto>(1, [new ExternalProductDto { Barcode = "123456" }]));

        // Act
        await _appService.GetByBarcodeAsync(new GetExternalProductByBarcodeDto { Barcode = "123456" });
        await _appService.SearchAsync(new SearchExternalProductsDto { Query = "milk" });

        // Assert
        await _mockExternalClient.Received(1).GetByBarcodeAsync("123456", token);
        await _mockExternalClient.Received(1).SearchByTextAsync(
            "milk",
            0,
            ExternalCatalogConsts.DefaultSearchMaxResultCount,
            token);
        await _mockProductRepository.Received(2).GetListAsync(
            Arg.Any<Expression<Func<Product, bool>>>(),
            Arg.Any<bool>(),
            token);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("123456")]
    [InlineData("7790895000997")]
    [InlineData("  7790895000997  ")]
    [InlineData("12345678901234567890123456789012")]
    public void Should_Accept_Valid_Numeric_Barcodes_Between_1_And_32_Digits(string barcode)
    {
        // Arrange
        var dto = new GetExternalProductByBarcodeDto { Barcode = barcode };
        var validationResults = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(dto, new ValidationContext(dto), validationResults, validateAllProperties: true);

        // Assert
        isValid.ShouldBeTrue();
        validationResults.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345abc")]
    [InlineData("123-456")]
    [InlineData("123456789012345678901234567890123")]
    public void Should_Reject_Invalid_Barcodes_On_GetExternalProductByBarcodeDto(string barcode)
    {
        // Arrange
        var dto = new GetExternalProductByBarcodeDto { Barcode = barcode };
        var validationResults = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(dto, new ValidationContext(dto), validationResults, validateAllProperties: true);

        // Assert
        isValid.ShouldBeFalse();
        validationResults.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Should_Delegate_Dietary_Evaluation_To_DietaryWarningManager_When_Preferences_Are_Configured()
    {
        // Arrange
        _currentUserPreference = new UserDietaryPreference(
            Guid.NewGuid(),
            _currentUserId,
            ["leche", "mani"],
            showAlertsOnScreen: true);

        var items = new List<ExternalProductDto>
        {
            new()
            {
                Barcode = "3017620422003",
                Name = "Crema de avellanas",
                Ingredients = "Azúcar, aceite de palma, avellanas, leche descremada en polvo",
                Allergens = "en:milk, en:nuts"
            },
            new()
            {
                Barcode = "7790000000002",
                Name = "Producto sin datos",
                Ingredients = null,
                Allergens = null
            },
            new()
            {
                Barcode = "7790000000003",
                Name = "Agua mineral",
                Ingredients = "Agua mineral natural",
                Allergens = "Ninguno"
            }
        };

        _mockExternalClient
            .SearchByTextAsync("crema", 0, ExternalCatalogConsts.DefaultSearchMaxResultCount, Arg.Any<CancellationToken>())
            .Returns(new PagedResultDto<ExternalProductDto>(3, items));

        // Act
        var result = await _appService.SearchAsync(new SearchExternalProductsDto { Query = "crema" });

        // Assert
        result.Status.ShouldBe(ExternalProductQueryStatus.Found);
        result.Results.Items[0].DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Warning);
        result.Results.Items[0].DietaryEvaluation.MatchedTerms.ShouldContain("leche");
        result.Results.Items[0].DietaryEvaluation.InformationalMessage.ShouldNotBeNullOrWhiteSpace();

        result.Results.Items[1].DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Unverifiable);
        result.Results.Items[1].DietaryEvaluation.MatchedTerms.ShouldBeEmpty();
        result.Results.Items[1].DietaryEvaluation.InformationalMessage.ShouldNotBeNullOrWhiteSpace();

        result.Results.Items[2].DietaryEvaluation.VerificationStatus.ShouldBe(DietaryVerificationStatus.Compatible);
        result.Results.Items[2].DietaryEvaluation.MatchedTerms.ShouldBeEmpty();
        result.Results.Items[2].DietaryEvaluation.InformationalMessage.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Should_Return_Localized_Validation_Message_On_SearchExternalProductsDto()
    {
        // Arrange
        var localizer = Substitute.For<IStringLocalizer<SmartPantryResource>>();
        localizer["Catalog:Validation:QueryMinLength"]
            .Returns(new LocalizedString("Catalog:Validation:QueryMinLength", "Ingrese al menos 2 caracteres para buscar."));

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(IStringLocalizer<SmartPantryResource>)).Returns(localizer);

        var dto = new SearchExternalProductsDto { Query = " a " };
        var results = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(dto, new ValidationContext(dto, serviceProvider, null), results, validateAllProperties: true);

        // Assert
        isValid.ShouldBeFalse();
        results.ShouldContain(r => r.ErrorMessage == "Ingrese al menos 2 caracteres para buscar.");
    }
}

