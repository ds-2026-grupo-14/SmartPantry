using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using SmartPantry.Pantry;
using SmartPantry.Permissions;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace SmartPantry.Products;

[Authorize]
public class ProductAppService :
    CrudAppService<
        Product,
        ProductDto,
        Guid,
        PagedAndSortedResultRequestDto,
        CreateProductDto,
        UpdateProductDto>,
    IProductAppService
{
    private readonly IRepository<PantryItem, Guid>? _pantryItemRepository;

    public ProductAppService(
        IRepository<Product, Guid> repository,
        IRepository<PantryItem, Guid>? pantryItemRepository = null)
        : base(repository)
    {
        _pantryItemRepository = pantryItemRepository;
    }

    public override Task<ProductDto> GetAsync(Guid id)
        => base.GetAsync(id);

    public override Task<PagedResultDto<ProductDto>> GetListAsync(PagedAndSortedResultRequestDto input)
        => base.GetListAsync(input);

    protected override IQueryable<Product> ApplySorting(IQueryable<Product> query, PagedAndSortedResultRequestDto input)
    {
        var normalized = input.Sorting?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return query.OrderBy(x => x.Name).ThenBy(x => x.Id);
        }

        var parts = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var field = parts[0].ToLowerInvariant();
        var descending = parts.Length > 1 && parts[1].Equals("desc", StringComparison.OrdinalIgnoreCase);

        return (field, descending) switch
        {
            ("name", true) => query.OrderByDescending(x => x.Name).ThenBy(x => x.Id),
            ("name", false) => query.OrderBy(x => x.Name).ThenBy(x => x.Id),
            ("barcode", true) => query.OrderByDescending(x => x.Barcode).ThenBy(x => x.Id),
            ("barcode", false) => query.OrderBy(x => x.Barcode).ThenBy(x => x.Id),
            ("brand", true) => query.OrderByDescending(x => x.Brand).ThenBy(x => x.Id),
            ("brand", false) => query.OrderBy(x => x.Brand).ThenBy(x => x.Id),
            ("category", true) => query.OrderByDescending(x => x.Category).ThenBy(x => x.Id),
            ("category", false) => query.OrderBy(x => x.Category).ThenBy(x => x.Id),
            ("nutriscore", true) => query.OrderByDescending(x => x.NutriScore).ThenBy(x => x.Id),
            ("nutriscore", false) => query.OrderBy(x => x.NutriScore).ThenBy(x => x.Id),
            ("novagroup", true) => query.OrderByDescending(x => x.NovaGroup).ThenBy(x => x.Id),
            ("novagroup", false) => query.OrderBy(x => x.NovaGroup).ThenBy(x => x.Id),
            ("id", true) => query.OrderByDescending(x => x.Id),
            ("id", false) => query.OrderBy(x => x.Id),
            _ => query.OrderBy(x => x.Name).ThenBy(x => x.Id)
        };
    }

    [Authorize(SmartPantryPermissions.Products.Delete)]
    public override async Task DeleteAsync(Guid id)
    {
        if (_pantryItemRepository is not null &&
            await _pantryItemRepository.AnyAsync(x => x.ProductId == id))
        {
            throw new BusinessException(
                SmartPantryDomainErrorCodes.ProductInUseByPantry,
                "No se puede eliminar un producto que está referenciado en al menos una despensa.");
        }

        await base.DeleteAsync(id);
    }

    public override async Task<ProductDto> CreateAsync(CreateProductDto input)
    {
        var normalizedBarcode = input.Barcode.Trim();
        var existing = await Repository.FindAsync(x => x.Barcode == normalizedBarcode);
        if (existing is not null)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.DuplicateProductBarcode);
        }

        var product = new Product(
            GuidGenerator.Create(),
            normalizedBarcode,
            input.Name,
            input.Category,
            input.Brand,
            input.Quantity,
            input.Ingredients,
            input.Allergens,
            input.ExternalCategories,
            input.ImageUrl,
            input.NutriScore,
            input.NovaGroup
        );

        await Repository.InsertAsync(product, autoSave: true);

        return await MapToGetOutputDtoAsync(product);
    }

    // Sobreescribimos UpdateAsync para delegar la mutación a las reglas del dominio
    [Authorize(SmartPantryPermissions.Products.Edit)]
    public override async Task<ProductDto> UpdateAsync(Guid id, UpdateProductDto input)
    {
        var product = await Repository.GetAsync(id);

        product.Update(
            input.Name,
            input.Category,
            input.Brand,
            input.Quantity,
            input.Ingredients,
            input.Allergens,
            input.ExternalCategories,
            input.ImageUrl,
            input.NutriScore,
            input.NovaGroup
        );

        await Repository.UpdateAsync(product, autoSave: true);

        return await MapToGetOutputDtoAsync(product);
    }

    public async Task<ProductDto> SaveFromExternalAsync(SaveExternalProductDto input)
    {
        var normalizedBarcode = input.Barcode.Trim();
        var existing = await Repository.FindAsync(x => x.Barcode == normalizedBarcode);

        if (existing is null)
        {
            var product = new Product(
                GuidGenerator.Create(),
                normalizedBarcode,
                input.Name,
                input.Category,
                input.Brand,
                input.Quantity,
                input.Ingredients,
                input.Allergens,
                input.ExternalCategories,
                input.ImageUrl,
                input.NutriScore,
                input.NovaGroup
            );

            try
            {
                using (var insertUow = UnitOfWorkManager.Begin(new AbpUnitOfWorkOptions(), requiresNew: true))
                {
                    await Repository.InsertAsync(product, autoSave: true);
                    await insertUow.CompleteAsync();
                }

                return await MapToGetOutputDtoAsync(product);
            }
            catch (Exception)
            {
                existing = await Repository.FindAsync(x => x.Barcode == normalizedBarcode);
                if (existing is null)
                {
                    throw;
                }
            }
        }

        var hasChanges =
            (existing.Brand is null && !string.IsNullOrWhiteSpace(input.Brand)) ||
            (existing.Quantity is null && !string.IsNullOrWhiteSpace(input.Quantity)) ||
            (existing.Ingredients is null && !string.IsNullOrWhiteSpace(input.Ingredients)) ||
            (existing.Allergens is null && !string.IsNullOrWhiteSpace(input.Allergens)) ||
            (existing.ExternalCategories is null && !string.IsNullOrWhiteSpace(input.ExternalCategories)) ||
            (existing.ImageUrl is null && !string.IsNullOrWhiteSpace(input.ImageUrl)) ||
            (existing.NutriScore is null && !string.IsNullOrWhiteSpace(input.NutriScore)) ||
            (!existing.NovaGroup.HasValue && input.NovaGroup.HasValue);

        if (hasChanges)
        {
            existing.Update(
                existing.Name,
                existing.Category,
                existing.Brand ?? input.Brand,
                existing.Quantity ?? input.Quantity,
                existing.Ingredients ?? input.Ingredients,
                existing.Allergens ?? input.Allergens,
                existing.ExternalCategories ?? input.ExternalCategories,
                existing.ImageUrl ?? input.ImageUrl,
                existing.NutriScore ?? input.NutriScore,
                existing.NovaGroup ?? input.NovaGroup
            );

            await Repository.UpdateAsync(existing, autoSave: true);
        }

        return await MapToGetOutputDtoAsync(existing);
    }

    public async Task<ProductDto> CreateManualAsync(CreateManualProductDto input)
    {
        var trimmedBarcode = input.Barcode?.Trim();
        string resolvedBarcode;

        if (!string.IsNullOrEmpty(trimmedBarcode))
        {
            var existing = await Repository.FindAsync(x => x.Barcode == trimmedBarcode);
            if (existing is not null)
            {
                throw new BusinessException(SmartPantryDomainErrorCodes.DuplicateProductBarcode);
            }

            resolvedBarcode = trimmedBarcode;
        }
        else
        {
            resolvedBarcode = await GenerateUniqueManualBarcodeAsync();
        }

        var product = new Product(
            GuidGenerator.Create(),
            resolvedBarcode,
            input.Name,
            input.Category,
            input.Brand,
            input.Quantity,
            input.Ingredients,
            input.Allergens
        );

        await Repository.InsertAsync(product, autoSave: true);

        return await MapToGetOutputDtoAsync(product);
    }

    private async Task<string> GenerateUniqueManualBarcodeAsync()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var suffix = Guid.NewGuid()
                .ToString("N")[..ProductConsts.ManualBarcodeSuffixLength]
                .ToUpperInvariant();
            var candidate = $"{ProductConsts.ManualBarcodePrefix}{suffix}";

            if (await Repository.FindAsync(x => x.Barcode == candidate) is null)
            {
                return candidate;
            }
        }

        var fallbackLength = ProductConsts.MaxBarcodeLength - ProductConsts.ManualBarcodePrefix.Length;
        var fallbackSuffix = Guid.NewGuid()
            .ToString("N")[..fallbackLength]
            .ToUpperInvariant();
        return $"{ProductConsts.ManualBarcodePrefix}{fallbackSuffix}";
    }
}