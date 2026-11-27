using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Users;
using Volo.Abp.Validation;

namespace SmartPantry.Pantry;

[Authorize]
public class PantryAppService : SmartPantryAppService, IPantryAppService
{
    private static readonly Dictionary<string, string> AllowedSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(PantryItem.CreationTime)] = nameof(PantryItem.CreationTime),
        [nameof(PantryItem.ExpirationDate)] = nameof(PantryItem.ExpirationDate),
        [nameof(PantryItem.Quantity)] = nameof(PantryItem.Quantity),
        [nameof(PantryItem.State)] = nameof(PantryItem.State),
        [nameof(PantryItem.LastModificationTime)] = nameof(PantryItem.LastModificationTime)
    };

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
        var sorting = NormalizeAndValidateSorting(input.Sorting);
        var currentUserId = CurrentUser.GetId();
        var queryable = await _pantryItemRepository.GetQueryableAsync();
        var userQuery = queryable.Where(x => x.UserId == currentUserId);

        var totalCount = await AsyncExecuter.CountAsync(userQuery);

        var pagedQuery = userQuery
            .OrderBy(sorting)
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
        var warningsByItemId = activeWarnings
            .GroupBy(w => w.PantryItemId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(w => new PantryWarningDto
                {
                    WarningType = w.WarningType,
                    Message = w.Message
                }).ToList());

        var today = _expirationManager.GetArgentinaLocalDate();

        var dtos = items.Select(item =>
        {
            productDict.TryGetValue(item.ProductId, out var product);
            var evaluation = _expirationManager.EvaluateExpiration(
                item,
                product?.Category ?? ItemCategory.Undefined,
                today);
            var itemWarnings = warningsByItemId.TryGetValue(item.Id, out var list)
                ? list
                : new List<PantryWarningDto>();

            return BuildDto(item, product, evaluation, itemWarnings);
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
            input.ExpirationDate,
            PantryItemState.Active,
            input.Quantity,
            input.Unit,
            input.PrivateNotes
        );

        await _pantryItemRepository.InsertAsync(item, autoSave: true);
        await _expirationManager.SyncItemExpirationWarningAsync(item, product.Category);

        return await MapToDtoAsync(item, product);
    }

    public async Task<PantryItemDto> UpdateAsync(Guid id, UpdatePantryItemDto input)
    {
        var item = await GetOwnedItemAsync(id);
        if (item.State != PantryItemState.Active)
        {
            throw new BusinessException(SmartPantryDomainErrorCodes.PantryItemNotActive);
        }

        item.SetQuantity(input.Quantity);
        item.SetUnit(input.Unit);
        item.SetExpirationDate(input.ExpirationDate);
        item.SetPrivateNotes(input.PrivateNotes);

        await _pantryItemRepository.UpdateAsync(item, autoSave: true);

        var product = await _productRepository.FindAsync(item.ProductId);
        await _expirationManager.SyncItemExpirationWarningAsync(
            item,
            product?.Category ?? ItemCategory.Undefined);

        return await MapToDtoAsync(item, product);
    }

    public async Task<PantryItemDto> ConsumeAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        item.Consume();

        await _pantryItemRepository.UpdateAsync(item, autoSave: true);

        var product = await _productRepository.FindAsync(item.ProductId);
        await _expirationManager.SyncItemExpirationWarningAsync(
            item,
            product?.Category ?? ItemCategory.Undefined);

        return await MapToDtoAsync(item, product);
    }

    public async Task DeleteAsync(Guid id)
    {
        var item = await GetOwnedItemAsync(id);
        await _pantryItemRepository.DeleteAsync(item, autoSave: true);
    }

    private string NormalizeAndValidateSorting(string? sorting)
    {
        if (string.IsNullOrWhiteSpace(sorting))
        {
            return $"{nameof(PantryItem.CreationTime)} desc";
        }

        var rawClauses = sorting.Split(',');
        var normalizedClauses = new List<string>(rawClauses.Length);

        foreach (var rawClause in rawClauses)
        {
            var trimmed = rawClause.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                throw CreateInvalidSortingException();
            }

            var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length is < 1 or > 2)
            {
                throw CreateInvalidSortingException();
            }

            if (!AllowedSortFields.TryGetValue(tokens[0], out var canonicalField))
            {
                throw CreateInvalidSortingException();
            }

            if (tokens.Length == 1)
            {
                normalizedClauses.Add(canonicalField);
            }
            else
            {
                var direction = tokens[1].ToLowerInvariant();
                if (direction is not ("asc" or "desc"))
                {
                    throw CreateInvalidSortingException();
                }

                normalizedClauses.Add($"{canonicalField} {direction}");
            }
        }

        return string.Join(", ", normalizedClauses);
    }

    private AbpValidationException CreateInvalidSortingException()
    {
        var message = L["Pantry:Validation:InvalidSorting"].Value;
        return new AbpValidationException(
            message,
            new List<ValidationResult>
            {
                new(message, new[] { nameof(PagedAndSortedResultRequestDto.Sorting) })
            });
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

    private async Task<PantryItemDto> MapToDtoAsync(PantryItem item, Product? product = null)
    {
        product ??= await _productRepository.FindAsync(item.ProductId);

        var activeWarnings = await _warningRepository.GetListAsync(
            w => w.PantryItemId == item.Id && w.IsActive);

        var warningDtos = activeWarnings
            .Select(w => new PantryWarningDto
            {
                WarningType = w.WarningType,
                Message = w.Message
            })
            .ToList();

        var today = _expirationManager.GetArgentinaLocalDate();
        var evaluation = _expirationManager.EvaluateExpiration(
            item,
            product?.Category ?? ItemCategory.Undefined,
            today);

        return BuildDto(item, product, evaluation, warningDtos);
    }

    private static PantryItemDto BuildDto(
        PantryItem item,
        Product? product,
        PantryExpirationEvaluation evaluation,
        List<PantryWarningDto> activeWarnings)
    {
        return new PantryItemDto
        {
            Id = item.Id,
            UserId = item.UserId,
            ProductId = item.ProductId,
            ProductName = product?.Name ?? string.Empty,
            Quantity = item.Quantity,
            Unit = item.Unit,
            ExpirationDate = item.ExpirationDate,
            State = item.State,
            PrivateNotes = item.PrivateNotes,
            IsExpired = evaluation.IsExpired,
            IsExpiringSoon = evaluation.IsExpiringSoon,
            ActiveWarnings = activeWarnings,
            CreationTime = item.CreationTime,
            CreatorId = item.CreatorId,
            LastModificationTime = item.LastModificationTime,
            LastModifierId = item.LastModifierId
        };
    }
}
