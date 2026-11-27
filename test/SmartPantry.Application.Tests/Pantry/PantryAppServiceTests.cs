using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Shouldly;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Modularity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Validation;
using Xunit;

namespace SmartPantry.Pantry;

public abstract class PantryAppServiceTests<TStartupModule> : SmartPantryApplicationTestBase<TStartupModule>
    where TStartupModule : IAbpModule
{
    private readonly IPantryAppService _pantryAppService;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<PantryItemWarning, Guid> _warningRepository;
    private readonly PantryExpirationManager _expirationManager;
    private readonly ICurrentPrincipalAccessor _currentPrincipalAccessor;

    protected PantryAppServiceTests()
    {
        _pantryAppService = GetRequiredService<IPantryAppService>();
        _productRepository = GetRequiredService<IRepository<Product, Guid>>();
        _pantryItemRepository = GetRequiredService<IRepository<PantryItem, Guid>>();
        _warningRepository = GetRequiredService<IRepository<PantryItemWarning, Guid>>();
        _expirationManager = GetRequiredService<PantryExpirationManager>();
        _currentPrincipalAccessor = GetRequiredService<ICurrentPrincipalAccessor>();
    }

    private async Task<Product> GetOrCreateSampleProductAsync()
    {
        var product = await WithUnitOfWorkAsync(async () => await _productRepository.FirstOrDefaultAsync());
        if (product == null)
        {
            product = await WithUnitOfWorkAsync(async () => await _productRepository.InsertAsync(new Product(
                Guid.NewGuid(),
                "7790000000001",
                "Producto Test",
                ItemCategory.Other,
                brand: "Marca Test"
            ), autoSave: true));
        }
        return product;
    }

    private IDisposable ChangeCurrentUser(Guid userId, string userName = "other_user")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(AbpClaimTypes.UserId, userId.ToString()),
            new Claim(AbpClaimTypes.UserName, userName),
            new Claim(AbpClaimTypes.Email, $"{userName}@test.com")
        });

        return _currentPrincipalAccessor.Change(new ClaimsPrincipal(identity));
    }

    [Fact]
    public async Task Should_Create_And_Get_Pantry_Item()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var expiration = DateTime.Today.AddDays(15);

        var input = new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 2.5m,
            Unit = "kg",
            ExpirationDate = expiration
        };

        // Act - Crear ítem en despensa
        var createdDto = await _pantryAppService.CreateAsync(input);

        // Assert creación
        createdDto.ShouldNotBeNull();
        createdDto.Id.ShouldNotBe(Guid.Empty);
        createdDto.ProductId.ShouldBe(product.Id);
        createdDto.ProductName.ShouldBe(product.Name);
        createdDto.Quantity.ShouldBe(2.5m);
        createdDto.Unit.ShouldBe("kg");
        createdDto.ExpirationDate.ShouldBe(expiration.Date);
        createdDto.State.ShouldBe(PantryItemState.Active);

        // Act - Recuperar por ID
        var retrievedDto = await _pantryAppService.GetAsync(createdDto.Id);

        // Assert recuperación
        retrievedDto.ShouldNotBeNull();
        retrievedDto.Id.ShouldBe(createdDto.Id);
        retrievedDto.ProductName.ShouldBe(product.Name);
        retrievedDto.Quantity.ShouldBe(2.5m);
        retrievedDto.Unit.ShouldBe("kg");
        retrievedDto.ExpirationDate.ShouldBe(expiration.Date);
        retrievedDto.State.ShouldBe(PantryItemState.Active);
    }

    [Fact]
    public async Task Should_Get_Only_Current_User_Items_In_GetList()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();

        // 1. Usuario A crea un ítem
        var itemA = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "unidad"
        });

        var userBId = Guid.NewGuid();

        // 2. Cambiar a Usuario B y crear otro ítem
        using (ChangeCurrentUser(userBId, "user_b"))
        {
            var itemB = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 3m,
                Unit = "litros"
            });

            // Act - Listado para Usuario B
            var listUserB = await _pantryAppService.GetListAsync(new PagedAndSortedResultRequestDto
            {
                MaxResultCount = 50,
                SkipCount = 0
            });

            // Assert - Usuario B solo ve su propio ítem
            listUserB.Items.ShouldContain(x => x.Id == itemB.Id);
            listUserB.Items.ShouldNotContain(x => x.Id == itemA.Id);
        }

        // 3. Volver a Usuario A y verificar que no ve el ítem de B
        var listUserA = await _pantryAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            MaxResultCount = 50,
            SkipCount = 0
        });

        listUserA.Items.ShouldContain(x => x.Id == itemA.Id);
        listUserA.Items.ShouldNotContain(x => x.Id != itemA.Id && x.UserId == userBId);
    }

    [Fact]
    public async Task Should_Update_Pantry_Item()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "paquete",
            ExpirationDate = DateTime.Today.AddDays(5)
        });

        var newExpiration = DateTime.Today.AddDays(20);
        var updateInput = new UpdatePantryItemDto
        {
            Quantity = 4.5m,
            Unit = "kg",
            ExpirationDate = newExpiration
        };

        // Act
        var updated = await _pantryAppService.UpdateAsync(created.Id, updateInput);

        // Assert
        updated.ShouldNotBeNull();
        updated.Id.ShouldBe(created.Id);
        updated.Quantity.ShouldBe(4.5m);
        updated.Unit.ShouldBe("kg");
        updated.ExpirationDate.ShouldBe(newExpiration.Date);

        // Verificación en BD
        var inDb = await _pantryAppService.GetAsync(created.Id);
        inDb.Quantity.ShouldBe(4.5m);
        inDb.Unit.ShouldBe("kg");
        inDb.ExpirationDate.ShouldBe(newExpiration.Date);
    }

    [Fact]
    public async Task Should_Consume_Pantry_Item_Without_Deleting()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 2m,
            Unit = "botellas"
        });

        // Act - Marcar como consumido
        var consumed = await _pantryAppService.ConsumeAsync(created.Id);

        // Assert - Estado cambiado a Consumed
        consumed.ShouldNotBeNull();
        consumed.State.ShouldBe(PantryItemState.Consumed);

        // Assert - Regla de Negocio 6: El ítem NO se elimina de la base de datos
        var entityInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(created.Id));
        entityInDb.ShouldNotBeNull();
        entityInDb.State.ShouldBe(PantryItemState.Consumed);
    }

    [Fact]
    public async Task Should_Delete_Owned_Pantry_Item()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "lata"
        });

        // Act - Eliminar ítem
        await _pantryAppService.DeleteAsync(created.Id);

        // Assert - El ítem ya no existe en el repositorio
        var entityInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(created.Id));
        entityInDb.ShouldBeNull();

        // Assert - Intentar GetAsync arroja EntityNotFoundException
        await Should.ThrowAsync<EntityNotFoundException>(async () =>
        {
            await _pantryAppService.GetAsync(created.Id);
        });
    }

    [Fact]
    public async Task Should_Not_Allow_Negative_Quantity()
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var invalidInput = new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = -5m,
            Unit = "kg"
        };

        // Act & Assert - Rechazo por validación con AbpValidationException
        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.CreateAsync(invalidInput);
        });
    }

    [Fact]
    public async Task Should_Deny_Access_To_Other_User_Item()
    {
        // Arrange - Usuario A crea un ítem
        var product = await GetOrCreateSampleProductAsync();
        var itemA = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 2m,
            Unit = "unidades"
        });

        var userBId = Guid.NewGuid();

        // Act & Assert - Usuario B intenta acceder/modificar/consumir/eliminar el ítem de Usuario A
        using (ChangeCurrentUser(userBId, "user_b"))
        {
            // 1. GetAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.GetAsync(itemA.Id);
            });

            // 2. UpdateAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.UpdateAsync(itemA.Id, new UpdatePantryItemDto
                {
                    Quantity = 10m
                });
            });

            // 3. ConsumeAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.ConsumeAsync(itemA.Id);
            });

            // 4. DeleteAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.DeleteAsync(itemA.Id);
            });
        }
    }

    [Fact]
    public async Task Should_Persist_And_Update_PrivateNotes_And_Reject_Too_Long()
    {
        var product = await GetOrCreateSampleProductAsync();

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "caja",
            PrivateNotes = "  Guardar en heladera  "
        });

        created.PrivateNotes.ShouldBe("Guardar en heladera");

        var updated = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            Quantity = 1m,
            Unit = "caja",
            PrivateNotes = "Abierto el lunes"
        });

        updated.PrivateNotes.ShouldBe("Abierto el lunes");

        var cleared = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            Quantity = 1m,
            Unit = "caja",
            PrivateNotes = "   "
        });

        cleared.PrivateNotes.ShouldBeNull();

        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                PrivateNotes = new string('a', PantryConsts.MaxPrivateNotesLength + 1)
            });
        });
    }

    [Fact]
    public async Task Should_Sync_Expiration_Warnings_On_Create_Update_Consume_And_Project_In_GetList()
    {
        var product = await WithUnitOfWorkAsync(async () => await _productRepository.InsertAsync(
            new Product(
                Guid.NewGuid(),
                $"779{Random.Shared.Next(10000000, 99999999)}",
                "Leche Sync Test",
                ItemCategory.Dairy),
            autoSave: true));

        var today = _expirationManager.GetArgentinaLocalDate();

        // 1. Create expiring soon -> immediate warning + IsExpiringSoon = true
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "L",
            ExpirationDate = today.AddDays(1),
            PrivateNotes = "Revisar mañana"
        });

        created.IsExpired.ShouldBeFalse();
        created.IsExpiringSoon.ShouldBeTrue();
        created.ActiveWarnings.Count.ShouldBe(1);
        created.ActiveWarnings[0].WarningType.ShouldBe(PantryWarningConsts.ExpirationWarningType);
        created.ActiveWarnings[0].Message.ShouldContain("Próximo a vencer el");

        // 2. GetList projects PrivateNotes, IsExpiringSoon, ActiveWarnings
        var list = await _pantryAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            MaxResultCount = 50,
            Sorting = "ExpirationDate asc"
        });
        var listed = list.Items.Single(x => x.Id == created.Id);
        listed.PrivateNotes.ShouldBe("Revisar mañana");
        listed.IsExpiringSoon.ShouldBeTrue();
        listed.ActiveWarnings.Count.ShouldBe(1);

        // 3. Update to expired -> warning updated immediately
        var updatedExpired = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            Quantity = 1m,
            Unit = "L",
            ExpirationDate = today.AddDays(-1),
            PrivateNotes = "Vencido"
        });

        updatedExpired.IsExpired.ShouldBeTrue();
        updatedExpired.IsExpiringSoon.ShouldBeFalse();
        updatedExpired.ActiveWarnings.Count.ShouldBe(1);
        updatedExpired.ActiveWarnings[0].Message.ShouldContain("Vencido el");

        // 4. Consume -> warning deactivated immediately
        var consumed = await _pantryAppService.ConsumeAsync(created.Id);
        consumed.State.ShouldBe(PantryItemState.Consumed);
        consumed.IsExpired.ShouldBeFalse();
        consumed.IsExpiringSoon.ShouldBeFalse();
        consumed.ActiveWarnings.ShouldBeEmpty();

        var warningInDb = await WithUnitOfWorkAsync(async () =>
            await _warningRepository.FindAsync(w =>
                w.PantryItemId == created.Id &&
                w.WarningType == PantryWarningConsts.ExpirationWarningType));
        warningInDb.ShouldNotBeNull();
        warningInDb.IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Should_Block_Update_When_Item_Is_Not_Active()
    {
        var product = await GetOrCreateSampleProductAsync();
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m
        });

        await _pantryAppService.ConsumeAsync(created.Id);

        var ex = await Should.ThrowAsync<BusinessException>(async () =>
        {
            await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
            {
                Quantity = 2m
            });
        });

        ex.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemNotActive);
    }

    [Theory]
    [InlineData("ProductName asc")]
    [InlineData("CreationTime; DROP TABLE AppPantryItems")]
    [InlineData("ExpirationDate invalid")]
    [InlineData("CreationTime asc, ")]
    public async Task Should_Reject_Invalid_Sorting_With_ValidationException(string invalidSorting)
    {
        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.GetListAsync(new PagedAndSortedResultRequestDto
            {
                Sorting = invalidSorting
            });
        });
    }

    [Theory]
    [InlineData("CreationTime desc")]
    [InlineData("expirationdate ASC")]
    [InlineData("Quantity")]
    [InlineData("State asc, LastModificationTime desc")]
    public async Task Should_Allow_Whitelisted_Sorting(string validSorting)
    {
        var result = await _pantryAppService.GetListAsync(new PagedAndSortedResultRequestDto
        {
            Sorting = validSorting
        });

        result.ShouldNotBeNull();
    }

    [Fact]
    public void Should_Validate_Dtos_Gracefully_Without_Localizer_Service()
    {
        var createDto = new CreatePantryItemDto
        {
            ProductId = Guid.Empty,
            ExpirationDate = new DateTime(1800, 1, 1)
        };
        var createResults = createDto.Validate(new ValidationContext(createDto)).ToList();
        createResults.Count.ShouldBe(2);
        createResults.All(r => !string.IsNullOrWhiteSpace(r.ErrorMessage)).ShouldBeTrue();

        var updateDto = new UpdatePantryItemDto
        {
            ExpirationDate = new DateTime(2200, 1, 1)
        };
        var updateResults = updateDto.Validate(new ValidationContext(updateDto)).ToList();
        updateResults.Count.ShouldBe(1);
        updateResults[0].ErrorMessage.ShouldNotBeNullOrWhiteSpace();

        var productDto = new SaveExternalProductDto
        {
            Barcode = "7791234567890",
            Name = "Test",
            Category = ItemCategory.Other,
            ImageUrl = "ftp://invalid.example.com/img.png"
        };
        var productResults = productDto.Validate(new ValidationContext(productDto)).ToList();
        productResults.Count.ShouldBe(1);
        productResults[0].ErrorMessage.ShouldNotBeNullOrWhiteSpace();
    }
}
