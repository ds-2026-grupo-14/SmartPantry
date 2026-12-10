using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;
using SmartPantry.Pantry;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Volo.Abp.Users;

namespace SmartPantry.Preferences;

[Authorize]
public class DietaryPreferenceAppService : SmartPantryAppService, IDietaryPreferenceAppService
{
    private readonly IRepository<UserDietaryPreference, Guid> _preferenceRepository;
    private readonly IRepository<PantryItem, Guid> _pantryItemRepository;
    private readonly IRepository<Product, Guid> _productRepository;
    private readonly DietaryWarningManager _dietaryWarningManager;

    public DietaryPreferenceAppService(
        IRepository<UserDietaryPreference, Guid> preferenceRepository,
        IRepository<PantryItem, Guid> pantryItemRepository,
        IRepository<Product, Guid> productRepository,
        DietaryWarningManager dietaryWarningManager)
    {
        _preferenceRepository = preferenceRepository;
        _pantryItemRepository = pantryItemRepository;
        _productRepository = productRepository;
        _dietaryWarningManager = dietaryWarningManager;
    }

    public async Task<DietaryPreferenceDto> GetMyPreferencesAsync()
    {
        var currentUserId = GetAuthenticatedUserId();
        var entity = await _preferenceRepository.FindAsync(x => x.UserId == currentUserId);

        if (entity is null)
        {
            return new DietaryPreferenceDto
            {
                UserId = currentUserId,
                WatchedTerms = new List<string>(),
                ShowAlertsOnScreen = true,
                LastModificationTime = null
            };
        }

        return MapToDto(entity);
    }

    public async Task<DietaryPreferenceDto> UpdateMyPreferencesAsync(UpdateDietaryPreferenceDto input)
    {
        var currentUserId = GetAuthenticatedUserId();
        var entity = await _preferenceRepository.FindAsync(x => x.UserId == currentUserId);

        if (entity is null)
        {
            entity = new UserDietaryPreference(
                GuidGenerator.Create(),
                currentUserId,
                input.WatchedTerms,
                input.ShowAlertsOnScreen);

            try
            {
                using (var insertUow = UnitOfWorkManager.Begin(new AbpUnitOfWorkOptions(), requiresNew: true))
                {
                    await _preferenceRepository.InsertAsync(entity, autoSave: true);
                    await insertUow.CompleteAsync();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var concurrentEntity = await _preferenceRepository.FindAsync(x => x.UserId == currentUserId);
                if (concurrentEntity is null)
                {
                    throw;
                }

                concurrentEntity.SetWatchedTerms(input.WatchedTerms);
                concurrentEntity.SetShowAlertsOnScreen(input.ShowAlertsOnScreen);
                await _preferenceRepository.UpdateAsync(concurrentEntity, autoSave: true);
                entity = concurrentEntity;
            }
        }
        else
        {
            entity.SetWatchedTerms(input.WatchedTerms);
            entity.SetShowAlertsOnScreen(input.ShowAlertsOnScreen);
            await _preferenceRepository.UpdateAsync(entity, autoSave: true);
        }

        // BR-010: Recalcular de forma idempotente las advertencias "DietaryPreference" de la despensa del usuario
        var userItems = await _pantryItemRepository.GetListAsync(x => x.UserId == currentUserId);
        if (userItems.Count > 0)
        {
            var productIds = userItems.Select(x => x.ProductId).Distinct().ToList();
            var products = await _productRepository.GetListAsync(x => productIds.Contains(x.Id));
            var productsById = products.ToDictionary(p => p.Id);

            await _dietaryWarningManager.SyncItemsDietaryWarningsAsync(userItems, productsById, entity);
        }

        return MapToDto(entity);
    }

    public async Task<DietaryEvaluationDto> EvaluateProductAsync(EvaluateProductDietaryDto input)
    {
        var currentUserId = GetAuthenticatedUserId();
        var preference = await _preferenceRepository.FindAsync(x => x.UserId == currentUserId);

        return BuildEvaluationDto(
            _dietaryWarningManager.Evaluate(input.Ingredients, input.Allergens, preference));
    }

    private DietaryEvaluationDto BuildEvaluationDto(DietaryEvaluationResult result)
    {
        return BuildEvaluationDto(result, L);
    }

    public static DietaryEvaluationDto BuildEvaluationDto(
        DietaryEvaluationResult result,
        IStringLocalizer localizer)
    {
        Check.NotNull(result, nameof(result));
        Check.NotNull(localizer, nameof(localizer));

        var message = result.Status switch
        {
            DietaryVerificationStatus.Warning =>
                localizer["DietaryAlert:Evaluation:WarningMessage", string.Join(", ", result.MatchedTerms)].Value,
            DietaryVerificationStatus.Unverifiable =>
                localizer["DietaryAlert:Evaluation:UnverifiableMessage"].Value,
            DietaryVerificationStatus.Compatible =>
                localizer["DietaryAlert:Evaluation:CompatibleMessage"].Value,
            _ => null
        };

        return new DietaryEvaluationDto
        {
            VerificationStatus = result.Status,
            MatchedTerms = result.MatchedTerms.ToList(),
            InformationalMessage = message
        };
    }

    private Guid GetAuthenticatedUserId()
    {
        if (!CurrentUser.IsAuthenticated || !CurrentUser.Id.HasValue)
        {
            throw new AbpAuthorizationException();
        }

        return CurrentUser.GetId();
    }

    private static DietaryPreferenceDto MapToDto(UserDietaryPreference entity) => new()
    {
        UserId = entity.UserId,
        WatchedTerms = entity.GetWatchedTermsList().ToList(),
        ShowAlertsOnScreen = entity.ShowAlertsOnScreen,
        LastModificationTime = entity.LastModificationTime
    };
}
