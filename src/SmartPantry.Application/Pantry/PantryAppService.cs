using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using SmartPantry.Products;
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
    private readonly PantryExpirationManager _expirationManager;

    public PantryAppService(
        IRepository<PantryItem, Guid> pantryItemRepository,
        IRepository<Product, Guid> productRepository,
        IRepository<PantryItemWarning, Guid> warningRepository,
        PantryExpirationManager expirationManager)
    {
        _pantryItemRepository = pantryItemRepository;
        _productRepository = productRepository;
        _warningRepository = warningRepository;
        _expirationManager = expirationManager;
    }

    public async Task<PantryItemDto> GetAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        return await MapToDtoAsync(item);
    }

    public async Task<PagedResultDto<PantryItemDto>> GetListAsync(PagedAndSortedResultRequestDto input)
    {
        var currentUserId = CurrentUser.GetId();
        var queryable = await _pantryItemRepository.GetQueryableAsync();
        var userQuery = queryable.Where(x => x.UserId == currentUserId);

        var totalCount = await AsyncExecuter.CountAsync(userQuery);

        var pagedQuery = userQuery
            .OrderBy(input.Sorting.IsNullOrWhiteSpace() ? "CreationTime desc" : input.Sorting)
            .Skip(input.SkipCount)
            .Take(input.MaxResultCount);

        var items = await AsyncExecuter.ToListAsync(pagedQuery);
        if (items.Count == 0)
        {
            return new PagedResultDto<PantryItemDto>(totalCount, new List<PantryItemDto>());
        }

        var productIds = items.Select(x => x.ProductId).Distinct().ToList();
        var products = await _productRepository.GetListAsync(x => productIds.Contains(x.Id));
        var productDict = products.ToDictionary(p => p.Id);

        var itemIds = items.Select(x => x.Id).Distinct().ToList();
        var activeWarnings = await _warningRepository.GetListAsync(
            w => itemIds.Contains(w.PantryItemId) && w.IsActive);
        var warningsDict = activeWarnings
            .GroupBy(w => w.PantryItemId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<PantryItemWarning>)g.OrderBy(w => w.CreationTime).ToList());

        var today = _expirationManager.GetArgentinaLocalDate();

        var dtos = items.Select(item =>
        {
            productDict.TryGetValue(item.ProductId, out var product);
            warningsDict.TryGetValue(item.Id, out var itemWarnings);

            return BuildPantryItemDto(
                item,
                product,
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

        return await MapToDtoAsync(item, product);
    }

    public async Task<PantryItemDto> UpdateAsync(Guid id, UpdatePantryItemDto input)
    {
        var item = await GetOwnedItemAsync(id);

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

    public async Task<PantryItemDto> ConsumeAsync(Guid id, ConsumePantryItemDto input)
    {
        var item = await GetOwnedItemAsync(id);
        item.Consume(input.ConsumedDate?.Date);

        await _pantryItemRepository.UpdateAsync(item, autoSave: true);

        var product = await _productRepository.FindAsync(item.ProductId);
        await _expirationManager.SyncItemExpirationWarningAsync(
            item,
            product?.Category ?? ItemCategory.Undefined,
            autoSave: true);

        return await MapToDtoAsync(item, product);
    }

    public async Task DeleteAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        await _pantryItemRepository.DeleteAsync(item, autoSave: true);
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
}
