using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartPantry.Products;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;
using Volo.Abp.Guids;

namespace SmartPantry.Pantry;

public readonly record struct PantryExpirationEvaluation(
    bool IsExpired,
    bool IsExpiringSoon,
    string? WarningMessage);

public class PantryExpirationManager : DomainService
{
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly IRepository<PantryItemWarning, Guid> _warningRepository;
    private readonly IGuidGenerator _guidGenerator;
    private readonly ILogger<PantryExpirationManager> _logger;

    public PantryExpirationManager(
        IRepository<PantryItem, Guid> pantryItemRepository,
        IRepository<Product, Guid> productRepository,
        IRepository<PantryItemWarning, Guid> warningRepository,
        IGuidGenerator? guidGenerator = null,
        ILogger<PantryExpirationManager>? logger = null)
    {
        _pantryItemRepository = pantryItemRepository;
        _productRepository = productRepository;
        _warningRepository = warningRepository;
        _guidGenerator = guidGenerator ?? SimpleGuidGenerator.Instance;
        _logger = logger ?? NullLogger<PantryExpirationManager>.Instance;
    }

    public virtual DateTime GetArgentinaLocalDate()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
        }
        catch (TimeZoneNotFoundException)
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Argentina Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
        }
    }

    public virtual int GetThresholdDays(ItemCategory category)
    {
        return category switch
        {
            ItemCategory.Dairy or ItemCategory.MeatAndFish => 2,
            ItemCategory.Bakery or ItemCategory.FruitsAndVegetables => 3,
            ItemCategory.DryGoods or ItemCategory.CannedGoods => 7,
            _ => PantryWarningConsts.DefaultThresholdDays
        };
    }

    public virtual PantryExpirationEvaluation EvaluateExpiration(
        PantryItem item,
        ItemCategory category,
        DateTime today)
    {
        if (item.State != PantryItemState.Active || !item.ExpirationDate.HasValue)
        {
            return new PantryExpirationEvaluation(false, false, null);
        }

        var referenceDate = today.Date;
        var expDate = item.ExpirationDate.Value.Date;
        var threshold = GetThresholdDays(category);

        if (expDate < referenceDate)
        {
            var formattedDate = expDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            return new PantryExpirationEvaluation(true, false, $"Vencido el {formattedDate}");
        }

        if (expDate <= referenceDate.AddDays(threshold))
        {
            var formattedDate = expDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            return new PantryExpirationEvaluation(false, true, $"Próximo a vencer el {formattedDate}");
        }

        return new PantryExpirationEvaluation(false, false, null);
    }

    public virtual async Task<PantryExpirationEvaluation> SyncItemExpirationWarningAsync(
        PantryItem item,
        ItemCategory category,
        DateTime? referenceLocalDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = (referenceLocalDate ?? GetArgentinaLocalDate()).Date;
        var evaluation = EvaluateExpiration(item, category, today);

        var existingWarning = await _warningRepository.FindAsync(
            w => w.PantryItemId == item.Id && w.WarningType == PantryWarningConsts.ExpirationWarningType,
            cancellationToken: cancellationToken);

        if (evaluation.WarningMessage is not null)
        {
            if (existingWarning is not null)
            {
                if (!existingWarning.IsActive || existingWarning.Message != evaluation.WarningMessage)
                {
                    existingWarning.Reactivate(evaluation.WarningMessage);
                    await _warningRepository.UpdateAsync(existingWarning, autoSave: true, cancellationToken: cancellationToken);
                }
            }
            else
            {
                var newWarning = new PantryItemWarning(
                    _guidGenerator.Create(),
                    item.Id,
                    PantryWarningConsts.ExpirationWarningType,
                    evaluation.WarningMessage,
                    isActive: true);

                await _warningRepository.InsertAsync(newWarning, autoSave: true, cancellationToken: cancellationToken);
            }
        }
        else if (existingWarning is not null && existingWarning.IsActive)
        {
            existingWarning.Deactivate();
            await _warningRepository.UpdateAsync(existingWarning, autoSave: true, cancellationToken: cancellationToken);
        }

        return evaluation;
    }

    public virtual async Task<int> ProcessExpirationsAsync(
        DateTime? referenceLocalDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = (referenceLocalDate ?? GetArgentinaLocalDate()).Date;

        var activeExpirationWarnings = await _warningRepository.GetListAsync(
            w => w.WarningType == PantryWarningConsts.ExpirationWarningType && w.IsActive,
            cancellationToken: cancellationToken);

        var activeWarningItemIds = activeExpirationWarnings
            .Select(w => w.PantryItemId)
            .Distinct()
            .ToList();

        var items = activeWarningItemIds.Count > 0
            ? await _pantryItemRepository.GetListAsync(
                x => (x.State == PantryItemState.Active && x.ExpirationDate != null) ||
                     activeWarningItemIds.Contains(x.Id),
                cancellationToken: cancellationToken)
            : await _pantryItemRepository.GetListAsync(
                x => x.State == PantryItemState.Active && x.ExpirationDate != null,
                cancellationToken: cancellationToken);

        if (items.Count == 0)
        {
            return 0;
        }

        var productIds = items
            .Where(x => x.State == PantryItemState.Active && x.ExpirationDate.HasValue)
            .Select(x => x.ProductId)
            .Distinct()
            .ToList();

        var products = productIds.Count > 0
            ? await _productRepository.GetListAsync(
                x => productIds.Contains(x.Id),
                cancellationToken: cancellationToken)
            : new List<Product>();
        var productsDict = products.ToDictionary(p => p.Id);

        var itemIds = items.Select(x => x.Id).Distinct().ToList();
        var existingWarnings = await _warningRepository.GetListAsync(
            w => itemIds.Contains(w.PantryItemId) && w.WarningType == PantryWarningConsts.ExpirationWarningType,
            cancellationToken: cancellationToken);
        var warningsDict = existingWarnings.ToDictionary(w => w.PantryItemId);

        var warningsToInsert = new List<PantryItemWarning>();
        var warningsToUpdate = new List<PantryItemWarning>();
        var activeWarningsCount = 0;

        foreach (var item in items)
        {
            warningsDict.TryGetValue(item.Id, out var existingWarning);

            var category = ItemCategory.Undefined;
            if (item.State == PantryItemState.Active && item.ExpirationDate.HasValue)
            {
                if (productsDict.TryGetValue(item.ProductId, out var product))
                {
                    category = product.Category;
                }
                else
                {
                    _logger.LogWarning(
                        "Product {ProductId} was not found for PantryItem {PantryItemId}. Falling back to default expiration threshold.",
                        item.ProductId,
                        item.Id);
                }
            }

            var evaluation = EvaluateExpiration(item, category, today);

            if (evaluation.WarningMessage is not null)
            {
                if (existingWarning is not null)
                {
                    if (!existingWarning.IsActive || existingWarning.Message != evaluation.WarningMessage)
                    {
                        existingWarning.Reactivate(evaluation.WarningMessage);
                        warningsToUpdate.Add(existingWarning);
                    }
                }
                else
                {
                    warningsToInsert.Add(new PantryItemWarning(
                        _guidGenerator.Create(),
                        item.Id,
                        PantryWarningConsts.ExpirationWarningType,
                        evaluation.WarningMessage,
                        isActive: true));
                }

                activeWarningsCount++;
            }
            else if (existingWarning is not null && existingWarning.IsActive)
            {
                existingWarning.Deactivate();
                warningsToUpdate.Add(existingWarning);
            }
        }

        if (warningsToInsert.Count > 0)
        {
            await _warningRepository.InsertManyAsync(warningsToInsert, cancellationToken: cancellationToken);
        }

        if (warningsToUpdate.Count > 0)
        {
            await _warningRepository.UpdateManyAsync(warningsToUpdate, cancellationToken: cancellationToken);
        }

        return activeWarningsCount;
    }
}
