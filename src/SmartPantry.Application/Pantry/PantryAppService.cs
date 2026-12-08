using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using SmartPantry.Preferences;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Users;

namespace SmartPantry.Pantry;

[Authorize]
public class PantryAppService : SmartPantryAppService, IPantryAppService
{
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly IRepository<PantryItemWarning, Guid> _warningRepository;
    private readonly IRepository<UserDietaryPreference, Guid> _preferenceRepository;
    private readonly PantryExpirationManager _expirationManager;
    private readonly DietaryWarningManager _dietaryWarningManager;

    public PantryAppService(
        IRepository<PantryItem, Guid> pantryItemRepository,
        IRepository<Product, Guid> productRepository,
        IRepository<PantryItemWarning, Guid> warningRepository,
        IRepository<UserDietaryPreference, Guid> preferenceRepository,
        PantryExpirationManager expirationManager,
        DietaryWarningManager dietaryWarningManager)
    {
        _pantryItemRepository = pantryItemRepository;
        _productRepository = productRepository;
        _warningRepository = warningRepository;
        _preferenceRepository = preferenceRepository;
        _expirationManager = expirationManager;
        _dietaryWarningManager = dietaryWarningManager;
    }

    public async Task<PantryItemDto> GetAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        return await MapToDtoAsync(item);
    }

    public async Task<PagedResultDto<PantryItemDto>> GetListAsync(GetPantryListInput input)
    {
        var currentUserId = CurrentUser.GetId();
        var today = _expirationManager.GetArgentinaLocalDate();

        var pantryQueryable = await _pantryItemRepository.GetQueryableAsync();
        var productQueryable = await _productRepository.GetQueryableAsync();

        var query =
            from item in pantryQueryable
            join product in productQueryable on item.ProductId equals product.Id
            where item.UserId == currentUserId
            select new PantryItemProductRow { Item = item, Product = product };

        if (input.Category.HasValue)
        {
            var category = input.Category.Value;
            query = query.Where(x => x.Product.Category == category);
        }

        if (input.State.HasValue)
        {
            var state = input.State.Value;
            query = query.Where(x => x.Item.State == state);
        }

        if (input.IsExpired == true)
        {
            query = query.Where(x =>
                x.Item.State == PantryItemState.Active &&
                x.Item.ExpirationDate != null &&
                x.Item.ExpirationDate < today);
        }
        else if (input.IsExpired == false)
        {
            query = query.Where(x =>
                x.Item.State != PantryItemState.Active ||
                x.Item.ExpirationDate == null ||
                x.Item.ExpirationDate >= today);
        }

        var totalCount = await AsyncExecuter.CountAsync(query);
        if (totalCount == 0)
        {
            return new PagedResultDto<PantryItemDto>(0, new List<PantryItemDto>());
        }

        var orderedQuery = ApplySorting(query, input.Sorting)
            .Skip(input.SkipCount)
            .Take(input.MaxResultCount);

        var pagedRows = await AsyncExecuter.ToListAsync(orderedQuery);
        if (pagedRows.Count == 0)
        {
            return new PagedResultDto<PantryItemDto>(totalCount, new List<PantryItemDto>());
        }

        var itemIds = pagedRows.Select(x => x.Item.Id).Distinct().ToList();
        var activeWarnings = await _warningRepository.GetListAsync(
            w => itemIds.Contains(w.PantryItemId) && w.IsActive);
        var warningsDict = activeWarnings
            .GroupBy(w => w.PantryItemId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<PantryItemWarning>)g.OrderBy(w => w.CreationTime).ToList());

        var dtos = pagedRows.Select(row =>
        {
            warningsDict.TryGetValue(row.Item.Id, out var itemWarnings);

            return BuildPantryItemDto(
                row.Item,
                row.Product,
                itemWarnings ?? Array.Empty<PantryItemWarning>(),
                today);
        }).ToList();

        return new PagedResultDto<PantryItemDto>(totalCount, dtos);
    }

    public async Task<PantryItemDto> CreateAsync(CreatePantryItemDto input)
    {
        var currentUserId = CurrentUser.GetId();
        var product = await _productRepository.GetAsync(input.ProductId);

        var item = new PantryItem(
            GuidGenerator.Create(),
            currentUserId,
            input.ProductId,
            input.ExpirationDate?.Date,
            PantryItemState.Active,
            input.Quantity,
            input.Unit,
            input.PrivateNotes
        );

        await _pantryItemRepository.InsertAsync(item, autoSave: true);
        await _expirationManager.SyncItemExpirationWarningAsync(item, product.Category, autoSave: true);

        var preference = await _preferenceRepository.FindAsync(x => x.UserId == currentUserId);
        await _dietaryWarningManager.SyncItemDietaryWarningAsync(item, product, preference);
        await SaveCurrentUnitOfWorkChangesAsync();

        return await MapToDtoAsync(item, product);
    }

    public async Task<PantryItemDto> UpdateAsync(Guid id, UpdatePantryItemDto input)
    {
        var item = await GetOwnedItemAsync(id);
        if (item.State != PantryItemState.Active)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);
        }

        item.SetQuantity(input.Quantity);
        item.SetUnit(input.Unit);
        item.SetExpirationDate(input.ExpirationDate?.Date);
        item.SetPrivateNotes(input.PrivateNotes);

        await _pantryItemRepository.UpdateAsync(item, autoSave: true);

        var product = await _productRepository.FindAsync(item.ProductId);
        await _expirationManager.SyncItemExpirationWarningAsync(
            item,
            product?.Category ?? ItemCategory.Undefined,
            autoSave: true);

        return await MapToDtoAsync(item, product);
    }

    public async Task<PantryItemDto> ConsumeAsync(Guid id, ConsumePantryItemDto? input = null)
    {
        var item = await GetOwnedItemAsync(id);
        if (item.State == PantryItemState.Consumed)
        {
            return await MapToDtoAsync(item);
        }

        if (item.State == PantryItemState.Discarded)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.CannotEditClosedPantryItem);
        }

        var effectiveConsumedDate = (input?.ConsumedDate ?? _expirationManager.GetArgentinaLocalDate()).Date;
        item.Consume(effectiveConsumedDate);

        await _pantryItemRepository.UpdateAsync(item, autoSave: true);

        var product = await _productRepository.FindAsync(item.ProductId);
        await _expirationManager.SyncItemExpirationWarningAsync(
            item,
            product?.Category ?? ItemCategory.Undefined,
            autoSave: true);

        if (product is not null)
        {
            var preference = await _preferenceRepository.FindAsync(x => x.UserId == item.UserId);
            await _dietaryWarningManager.SyncItemDietaryWarningAsync(item, product, preference);
        }
        else
        {
            var existingDietaryWarning = await _warningRepository.FindAsync(
                w => w.PantryItemId == item.Id && w.WarningType == PreferenceConsts.DietaryPreferenceWarningType);
            if (existingDietaryWarning is { IsActive: true })
            {
                existingDietaryWarning.Deactivate();
                await _warningRepository.UpdateAsync(existingDietaryWarning, autoSave: true);
            }
        }

        await SaveCurrentUnitOfWorkChangesAsync();

        return await MapToDtoAsync(item, product);
    }

    public async Task DeleteAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        await _pantryItemRepository.DeleteAsync(item, autoSave: true);
    }

    private async Task SaveCurrentUnitOfWorkChangesAsync()
    {
        if (CurrentUnitOfWork is not null)
        {
            await CurrentUnitOfWork.SaveChangesAsync();
        }
    }

    private static IOrderedQueryable<PantryItemProductRow> ApplySorting(
        IQueryable<PantryItemProductRow> query,
        string? sorting)
    {
        if (!string.IsNullOrWhiteSpace(sorting))
        {
            var parts = sorting.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 1 or 2)
            {
                var direction = parts.Length == 2 ? parts[1].ToLowerInvariant() : "asc";
                if (direction is "asc" or "desc")
                {
                    var isDesc = direction == "desc";
                    var column = parts[0].ToLowerInvariant();
                    IOrderedQueryable<PantryItemProductRow>? ordered = column switch
                    {
                        "creationtime" => isDesc ? query.OrderByDescending(x => x.Item.CreationTime) : query.OrderBy(x => x.Item.CreationTime),
                        "expirationdate" => isDesc ? query.OrderByDescending(x => x.Item.ExpirationDate) : query.OrderBy(x => x.Item.ExpirationDate),
                        "consumeddate" => isDesc ? query.OrderByDescending(x => x.Item.ConsumedDate) : query.OrderBy(x => x.Item.ConsumedDate),
                        "quantity" => isDesc ? query.OrderByDescending(x => x.Item.Quantity) : query.OrderBy(x => x.Item.Quantity),
                        "unit" => isDesc ? query.OrderByDescending(x => x.Item.Unit) : query.OrderBy(x => x.Item.Unit),
                        "state" => isDesc ? query.OrderByDescending(x => x.Item.State) : query.OrderBy(x => x.Item.State),
                        "productname" => isDesc ? query.OrderByDescending(x => x.Product.Name) : query.OrderBy(x => x.Product.Name),
                        _ => null
                    };

                    if (ordered is not null)
                    {
                        return ordered.ThenBy(x => x.Product.Name).ThenBy(x => x.Item.Id);
                    }
                }
            }
        }

        return ApplyDefaultSorting(query);
    }

    private static IOrderedQueryable<PantryItemProductRow> ApplyDefaultSorting(
        IQueryable<PantryItemProductRow> query)
    {
        return query
            .OrderBy(x =>
                x.Item.State == PantryItemState.Active ? 0 :
                x.Item.State == PantryItemState.Consumed ? 1 : 2)
            .ThenBy(x =>
                x.Item.State == PantryItemState.Active
                    ? (x.Item.ExpirationDate == null ? 0 : 1)
                    : x.Item.State == PantryItemState.Consumed
                        ? (x.Item.ConsumedDate == null ? 0 : 1)
                        : 0)
            .ThenBy(x => x.Item.State == PantryItemState.Active ? x.Item.ExpirationDate : null)
            .ThenByDescending(x => x.Item.State == PantryItemState.Consumed ? x.Item.ConsumedDate : null)
            .ThenBy(x => x.Product.Name)
            .ThenBy(x => x.Item.Id);
    }

    private async Task<PantryItem> GetOwnedItemAsync(Guid id)
    {
        var item = await _pantryItemRepository.GetAsync(id);
        var currentUserId = CurrentUser.GetId();

        if (item.UserId != currentUserId)
        {
            throw new AbpAuthorizationException("No tiene permisos para acceder o modificar un ítem de despensa de otro usuario.");
        }

        return item;
    }

    private async Task<PantryItemDto> MapToDtoAsync(PantryItem item, Product? preloadedProduct = null)
    {
        var product = preloadedProduct ?? await _productRepository.FindAsync(item.ProductId);
        var activeWarnings = await _warningRepository.GetListAsync(w => w.PantryItemId == item.Id && w.IsActive);
        var orderedWarnings = activeWarnings.OrderBy(w => w.CreationTime).ToList();
        var today = _expirationManager.GetArgentinaLocalDate();

        return BuildPantryItemDto(item, product, orderedWarnings, today);
    }

    private PantryItemDto BuildPantryItemDto(
        PantryItem item,
        Product? product,
        IReadOnlyList<PantryItemWarning> activeWarnings,
        DateTime today)
    {
        var isExpired = false;
        var isExpiringSoon = false;

        if (item.State == PantryItemState.Active && item.ExpirationDate.HasValue)
        {
            var expDate = item.ExpirationDate.Value.Date;
            var thresholdDays = _expirationManager.GetThresholdDays(product?.Category ?? ItemCategory.Undefined);

            isExpired = expDate < today;
            isExpiringSoon = !isExpired && expDate <= today.AddDays(thresholdDays);
        }

        return new PantryItemDto
        {
            Id = item.Id,
            UserId = item.UserId,
            ProductId = item.ProductId,
            ProductName = product?.Name ?? string.Empty,
            Quantity = item.Quantity,
            Unit = item.Unit,
            ExpirationDate = item.ExpirationDate,
            ConsumedDate = item.ConsumedDate,
            State = item.State,
            PrivateNotes = item.PrivateNotes,
            IsExpired = isExpired,
            IsExpiringSoon = isExpiringSoon,
            ActiveWarnings = activeWarnings.Select(w => new PantryWarningDto
            {
                Id = w.Id,
                WarningType = w.WarningType,
                Message = w.Message,
                CreationTime = w.CreationTime
            }).ToList(),
            CreationTime = item.CreationTime,
            CreatorId = item.CreatorId,
            LastModificationTime = item.LastModificationTime,
            LastModifierId = item.LastModifierId
        };
    }

    private sealed class PantryItemProductRow
    {
        public PantryItem Item { get; init; } = null!;
        public Product Product { get; init; } = null!;
    }
}
