using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SmartPantry.Pantry;
using SmartPantry.Products;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;
using Volo.Abp.Guids;

namespace SmartPantry.Preferences;

public sealed record DietaryEvaluationResult(
    DietaryVerificationStatus Status,
    IReadOnlyList<string> MatchedTerms,
    string? WarningMessage = null);

public class DietaryWarningManager : DomainService
{
    public const string UnverifiableWarningMessage =
        "No verificable: faltan datos de ingredientes o alérgenos para contrastar con sus preferencias.";

    private const string MatchWarningPrefix =
        "Advertencia informativa: coincidencia detectada con sus preferencias: ";

    private static readonly IReadOnlyDictionary<string, string[]> AllergenEquivalences =
        BuildAllergenEquivalences();

    private readonly IRepository<PantryItemWarning, Guid> _warningRepository;
    private readonly IGuidGenerator _guidGenerator;

    public DietaryWarningManager(
        IRepository<PantryItemWarning, Guid> warningRepository,
        IGuidGenerator? guidGenerator = null)
    {
        _warningRepository = warningRepository;
        _guidGenerator = guidGenerator ?? SimpleGuidGenerator.Instance;
    }

    public virtual DietaryEvaluationResult Evaluate(
        string? ingredients,
        string? allergens,
        UserDietaryPreference? preference)
    {
        if (preference is null || !preference.ShowAlertsOnScreen)
        {
            return new DietaryEvaluationResult(
                DietaryVerificationStatus.NotConfigured,
                Array.Empty<string>());
        }

        var watchedTerms = preference.GetWatchedTermsList();
        if (watchedTerms.Count == 0)
        {
            return new DietaryEvaluationResult(
                DietaryVerificationStatus.NotConfigured,
                Array.Empty<string>());
        }

        var normalizedIngredients = NormalizeForComparison(ingredients);
        var normalizedAllergens = NormalizeForComparison(allergens);

        var matches = watchedTerms
            .Where(term => IsTermMatched(term, normalizedIngredients, normalizedAllergens))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (matches.Count > 0)
        {
            return new DietaryEvaluationResult(
                DietaryVerificationStatus.Warning,
                matches,
                BuildWarningMessage(matches));
        }

        // BR-002: Ausencia de ingredientes O alérgenos jamás equivale a ausencia de riesgo
        if (string.IsNullOrEmpty(normalizedIngredients) || string.IsNullOrEmpty(normalizedAllergens))
        {
            return new DietaryEvaluationResult(
                DietaryVerificationStatus.Unverifiable,
                Array.Empty<string>(),
                UnverifiableWarningMessage);
        }

        return new DietaryEvaluationResult(
            DietaryVerificationStatus.Compatible,
            Array.Empty<string>());
    }

    public virtual async Task<DietaryEvaluationResult> SyncItemDietaryWarningAsync(
        PantryItem item,
        Product product,
        UserDietaryPreference? preference,
        CancellationToken cancellationToken = default)
    {
        Check.NotNull(item, nameof(item));
        Check.NotNull(product, nameof(product));

        var evaluation = Evaluate(product.Ingredients, product.Allergens, preference);

        var existingWarning = await _warningRepository.FindAsync(
            w => w.PantryItemId == item.Id && w.WarningType == PreferenceConsts.DietaryPreferenceWarningType,
            cancellationToken: cancellationToken);

        await ApplyWarningStateAsync(item, existingWarning, evaluation, cancellationToken);

        return evaluation;
    }

    public virtual async Task<int> SyncItemsDietaryWarningsAsync(
        IReadOnlyCollection<PantryItem> items,
        IReadOnlyDictionary<Guid, Product> productsById,
        UserDietaryPreference? preference,
        CancellationToken cancellationToken = default)
    {
        Check.NotNull(items, nameof(items));
        Check.NotNull(productsById, nameof(productsById));

        if (items.Count == 0)
        {
            return 0;
        }

        var itemIds = items.Select(x => x.Id).Distinct().ToList();
        var existingWarnings = await _warningRepository.GetListAsync(
            w => itemIds.Contains(w.PantryItemId) && w.WarningType == PreferenceConsts.DietaryPreferenceWarningType,
            cancellationToken: cancellationToken);
        var warningsByItemId = existingWarnings.ToDictionary(w => w.PantryItemId);

        var activeWarningsCount = 0;

        foreach (var item in items)
        {
            productsById.TryGetValue(item.ProductId, out var product);
            warningsByItemId.TryGetValue(item.Id, out var existingWarning);

            var evaluation = Evaluate(product?.Ingredients, product?.Allergens, preference);
            var isActiveAfterSync = await ApplyWarningStateAsync(item, existingWarning, evaluation, cancellationToken);

            if (isActiveAfterSync)
            {
                activeWarningsCount++;
            }
        }

        return activeWarningsCount;
    }

    public static string NormalizeForComparison(string? value)
    {
        return DietaryTermNormalizer.NormalizeForComparison(value);
    }

    private async Task<bool> ApplyWarningStateAsync(
        PantryItem item,
        PantryItemWarning? existingWarning,
        DietaryEvaluationResult evaluation,
        CancellationToken cancellationToken)
    {
        var shouldHaveActiveWarning =
            item.State == PantryItemState.Active &&
            (evaluation.Status == DietaryVerificationStatus.Warning ||
             evaluation.Status == DietaryVerificationStatus.Unverifiable);

        if (!shouldHaveActiveWarning)
        {
            if (existingWarning is { IsActive: true })
            {
                existingWarning.Deactivate();
                await _warningRepository.UpdateAsync(existingWarning, cancellationToken: cancellationToken);
            }

            return false;
        }

        var message = evaluation.WarningMessage ?? UnverifiableWarningMessage;

        if (existingWarning is not null)
        {
            if (!existingWarning.IsActive || !string.Equals(existingWarning.Message, message, StringComparison.Ordinal))
            {
                existingWarning.Reactivate(message);
                await _warningRepository.UpdateAsync(existingWarning, cancellationToken: cancellationToken);
            }
        }
        else
        {
            var newWarning = new PantryItemWarning(
                _guidGenerator.Create(),
                item.Id,
                PreferenceConsts.DietaryPreferenceWarningType,
                message,
                isActive: true);

            await _warningRepository.InsertAsync(newWarning, cancellationToken: cancellationToken);
        }

        return true;
    }

    private static string BuildWarningMessage(IReadOnlyList<string> matches)
    {
        var rawMessage = MatchWarningPrefix + string.Join(", ", matches);
        if (rawMessage.Length <= PantryWarningConsts.MaxMessageLength)
        {
            return rawMessage;
        }

        return rawMessage[..(PantryWarningConsts.MaxMessageLength - 3)] + "...";
    }

    private static bool IsTermMatched(
        string term,
        string normalizedIngredients,
        string normalizedAllergens)
    {
        if ((!string.IsNullOrEmpty(normalizedAllergens) && normalizedAllergens.Contains(term, StringComparison.Ordinal)) ||
            (!string.IsNullOrEmpty(normalizedIngredients) && normalizedIngredients.Contains(term, StringComparison.Ordinal)))
        {
            return true;
        }

        if (!AllergenEquivalences.TryGetValue(term, out var equivalents))
        {
            return false;
        }

        foreach (var candidate in equivalents)
        {
            if (ContainsWholeTerm(normalizedAllergens, candidate) ||
                ContainsWholeTerm(normalizedIngredients, candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsWholeTerm(string text, string candidate)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var searchIndex = 0;
        while (searchIndex <= text.Length - candidate.Length)
        {
            var foundIndex = text.IndexOf(candidate, searchIndex, StringComparison.Ordinal);
            if (foundIndex < 0)
            {
                return false;
            }

            var hasLeftBoundary = foundIndex == 0 || !char.IsLetterOrDigit(text[foundIndex - 1]);
            var endIndex = foundIndex + candidate.Length;
            var hasRightBoundary = endIndex == text.Length || !char.IsLetterOrDigit(text[endIndex]);

            if (hasLeftBoundary && hasRightBoundary)
            {
                return true;
            }

            searchIndex = foundIndex + 1;
        }

        return false;
    }

    private static IReadOnlyDictionary<string, string[]> BuildAllergenEquivalences()
    {
        var map = new Dictionary<string, string[]>(StringComparer.Ordinal);

        RegisterEquivalenceGroup(
            map,
            triggers: ["lactosa", "lactose", "leche", "lacteo", "lacteos", "milk", "dairy", "en:milk"],
            candidates: ["en:milk", "milk", "leche", "lactosa", "lactose", "lacteo", "lacteos", "dairy", "suero de leche", "whey", "caseina", "casein"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["mani", "cacahuete", "cacahuetes", "cacahuate", "cacahuates", "peanut", "peanuts", "en:peanuts"],
            candidates: ["en:peanuts", "peanuts", "peanut", "mani", "cacahuete", "cacahuetes", "cacahuate", "cacahuates"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["gluten", "en:gluten"],
            candidates: ["en:gluten", "gluten", "tacc", "trigo", "wheat", "cebada", "barley", "centeno", "rye", "espelta", "spelt"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["tacc"],
            candidates: ["en:gluten", "gluten", "tacc", "trigo", "wheat", "avena", "oats", "oat", "cebada", "barley", "centeno", "rye", "espelta", "spelt"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["trigo", "wheat"],
            candidates: ["en:gluten", "gluten", "trigo", "wheat"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["soja", "soya", "soy", "soybean", "soybeans", "en:soybeans"],
            candidates: ["en:soybeans", "soybeans", "soybean", "soy", "soja", "soya"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["huevo", "huevos", "egg", "eggs", "en:eggs"],
            candidates: ["en:eggs", "eggs", "egg", "huevo", "huevos", "ovoalbumina", "albumina"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["frutos secos", "fruto seco", "nueces", "nuez", "almendra", "almendras", "avellana", "avellanas", "nuts", "tree nuts", "en:nuts"],
            candidates: ["en:nuts", "nuts", "tree nuts", "nut", "frutos secos", "fruto seco", "nuez", "nueces", "almendra", "almendras", "almond", "almonds", "avellana", "avellanas", "hazelnut", "hazelnuts", "pistacho", "pistachos", "pistachio", "pistachios", "castana", "castanas", "cashew", "cashews", "walnut", "walnuts", "pecan", "pecans"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["pescado", "pescados", "fish", "en:fish"],
            candidates: ["en:fish", "fish", "pescado", "pescados"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["marisco", "mariscos", "crustaceo", "crustaceos", "molusco", "moluscos", "shellfish", "crustaceans", "molluscs", "en:crustaceans", "en:molluscs"],
            candidates: ["en:crustaceans", "en:molluscs", "crustaceans", "crustacean", "molluscs", "mollusc", "mollusks", "mollusk", "shellfish", "marisco", "mariscos", "crustaceo", "crustaceos", "molusco", "moluscos", "camaron", "camarones", "shrimp", "langostino", "langostinos", "prawn", "prawns", "cangrejo", "crab", "mejillon", "mejillones", "calamar", "squid"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["sesamo", "ajonjoli", "sesame", "sesame seeds", "en:sesame-seeds"],
            candidates: ["en:sesame-seeds", "sesame-seeds", "sesame seeds", "sesame", "sesamo", "ajonjoli"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["mostaza", "mustard", "en:mustard"],
            candidates: ["en:mustard", "mustard", "mostaza"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["apio", "celery", "en:celery"],
            candidates: ["en:celery", "celery", "apio"]);

        RegisterEquivalenceGroup(
            map,
            triggers: ["sulfito", "sulfitos", "dioxido de azufre", "sulphite", "sulphites", "sulfite", "sulfites", "en:sulphur-dioxide-and-sulphites"],
            candidates: ["en:sulphur-dioxide-and-sulphites", "sulphur-dioxide-and-sulphites", "sulfur dioxide", "sulphur dioxide", "dioxido de azufre", "sulfito", "sulfitos", "sulfite", "sulfites", "sulphite", "sulphites"]);

        return map;
    }

    private static void RegisterEquivalenceGroup(
        Dictionary<string, string[]> map,
        string[] triggers,
        string[] candidates)
    {
        foreach (var trigger in triggers)
        {
            map[trigger] = candidates;
        }
    }
}
