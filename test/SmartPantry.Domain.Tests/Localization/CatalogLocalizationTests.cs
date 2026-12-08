using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shouldly;
using SmartPantry.Products;
using Xunit;

namespace SmartPantry.Localization;

public class CatalogLocalizationTests
{
    private static readonly string[] RequiredCatalogKeys =
    [
        "Home:GoToCatalog",
        "Menu:Catalog",
        "Catalog:Title",
        "Catalog:Subtitle",
        "Catalog:TabBarcode",
        "Catalog:TabTextSearch",
        "Catalog:BarcodePlaceholder",
        "Catalog:TextSearchPlaceholder",
        "Catalog:SearchButton",
        "Catalog:Loading",
        "Catalog:EmptyResults",
        "Catalog:NotFound",
        "Catalog:RateLimitExceeded",
        "Catalog:ServiceUnavailable",
        "Catalog:NetworkError",
        "Catalog:Retry",
        "Catalog:NotSpecified",
        "Catalog:MedicalDisclaimer",
        "Catalog:ViewDetail",
        "Catalog:SaveToCatalog",
        "Catalog:AlreadySaved",
        "Catalog:SavedSuccess",
        "Catalog:SaveError",
        "Catalog:SelectCategory",
        "Catalog:Close",
        "Catalog:Barcode",
        "Catalog:NoImageAvailable",
        "Catalog:Brand",
        "Catalog:Quantity",
        "Catalog:ExternalCategories",
        "Catalog:Ingredients",
        "Catalog:Allergens",
        "Catalog:NutriScore",
        "Catalog:NovaGroup",
        "Catalog:Validation:BarcodeRequired",
        "Catalog:Validation:BarcodeFormat",
        "Catalog:Validation:QueryRequired",
        "Catalog:Validation:QueryMinLength",
        "Catalog:Validation:QueryMaxLength",
        "Catalog:Validation:CategoryRequired",
        "Catalog:DietaryStatus:Compatible",
        "Catalog:DietaryStatus:Warning",
        "Catalog:DietaryStatus:Unverifiable",
        "Catalog:DietaryStatus:NotConfigured",
        "Catalog:ProductName",
        "Catalog:ProductNamePlaceholder",
        "Catalog:Validation:ProductNameRequired",
        "Catalog:Validation:ProductNameMaxLength",
        "Footer:About",
        "Footer:Privacy",
        "Footer:Contact",
        "Pantry:Warning:ExpiredOn",
        "Pantry:Warning:ExpiringSoonOn",
        "Pantry:Warning:DietaryMatch",
        "Pantry:Warning:DietaryUnverifiable",
    ];

    private static readonly string[] ForbiddenClinicalTerms =
    [
        "Seguro para celíacos",
        "Apto consumo médico",
        "Prohibido ingerir",
        "Safe for celiacs",
        "Medically safe",
        "Forbidden to ingest",
    ];

    [Fact]
    public void Should_Define_All_Catalog_Localization_Keys_In_Spanish_And_English()
    {
        var esTexts = LoadLocalizationTexts("es.json");
        var enTexts = LoadLocalizationTexts("en.json");

        foreach (var key in RequiredCatalogKeys)
        {
            esTexts.ShouldContainKey(key);
            esTexts[key].ShouldNotBeNullOrWhiteSpace();

            enTexts.ShouldContainKey(key);
            enTexts[key].ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Should_Define_All_ItemCategory_Enum_Keys_In_Spanish_And_English()
    {
        var esTexts = LoadLocalizationTexts("es.json");
        var enTexts = LoadLocalizationTexts("en.json");

        foreach (var category in Enum.GetValues<ItemCategory>())
        {
            var key = $"Enum:ItemCategory.{(int)category}";
            esTexts.ShouldContainKey(key);
            esTexts[key].ShouldNotBeNullOrWhiteSpace();

            enTexts.ShouldContainKey(key);
            enTexts[key].ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Should_Comply_With_RF09_NotSpecified_Labels()
    {
        var esTexts = LoadLocalizationTexts("es.json");
        var enTexts = LoadLocalizationTexts("en.json");

        esTexts["Catalog:NotSpecified"].ShouldBe("No especificado");
        enTexts["Catalog:NotSpecified"].ShouldBe("Not specified");
    }

    [Fact]
    public void Should_Comply_With_BR001_Ethical_MedicalDisclaimer_And_ODbL_Attribution()
    {
        var esDisclaimer = LoadLocalizationTexts("es.json")["Catalog:MedicalDisclaimer"];
        var enDisclaimer = LoadLocalizationTexts("en.json")["Catalog:MedicalDisclaimer"];

        foreach (var disclaimer in new[] { esDisclaimer, enDisclaimer })
        {
            disclaimer.ShouldContain("Open Food Facts", Case.Insensitive);
            disclaimer.ShouldContain("ODbL", Case.Insensitive);

            foreach (var forbiddenTerm in ForbiddenClinicalTerms)
            {
                disclaimer.ShouldNotContain(forbiddenTerm, Case.Insensitive);
            }
        }
    }

    private static Dictionary<string, string> LoadLocalizationTexts(string fileName)
    {
        var assembly = typeof(SmartPantryDomainSharedModule).Assembly;
        var resourceSuffix = $".Localization.SmartPantry.{fileName}";
        var resourceName = assembly
            .GetManifestResourceNames()
            .SingleOrDefault(name => name.EndsWith(resourceSuffix, StringComparison.Ordinal));

        resourceName.ShouldNotBeNull($"Embedded localization resource ending in '{resourceSuffix}' was not found.");

        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        stream.ShouldNotBeNull();

        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
        });

        var textsProperty = document.RootElement
            .EnumerateObject()
            .SingleOrDefault(prop => string.Equals(prop.Name, "texts", StringComparison.OrdinalIgnoreCase));

        textsProperty.Value.ValueKind.ShouldBe(JsonValueKind.Object);

        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in textsProperty.Value.EnumerateObject())
        {
            texts.Add(entry.Name, entry.Value.GetString() ?? string.Empty);
        }

        return texts;
    }
}
