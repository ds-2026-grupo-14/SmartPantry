using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shouldly;
using SmartPantry.Pantry;
using Volo.Abp;
using Xunit;

namespace SmartPantry;

public class AuditRegressionDomainTests
{
    [Theory]
    [InlineData("es", 999)]
    [InlineData("en", 999)]
    [InlineData("es", -1)]
    [InlineData("en", 42)]
    public void PantryItem_Should_Reject_Undefined_State_Enum_Invariantly_Across_Cultures(string cultureName, int rawState)
    {
        var prevCulture = CultureInfo.CurrentCulture;
        var prevUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            var ex = Should.Throw<BusinessException>(() =>
                new PantryItem(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    state: (PantryItemState)rawState));

            ex.Code.ShouldBe(SmartPantryDomainErrorCodes.InvalidPantryItemState);
        }
        finally
        {
            CultureInfo.CurrentCulture = prevCulture;
            CultureInfo.CurrentUICulture = prevUiCulture;
        }
    }

    [Fact]
    public void PantryItem_UpdateDetails_Should_Be_Atomic_And_Not_Partially_Mutate_On_Validation_Failure()
    {
        var originalDate = new DateTime(2027, 5, 10);
        var item = new PantryItem(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            expirationDate: originalDate,
            quantity: 3.5m,
            unit: "Kg",
            privateNotes: "Nota original");

        // 1. Invalid expiration date after valid quantity & unit -> must NOT mutate Quantity or Unit
        Should.Throw<BusinessException>(() =>
            item.UpdateDetails(
                quantity: 99m,
                unit: "litros",
                expirationDate: new DateTime(1850, 1, 1),
                privateNotes: "Nueva nota"));

        item.Quantity.ShouldBe(3.5m);
        item.Unit.ShouldBe("Kg");
        item.ExpirationDate.ShouldBe(originalDate);
        item.PrivateNotes.ShouldBe("Nota original");

        // 2. Invalid privateNotes length after valid quantity, unit, date -> must NOT mutate any property
        Should.Throw<BusinessException>(() =>
            item.UpdateDetails(
                quantity: 12m,
                unit: "g",
                expirationDate: new DateTime(2028, 1, 1),
                privateNotes: new string('N', PantryConsts.MaxPrivateNotesLength + 1)));

        item.Quantity.ShouldBe(3.5m);
        item.Unit.ShouldBe("Kg");
        item.ExpirationDate.ShouldBe(originalDate);
        item.PrivateNotes.ShouldBe("Nota original");

        // 3. Invalid unit length -> must NOT mutate Quantity
        Should.Throw<BusinessException>(() =>
            item.UpdateDetails(
                quantity: 42m,
                unit: new string('U', PantryConsts.MaxUnitLength + 1),
                expirationDate: new DateTime(2028, 2, 2),
                privateNotes: "Valida"));

        item.Quantity.ShouldBe(3.5m);
        item.Unit.ShouldBe("Kg");
        item.ExpirationDate.ShouldBe(originalDate);
        item.PrivateNotes.ShouldBe("Nota original");

        // 4. Valid atomic update mutates all 4 properties together
        var newDate = new DateTime(2028, 6, 15);
        item.UpdateDetails(
            quantity: 5.25m,
            unit: "  ml  ",
            expirationDate: newDate,
            privateNotes: "  Guardar en heladera  ");

        item.Quantity.ShouldBe(5.25m);
        item.Unit.ShouldBe("ml");
        item.ExpirationDate.ShouldBe(newDate);
        item.PrivateNotes.ShouldBe("Guardar en heladera");

        // 5. Overflowing MaxQuantityDecimal produces distinct message (not "must be > 0")
        var maxEx = Should.Throw<BusinessException>(() =>
            item.UpdateDetails(
                quantity: PantryConsts.MaxQuantityDecimal + 1m,
                unit: "ml",
                expirationDate: newDate,
                privateNotes: null));
        maxEx.Code.ShouldBe("SmartPantry:PantryItem:InvalidQuantity");
        maxEx.Message.ShouldContain(PantryConsts.MaxQuantityDecimal.ToString());
    }

    [Fact]
    public void Localization_Resources_Should_Contain_All_New_Audit_Keys_With_NonEmpty_Values_In_Es_And_En()
    {
        var esTexts = LoadLocalizationTexts("es.json");
        var enTexts = LoadLocalizationTexts("en.json");

        var newAuditKeys = new[]
        {
            SmartPantryDomainErrorCodes.ProductInUseByPantry,
            SmartPantryDomainErrorCodes.InvalidPantryItemState,
            "Pantry:Validation:QuantityMax",
            "Pantry:DeleteError",
            "Metrics:RangePresetsAriaLabel",
        };

        foreach (var key in newAuditKeys)
        {
            esTexts.ShouldContainKey(key);
            esTexts[key].ShouldNotBeNullOrWhiteSpace();
            enTexts.ShouldContainKey(key);
            enTexts[key].ShouldNotBeNullOrWhiteSpace();
        }
    }

    private static Dictionary<string, string> LoadLocalizationTexts(string fileName)
    {
        var assembly = typeof(SmartPantryDomainSharedModule).Assembly;
        var resourceSuffix = $".Localization.SmartPantry.{fileName}";
        var resourceName = assembly
            .GetManifestResourceNames()
            .Single(name => name.EndsWith(resourceSuffix, StringComparison.Ordinal));

        using Stream stream = assembly.GetManifestResourceStream(resourceName)!;
        using var document = JsonDocument.Parse(stream);
        var textsProperty = document.RootElement
            .EnumerateObject()
            .Single(p => string.Equals(p.Name, "texts", StringComparison.OrdinalIgnoreCase));
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in textsProperty.Value.EnumerateObject())
        {
            texts.Add(entry.Name, entry.Value.GetString() ?? string.Empty);
        }

        return texts;
    }
}
