using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Shouldly;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Modularity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Threading;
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
    private readonly IRepository<UserDietaryPreference, Guid> _preferenceRepository;
    private readonly IRepository<IdentityUser, Guid> _identityUserRepository;
    private readonly PantryExpirationManager _expirationManager;
    private readonly ICurrentPrincipalAccessor _currentPrincipalAccessor;

    protected PantryAppServiceTests()
    {
        _pantryAppService = GetRequiredService<IPantryAppService>();
        _productRepository = GetRequiredService<IRepository<Product, Guid>>();
        _pantryItemRepository = GetRequiredService<IRepository<PantryItem, Guid>>();
        _warningRepository = GetRequiredService<IRepository<PantryItemWarning, Guid>>();
        _preferenceRepository = GetRequiredService<IRepository<UserDietaryPreference, Guid>>();
        _identityUserRepository = GetRequiredService<IRepository<IdentityUser, Guid>>();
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

    private async Task<Product> CreateProductAsync(ItemCategory category, string? name = null)
    {
        var uniqueBarcode = $"779{Guid.NewGuid():N}"[..13];
        return await WithUnitOfWorkAsync(async () => await _productRepository.InsertAsync(new Product(
            Guid.NewGuid(),
            uniqueBarcode,
            name ?? $"Producto {category}",
            category,
            brand: "Marca Test"
        ), autoSave: true));
    }

    private IDisposable ChangeCurrentUser(Guid userId, string userName = "other_user")
    {
        AsyncHelper.RunSync(async () =>
        {
            await WithUnitOfWorkAsync(async () =>
            {
                if (await _identityUserRepository.FindAsync(userId) is null)
                {
                    var uniqueName = $"{userName}_{userId:N}"[..Math.Min(32, userName.Length + 9)];
                    await _identityUserRepository.InsertAsync(
                        new IdentityUser(userId, uniqueName, $"{uniqueName}@test.com"),
                        autoSave: true);
                }
            });
        });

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
            var listUserB = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                MaxResultCount = 50,
                SkipCount = 0
            });

            // Assert - Usuario B solo ve su propio ítem
            listUserB.Items.ShouldContain(x => x.Id == itemB.Id);
            listUserB.Items.ShouldNotContain(x => x.Id == itemA.Id);
        }

        // 3. Volver a Usuario A y verificar que no ve el ítem de B
        var listUserA = await _pantryAppService.GetListAsync(new GetPantryListInput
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

        var consumedDate = new DateTime(2026, 12, 1, 14, 0, 0);

        // Act - Marcar como consumido con fecha específica
        var consumed = await _pantryAppService.ConsumeAsync(created.Id, new ConsumePantryItemDto
        {
            ConsumedDate = consumedDate
        });

        // Assert - Estado cambiado a Consumed y ConsumedDate persistida (solo fecha)
        consumed.ShouldNotBeNull();
        consumed.State.ShouldBe(PantryItemState.Consumed);
        consumed.ConsumedDate.ShouldBe(consumedDate.Date);

        var fetched = await _pantryAppService.GetAsync(created.Id);
        fetched.ConsumedDate.ShouldBe(consumedDate.Date);

        var list = await _pantryAppService.GetListAsync(new GetPantryListInput { MaxResultCount = 50 });
        list.Items.Single(x => x.Id == created.Id).ConsumedDate.ShouldBe(consumedDate.Date);

        // Assert - Regla de Negocio 6: El ítem NO se elimina de la base de datos
        var entityInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(created.Id));
        entityInDb.ShouldNotBeNull();
        entityInDb.State.ShouldBe(PantryItemState.Consumed);
        entityInDb.ConsumedDate.ShouldBe(consumedDate.Date);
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

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Should_Not_Allow_Zero_Or_Negative_Quantity(decimal invalidQuantity)
    {
        // Arrange
        var product = await GetOrCreateSampleProductAsync();
        var invalidInput = new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = invalidQuantity,
            Unit = "kg"
        };

        // Act & Assert - Rechazo en CreateAsync
        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.CreateAsync(invalidInput);
        });

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "kg"
        });

        // Act & Assert - Rechazo en UpdateAsync
        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
            {
                Quantity = invalidQuantity,
                Unit = "kg"
            });
        });
    }

    [Fact]
    public async Task Should_Fallback_To_Argentina_Today_When_ConsumedDate_Is_Omitted_And_Reject_Out_Of_Range_Year()
    {
        var product = await GetOrCreateSampleProductAsync();
        var today = _expirationManager.GetArgentinaLocalDate();

        var itemWithNullDto = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m
        });

        var consumedNullBody = await _pantryAppService.ConsumeAsync(itemWithNullDto.Id);
        consumedNullBody.State.ShouldBe(PantryItemState.Consumed);
        consumedNullBody.ConsumedDate.ShouldBe(today);

        var itemWithEmptyDto = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m
        });

        var consumedEmptyDto = await _pantryAppService.ConsumeAsync(itemWithEmptyDto.Id, new ConsumePantryItemDto
        {
            ConsumedDate = null
        });
        consumedEmptyDto.State.ShouldBe(PantryItemState.Consumed);
        consumedEmptyDto.ConsumedDate.ShouldBe(today);

        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.ConsumeAsync(itemWithEmptyDto.Id, new ConsumePantryItemDto
            {
                ConsumedDate = new DateTime(1800, 1, 1)
            });
        });

        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.ConsumeAsync(itemWithEmptyDto.Id, new ConsumePantryItemDto
            {
                ConsumedDate = new DateTime(2101, 1, 1)
            });
        });
    }

    [Fact]
    public async Task Should_Deny_Access_To_Other_User_Item()
    {
        // Arrange - Usuario A crea un ítem con nota privada
        var product = await GetOrCreateSampleProductAsync();
        var itemA = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 2m,
            Unit = "unidades",
            PrivateNotes = "Nota secreta del usuario A"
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
                    Quantity = 10m,
                    PrivateNotes = "Intento de sobrescritura ajena"
                });
            });

            // 3. ConsumeAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.ConsumeAsync(itemA.Id, new ConsumePantryItemDto
                {
                    ConsumedDate = DateTime.Today
                });
            });

            // 4. DeleteAsync debe ser denegado (403 Forbidden)
            await Should.ThrowAsync<AbpAuthorizationException>(async () =>
            {
                await _pantryAppService.DeleteAsync(itemA.Id);
            });
        }

        // Assert - La nota del usuario A permanece intacta
        var ownedItem = await _pantryAppService.GetAsync(itemA.Id);
        ownedItem.PrivateNotes.ShouldBe("Nota secreta del usuario A");
    }

    [Fact]
    public async Task Should_Create_And_Update_PrivateNotes_With_Normalization()
    {
        var product = await GetOrCreateSampleProductAsync();

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "paquete",
            PrivateNotes = "  Abrir primero  "
        });

        created.PrivateNotes.ShouldBe("Abrir primero");

        var fetched = await _pantryAppService.GetAsync(created.Id);
        fetched.PrivateNotes.ShouldBe("Abrir primero");

        var list = await _pantryAppService.GetListAsync(new GetPantryListInput { MaxResultCount = 50 });
        list.Items.Single(x => x.Id == created.Id).PrivateNotes.ShouldBe("Abrir primero");

        var updated = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            Quantity = 2m,
            Unit = "paquetes",
            PrivateNotes = "  Consumir en la cena\nGuardar en heladera  "
        });

        updated.PrivateNotes.ShouldBe("Consumir en la cena\nGuardar en heladera");

        var cleared = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            Quantity = 2m,
            Unit = "paquetes",
            PrivateNotes = "   "
        });

        cleared.PrivateNotes.ShouldBeNull();
    }

    [Fact]
    public async Task Should_Reject_PrivateNotes_Exceeding_Max_Length()
    {
        var product = await GetOrCreateSampleProductAsync();
        var tooLongNotes = new string('x', PantryConsts.MaxPrivateNotesLength + 1);

        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                PrivateNotes = tooLongNotes
            });
        });

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            PrivateNotes = "Nota válida"
        });

        await Should.ThrowAsync<AbpValidationException>(async () =>
        {
            await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
            {
                PrivateNotes = tooLongNotes
            });
        });

        var afterFailedUpdate = await _pantryAppService.GetAsync(created.Id);
        afterFailedUpdate.PrivateNotes.ShouldBe("Nota válida");
    }

    [Fact]
    public async Task Should_Flag_And_Sync_Warning_Immediately_On_Create_Expired_Or_ExpiringSoon()
    {
        var today = _expirationManager.GetArgentinaLocalDate();
        var dairyProduct = await CreateProductAsync(ItemCategory.Dairy, "Leche Descremada");
        var dryProduct = await CreateProductAsync(ItemCategory.DryGoods, "Fideos");

        var expiredDate = today.AddDays(-1);
        var expiredItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = dairyProduct.Id,
            Quantity = 1m,
            ExpirationDate = expiredDate
        });

        expiredItem.IsExpired.ShouldBeTrue();
        expiredItem.IsExpiringSoon.ShouldBeFalse();
        expiredItem.ActiveWarnings.Count.ShouldBe(1);
        expiredItem.ActiveWarnings[0].Id.ShouldNotBe(Guid.Empty);
        expiredItem.ActiveWarnings[0].WarningType.ShouldBe(PantryWarningConsts.ExpirationWarningType);
        expiredItem.ActiveWarnings[0].Message.ShouldBe($"Vencido el {expiredDate:dd/MM/yyyy}");

        // DryGoods tiene umbral de 7 días; a 5 días debe marcar IsExpiringSoon = true
        var soonDate = today.AddDays(5);
        var soonItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = dryProduct.Id,
            Quantity = 2m,
            ExpirationDate = soonDate
        });

        soonItem.IsExpired.ShouldBeFalse();
        soonItem.IsExpiringSoon.ShouldBeTrue();
        soonItem.ActiveWarnings.Count.ShouldBe(1);
        soonItem.ActiveWarnings[0].WarningType.ShouldBe(PantryWarningConsts.ExpirationWarningType);
        soonItem.ActiveWarnings[0].Message.ShouldBe($"Próximo a vencer el {soonDate:dd/MM/yyyy}");

        var list = await _pantryAppService.GetListAsync(new GetPantryListInput { MaxResultCount = 50 });
        var listedExpired = list.Items.Single(x => x.Id == expiredItem.Id);
        listedExpired.IsExpired.ShouldBeTrue();
        listedExpired.ActiveWarnings.Count.ShouldBe(1);

        var listedSoon = list.Items.Single(x => x.Id == soonItem.Id);
        listedSoon.IsExpiringSoon.ShouldBeTrue();
        listedSoon.ActiveWarnings.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Should_Deactivate_Warning_And_Clear_Flags_When_Expiration_Extended()
    {
        var today = _expirationManager.GetArgentinaLocalDate();
        var dairyProduct = await CreateProductAsync(ItemCategory.Dairy, "Yogur");

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = dairyProduct.Id,
            ExpirationDate = today.AddDays(1)
        });

        created.IsExpiringSoon.ShouldBeTrue();
        created.ActiveWarnings.Count.ShouldBe(1);

        var updated = await _pantryAppService.UpdateAsync(created.Id, new UpdatePantryItemDto
        {
            ExpirationDate = today.AddDays(30)
        });

        updated.IsExpired.ShouldBeFalse();
        updated.IsExpiringSoon.ShouldBeFalse();
        updated.ActiveWarnings.ShouldBeEmpty();

        var warningsInDb = await WithUnitOfWorkAsync(async () =>
            await _warningRepository.GetListAsync(w => w.PantryItemId == created.Id));
        warningsInDb.Count.ShouldBe(1);
        warningsInDb[0].IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Should_Deactivate_Expiration_And_Dietary_Warnings_And_Reset_Flags_On_Consume()
    {
        var today = _expirationManager.GetArgentinaLocalDate();
        var dairyProduct = await CreateProductAsync(ItemCategory.Dairy, "Queso");

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = dairyProduct.Id,
            ExpirationDate = today.AddDays(1)
        });

        await Task.Delay(20);

        await WithUnitOfWorkAsync(async () =>
        {
            await _warningRepository.InsertAsync(new PantryItemWarning(
                Guid.NewGuid(),
                created.Id,
                PreferenceConsts.DietaryPreferenceWarningType,
                "Coincidencia detectada: leche",
                isActive: true), autoSave: true);
        });

        var beforeConsume = await _pantryAppService.GetAsync(created.Id);
        beforeConsume.ActiveWarnings.Count.ShouldBe(2);
        beforeConsume.ActiveWarnings[0].WarningType.ShouldBe(PantryWarningConsts.ExpirationWarningType);
        beforeConsume.ActiveWarnings[1].WarningType.ShouldBe(PreferenceConsts.DietaryPreferenceWarningType);
        beforeConsume.ActiveWarnings[0].CreationTime.ShouldBeLessThanOrEqualTo(beforeConsume.ActiveWarnings[1].CreationTime);

        var consumedDate = today;
        var consumed = await _pantryAppService.ConsumeAsync(created.Id, new ConsumePantryItemDto
        {
            ConsumedDate = consumedDate
        });

        consumed.State.ShouldBe(PantryItemState.Consumed);
        consumed.ConsumedDate.ShouldBe(consumedDate.Date);
        consumed.IsExpired.ShouldBeFalse();
        consumed.IsExpiringSoon.ShouldBeFalse();
        consumed.ActiveWarnings.ShouldBeEmpty();

        var warningsInDb = await WithUnitOfWorkAsync(async () =>
            await _warningRepository.GetListAsync(w => w.PantryItemId == created.Id));
        warningsInDb.Single(w => w.WarningType == PantryWarningConsts.ExpirationWarningType).IsActive.ShouldBeFalse();
        warningsInDb.Single(w => w.WarningType == PreferenceConsts.DietaryPreferenceWarningType).IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Should_Cascade_Delete_Warnings_When_Pantry_Item_Is_Deleted()
    {
        var today = _expirationManager.GetArgentinaLocalDate();
        var dairyProduct = await CreateProductAsync(ItemCategory.Dairy, "Manteca");

        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = dairyProduct.Id,
            ExpirationDate = today.AddDays(-2)
        });

        var warningsBefore = await WithUnitOfWorkAsync(async () =>
            await _warningRepository.GetListAsync(w => w.PantryItemId == created.Id));
        warningsBefore.Count.ShouldBe(1);

        await _pantryAppService.DeleteAsync(created.Id);

        var warningsAfter = await WithUnitOfWorkAsync(async () =>
            await _warningRepository.GetListAsync(w => w.PantryItemId == created.Id));
        warningsAfter.ShouldBeEmpty();
    }

    [Fact]
    public async Task Should_Sort_Pantry_Items_By_Default_Rules()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();

        var acelga = await CreateProductAsync(ItemCategory.FruitsAndVegetables, "Acelga");
        var zanahoria = await CreateProductAsync(ItemCategory.FruitsAndVegetables, "Zanahoria");
        var yogurVencido = await CreateProductAsync(ItemCategory.Dairy, "Yogur Vencido");
        var quesoManana = await CreateProductAsync(ItemCategory.Dairy, "Queso Mañana");
        var lecheManana = await CreateProductAsync(ItemCategory.Dairy, "Leche Mañana");
        var fideosLejanos = await CreateProductAsync(ItemCategory.DryGoods, "Fideos Lejanos");

        var manzanaCons = await CreateProductAsync(ItemCategory.FruitsAndVegetables, "Manzana Consumida");
        var bananaCons = await CreateProductAsync(ItemCategory.FruitsAndVegetables, "Banana Consumida");
        var arrozHoy = await CreateProductAsync(ItemCategory.DryGoods, "Arroz Consumido Hoy");
        var polentaAyer = await CreateProductAsync(ItemCategory.DryGoods, "Polenta Consumida Ayer");
        var avenaAyer = await CreateProductAsync(ItemCategory.DryGoods, "Avena Consumida Ayer");
        var panViejo = await CreateProductAsync(ItemCategory.Bakery, "Pan Consumido Viejo");
        var salDescartada = await CreateProductAsync(ItemCategory.Condiments, "Sal Descartada");

        using (ChangeCurrentUser(userId, "sort_user"))
        {
            // Insertar en orden mezclado para comprobar el ordenamiento del servidor
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = fideosLejanos.Id, ExpirationDate = today.AddDays(10) });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = zanahoria.Id, ExpirationDate = null });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = quesoManana.Id, ExpirationDate = today.AddDays(1) });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = yogurVencido.Id, ExpirationDate = today.AddDays(-2) });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = acelga.Id, ExpirationDate = null });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = lecheManana.Id, ExpirationDate = today.AddDays(1) });

            var c1 = await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = panViejo.Id });
            await _pantryAppService.ConsumeAsync(c1.Id, new ConsumePantryItemDto { ConsumedDate = today.AddDays(-5) });

            var c2 = await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = polentaAyer.Id });
            await _pantryAppService.ConsumeAsync(c2.Id, new ConsumePantryItemDto { ConsumedDate = today.AddDays(-1) });

            var c3 = await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = avenaAyer.Id });
            await _pantryAppService.ConsumeAsync(c3.Id, new ConsumePantryItemDto { ConsumedDate = today.AddDays(-1) });

            var c4 = await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = arrozHoy.Id });
            await _pantryAppService.ConsumeAsync(c4.Id, new ConsumePantryItemDto { ConsumedDate = today });

            await WithUnitOfWorkAsync(async () =>
            {
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(Guid.NewGuid(), userId, manzanaCons.Id, null, PantryItemState.Consumed),
                    autoSave: true);
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(Guid.NewGuid(), userId, bananaCons.Id, null, PantryItemState.Consumed),
                    autoSave: true);
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(Guid.NewGuid(), userId, salDescartada.Id, null, PantryItemState.Discarded),
                    autoSave: true);
            });

            var result = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                SkipCount = 0,
                MaxResultCount = 50
            });

            result.TotalCount.ShouldBe(13);
            result.Items.Select(x => x.ProductName).ShouldBe(new[]
            {
                "Acelga",
                "Zanahoria",
                "Yogur Vencido",
                "Leche Mañana",
                "Queso Mañana",
                "Fideos Lejanos",
                "Banana Consumida",
                "Manzana Consumida",
                "Arroz Consumido Hoy",
                "Avena Consumida Ayer",
                "Polenta Consumida Ayer",
                "Pan Consumido Viejo",
                "Sal Descartada"
            });

            var paged = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                SkipCount = 2,
                MaxResultCount = 4
            });

            paged.TotalCount.ShouldBe(13);
            paged.Items.Select(x => x.ProductName).ShouldBe(new[]
            {
                "Yogur Vencido",
                "Leche Mañana",
                "Queso Mañana",
                "Fideos Lejanos"
            });
        }
    }

    [Fact]
    public async Task Should_Filter_Pantry_Items_By_Category()
    {
        var userId = Guid.NewGuid();
        var dairy = await CreateProductAsync(ItemCategory.Dairy, "Leche Filtrada");
        var dry = await CreateProductAsync(ItemCategory.DryGoods, "Fideos Filtrados");
        var snacks = await CreateProductAsync(ItemCategory.Snacks, "Galletitas Filtradas");

        using (ChangeCurrentUser(userId, "cat_filter_user"))
        {
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = dairy.Id, Quantity = 1m });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = dry.Id, Quantity = 2m });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = snacks.Id, Quantity = 3m });

            var dairyOnly = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Category = ItemCategory.Dairy,
                MaxResultCount = 50
            });

            dairyOnly.TotalCount.ShouldBe(1);
            dairyOnly.Items.Single().ProductName.ShouldBe("Leche Filtrada");

            var dryOnly = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Category = ItemCategory.DryGoods,
                MaxResultCount = 50
            });

            dryOnly.TotalCount.ShouldBe(1);
            dryOnly.Items.Single().ProductName.ShouldBe("Fideos Filtrados");
        }
    }

    [Fact]
    public async Task Should_Filter_Pantry_Items_By_State()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();
        var p1 = await CreateProductAsync(ItemCategory.Dairy, "Activo Uno");
        var p2 = await CreateProductAsync(ItemCategory.DryGoods, "Activo Dos");
        var p3 = await CreateProductAsync(ItemCategory.Bakery, "Consumido Uno");
        var p4 = await CreateProductAsync(ItemCategory.Other, "Descartado Uno");

        using (ChangeCurrentUser(userId, "state_filter_user"))
        {
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = p1.Id });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = p2.Id });
            var toConsume = await _pantryAppService.CreateAsync(new CreatePantryItemDto { ProductId = p3.Id });
            await _pantryAppService.ConsumeAsync(toConsume.Id, new ConsumePantryItemDto { ConsumedDate = today });

            await WithUnitOfWorkAsync(async () =>
            {
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(Guid.NewGuid(), userId, p4.Id, null, PantryItemState.Discarded),
                    autoSave: true);
            });

            var actives = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                State = PantryItemState.Active,
                MaxResultCount = 50
            });

            actives.TotalCount.ShouldBe(2);
            actives.Items.ShouldAllBe(x => x.State == PantryItemState.Active);

            var consumed = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                State = PantryItemState.Consumed,
                MaxResultCount = 50
            });

            consumed.TotalCount.ShouldBe(1);
            consumed.Items.Single().ProductName.ShouldBe("Consumido Uno");
        }
    }

    [Fact]
    public async Task Should_Filter_Pantry_Items_By_Expiration_Status()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();
        var expiredProd = await CreateProductAsync(ItemCategory.Dairy, "Leche Vencida");
        var validProd = await CreateProductAsync(ItemCategory.DryGoods, "Arroz Vigente");
        var noDateProd = await CreateProductAsync(ItemCategory.Dairy, "Queso Sin Fecha");
        var consumedExpiredProd = await CreateProductAsync(ItemCategory.Dairy, "Yogur Consumido");

        using (ChangeCurrentUser(userId, "exp_filter_user"))
        {
            await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = expiredProd.Id,
                ExpirationDate = today.AddDays(-1)
            });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = validProd.Id,
                ExpirationDate = today.AddDays(5)
            });
            await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = noDateProd.Id,
                ExpirationDate = null
            });
            var consumedItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = consumedExpiredProd.Id,
                ExpirationDate = today.AddDays(-3)
            });
            await _pantryAppService.ConsumeAsync(consumedItem.Id, new ConsumePantryItemDto { ConsumedDate = today });

            var expiredOnly = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                IsExpired = true,
                MaxResultCount = 50
            });

            expiredOnly.TotalCount.ShouldBe(1);
            expiredOnly.Items.Single().ProductName.ShouldBe("Leche Vencida");
            expiredOnly.Items.Single().IsExpired.ShouldBeTrue();

            var notExpired = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                IsExpired = false,
                MaxResultCount = 50
            });

            notExpired.TotalCount.ShouldBe(3);
            notExpired.Items.ShouldAllBe(x => !x.IsExpired);
            notExpired.Items.Select(x => x.ProductName).ShouldContain("Arroz Vigente");
            notExpired.Items.Select(x => x.ProductName).ShouldContain("Queso Sin Fecha");
            notExpired.Items.Select(x => x.ProductName).ShouldContain("Yogur Consumido");

            var activeAndNotExpired = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                State = PantryItemState.Active,
                IsExpired = false,
                MaxResultCount = 50
            });

            activeAndNotExpired.TotalCount.ShouldBe(2);
            activeAndNotExpired.Items.Select(x => x.ProductName).ShouldBe(new[] { "Queso Sin Fecha", "Arroz Vigente" });

            var combinedAll = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Category = ItemCategory.Dairy,
                State = PantryItemState.Active,
                IsExpired = false,
                MaxResultCount = 50
            });

            combinedAll.TotalCount.ShouldBe(1);
            combinedAll.Items.Single().ProductName.ShouldBe("Queso Sin Fecha");
        }
    }

    [Fact]
    public async Task Should_Apply_Whitelist_Sorting_And_Fallback_To_Default_On_Invalid_Sorting()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();
        var prodA = await CreateProductAsync(ItemCategory.DryGoods, "Arroz Blanco");
        var prodZ = await CreateProductAsync(ItemCategory.DryGoods, "Zanahoria Fresca");

        using (ChangeCurrentUser(userId, "sort_whitelist_user"))
        {
            var first = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = prodA.Id,
                ExpirationDate = today.AddDays(10)
            });
            await Task.Delay(20);
            var second = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = prodZ.Id,
                ExpirationDate = null
            });

            var byProductDesc = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Sorting = "productName desc",
                MaxResultCount = 50
            });
            byProductDesc.Items.Select(x => x.Id).ShouldBe(new[] { second.Id, first.Id });

            var byCreationDesc = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Sorting = "CreationTime desc",
                MaxResultCount = 50
            });
            byCreationDesc.Items.Select(x => x.Id).ShouldBe(new[] { second.Id, first.Id });

            var invalidSort = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Sorting = "columnaInexistente asc",
                MaxResultCount = 50
            });
            // Por defecto: ExpirationDate == null primero en Active
            invalidSort.Items.Select(x => x.Id).ShouldBe(new[] { second.Id, first.Id });

            var maliciousSort = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                Sorting = "CreationTime desc; DROP TABLE AppPantryItems",
                MaxResultCount = 50
            });
            maliciousSort.Items.Select(x => x.Id).ShouldBe(new[] { second.Id, first.Id });
        }
    }

    [Fact]
    public async Task Should_Sync_Dietary_Warning_On_Create_And_Deactivate_On_Consume()
    {
        var user = await WithUnitOfWorkAsync(async () =>
            await _identityUserRepository.InsertAsync(
                new IdentityUser(Guid.NewGuid(), $"dietary_sync_{Guid.NewGuid():N}"[..18], "dietary_sync@test.local"),
                autoSave: true));
        var userId = user.Id;
        var glutenProduct = await WithUnitOfWorkAsync(async () => await _productRepository.InsertAsync(new Product(
            Guid.NewGuid(),
            $"779{Guid.NewGuid():N}"[..13],
            "Galletitas de Trigo",
            ItemCategory.Snacks,
            brand: "Marca Test",
            ingredients: "Harina de trigo, azúcar",
            allergens: "en:gluten"
        ), autoSave: true));

        var incompleteProduct = await WithUnitOfWorkAsync(async () => await _productRepository.InsertAsync(new Product(
            Guid.NewGuid(),
            $"779{Guid.NewGuid():N}"[..13],
            "Producto Artesanal Sin Datos",
            ItemCategory.Other,
            brand: "Artesanal",
            ingredients: null,
            allergens: null
        ), autoSave: true));

        await WithUnitOfWorkAsync(async () =>
        {
            await _preferenceRepository.InsertAsync(new UserDietaryPreference(
                Guid.NewGuid(),
                userId,
                new[] { "gluten" },
                showAlertsOnScreen: true), autoSave: true);
        });

        using (ChangeCurrentUser(userId, "dietary_sync_user"))
        {
            var warnedItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = glutenProduct.Id,
                Quantity = 1m
            });

            warnedItem.ActiveWarnings.Count.ShouldBe(1);
            warnedItem.ActiveWarnings[0].WarningType.ShouldBe(PreferenceConsts.DietaryPreferenceWarningType);
            warnedItem.ActiveWarnings[0].Message.ShouldContain("gluten");

            var unverifiableItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = incompleteProduct.Id,
                Quantity = 1m
            });

            unverifiableItem.ActiveWarnings.Count.ShouldBe(1);
            unverifiableItem.ActiveWarnings[0].WarningType.ShouldBe(PreferenceConsts.DietaryPreferenceWarningType);
            unverifiableItem.ActiveWarnings[0].Message.ShouldBe(DietaryWarningManager.UnverifiableWarningMessage);

            var consumed = await _pantryAppService.ConsumeAsync(warnedItem.Id);
            consumed.State.ShouldBe(PantryItemState.Consumed);
            consumed.ActiveWarnings.ShouldBeEmpty();

            var warningInDb = await WithUnitOfWorkAsync(async () =>
                await _warningRepository.FindAsync(w =>
                    w.PantryItemId == warnedItem.Id &&
                    w.WarningType == PreferenceConsts.DietaryPreferenceWarningType));
            warningInDb.ShouldNotBeNull();
            warningInDb.IsActive.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Should_TieBreak_Default_Sorting_By_Id_When_Product_And_ExpirationDate_Match()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();
        var product = await CreateProductAsync(ItemCategory.Dairy, "Leche Desempate");

        var noDateHighId = Guid.Parse("99999999-9999-4999-8999-999999999999");
        var noDateLowId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var datedHighId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        var datedLowId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var sharedExpiration = today.AddDays(5);

        using (ChangeCurrentUser(userId, "tiebreak_user"))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(noDateHighId, userId, product.Id, expirationDate: null),
                    autoSave: true);
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(noDateLowId, userId, product.Id, expirationDate: null),
                    autoSave: true);
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(datedHighId, userId, product.Id, expirationDate: sharedExpiration),
                    autoSave: true);
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(datedLowId, userId, product.Id, expirationDate: sharedExpiration),
                    autoSave: true);
            });

            var fullList = await _pantryAppService.GetListAsync(new GetPantryListInput
            {
                SkipCount = 0,
                MaxResultCount = 50
            });

            var expectedOrder = new[] { noDateLowId, noDateHighId, datedLowId, datedHighId };
            fullList.TotalCount.ShouldBe(4);
            fullList.Items.Select(x => x.Id).ShouldBe(expectedOrder);

            for (var pageIndex = 0; pageIndex < expectedOrder.Length; pageIndex++)
            {
                var singlePage = await _pantryAppService.GetListAsync(new GetPantryListInput
                {
                    SkipCount = pageIndex,
                    MaxResultCount = 1
                });

                singlePage.TotalCount.ShouldBe(4);
                singlePage.Items.Count.ShouldBe(1);
                singlePage.Items[0].Id.ShouldBe(expectedOrder[pageIndex]);
            }
        }
    }

    [Fact]
    public async Task Should_Keep_Original_ConsumedDate_When_ConsumeAsync_Called_Repeatedly()
    {
        var product = await GetOrCreateSampleProductAsync();
        var created = await _pantryAppService.CreateAsync(new CreatePantryItemDto
        {
            ProductId = product.Id,
            Quantity = 1m,
            Unit = "unidades"
        });

        var originalConsumedDate = new DateTime(2026, 11, 20);
        var firstConsume = await _pantryAppService.ConsumeAsync(created.Id, new ConsumePantryItemDto
        {
            ConsumedDate = originalConsumedDate
        });

        firstConsume.State.ShouldBe(PantryItemState.Consumed);
        firstConsume.ConsumedDate.ShouldBe(originalConsumedDate.Date);

        var secondConsumeOtherDate = await _pantryAppService.ConsumeAsync(created.Id, new ConsumePantryItemDto
        {
            ConsumedDate = new DateTime(2026, 12, 5)
        });
        secondConsumeOtherDate.State.ShouldBe(PantryItemState.Consumed);
        secondConsumeOtherDate.ConsumedDate.ShouldBe(originalConsumedDate.Date);

        var thirdConsumeWithoutBody = await _pantryAppService.ConsumeAsync(created.Id);
        thirdConsumeWithoutBody.State.ShouldBe(PantryItemState.Consumed);
        thirdConsumeWithoutBody.ConsumedDate.ShouldBe(originalConsumedDate.Date);

        var fourthConsumeWithNullDate = await _pantryAppService.ConsumeAsync(created.Id, new ConsumePantryItemDto
        {
            ConsumedDate = null
        });
        fourthConsumeWithNullDate.State.ShouldBe(PantryItemState.Consumed);
        fourthConsumeWithNullDate.ConsumedDate.ShouldBe(originalConsumedDate.Date);

        var fetched = await _pantryAppService.GetAsync(created.Id);
        fetched.State.ShouldBe(PantryItemState.Consumed);
        fetched.ConsumedDate.ShouldBe(originalConsumedDate.Date);

        var entityInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(created.Id));
        entityInDb.ShouldNotBeNull();
        entityInDb.ConsumedDate.ShouldBe(originalConsumedDate.Date);
    }

    [Fact]
    public async Task Should_Reject_Update_When_Item_Is_Consumed_Or_Discarded()
    {
        var userId = Guid.NewGuid();
        var today = _expirationManager.GetArgentinaLocalDate();
        var product = await GetOrCreateSampleProductAsync();
        var originalExpiration = today.AddDays(10);

        using (ChangeCurrentUser(userId, "closed_edit_user"))
        {
            var consumedItem = await _pantryAppService.CreateAsync(new CreatePantryItemDto
            {
                ProductId = product.Id,
                Quantity = 2m,
                Unit = "kg",
                ExpirationDate = originalExpiration,
                PrivateNotes = "Nota original consumido"
            });
            var consumedDate = today;
            await _pantryAppService.ConsumeAsync(consumedItem.Id, new ConsumePantryItemDto
            {
                ConsumedDate = consumedDate
            });

            var consumedException = await Should.ThrowAsync<BusinessException>(async () =>
            {
                await _pantryAppService.UpdateAsync(consumedItem.Id, new UpdatePantryItemDto
                {
                    Quantity = 99m,
                    Unit = "litros",
                    ExpirationDate = today.AddDays(30),
                    PrivateNotes = "Intento modificar consumido"
                });
            });
            consumedException.Code.ShouldBe(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);

            var consumedInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(consumedItem.Id));
            consumedInDb.ShouldNotBeNull();
            consumedInDb.State.ShouldBe(PantryItemState.Consumed);
            consumedInDb.Quantity.ShouldBe(2m);
            consumedInDb.Unit.ShouldBe("kg");
            consumedInDb.ExpirationDate.ShouldBe(originalExpiration.Date);
            consumedInDb.PrivateNotes.ShouldBe("Nota original consumido");
            consumedInDb.ConsumedDate.ShouldBe(consumedDate.Date);

            var discardedId = Guid.NewGuid();
            await WithUnitOfWorkAsync(async () =>
            {
                await _pantryItemRepository.InsertAsync(
                    new PantryItem(
                        discardedId,
                        userId,
                        product.Id,
                        originalExpiration,
                        PantryItemState.Discarded,
                        quantity: 3m,
                        unit: "unidades",
                        privateNotes: "Nota original descartado"),
                    autoSave: true);
            });

            var discardedException = await Should.ThrowAsync<BusinessException>(async () =>
            {
                await _pantryAppService.UpdateAsync(discardedId, new UpdatePantryItemDto
                {
                    Quantity = 10m,
                    Unit = "g",
                    ExpirationDate = today.AddDays(20),
                    PrivateNotes = "Intento modificar descartado"
                });
            });
            discardedException.Code.ShouldBe(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);

            var discardedInDb = await WithUnitOfWorkAsync(async () => await _pantryItemRepository.FindAsync(discardedId));
            discardedInDb.ShouldNotBeNull();
            discardedInDb.State.ShouldBe(PantryItemState.Discarded);
            discardedInDb.Quantity.ShouldBe(3m);
            discardedInDb.Unit.ShouldBe("unidades");
            discardedInDb.ExpirationDate.ShouldBe(originalExpiration.Date);
            discardedInDb.PrivateNotes.ShouldBe("Nota original descartado");
        }
    }
}
