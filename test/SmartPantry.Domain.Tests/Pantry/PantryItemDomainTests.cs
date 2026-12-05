using System;
using Shouldly;
using Volo.Abp;
using Xunit;

namespace SmartPantry.Pantry;

public class PantryItemDomainTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();

    [Fact]
    public void Should_Create_PantryItem_With_Quantity_And_Unit()
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            DateTime.Today.AddDays(10),
            PantryItemState.Active,
            quantity: 2.5m,
            unit: " kg "
        );

        item.Quantity.ShouldBe(2.5m);
        item.Unit.ShouldBe("kg");
        item.State.ShouldBe(PantryItemState.Active);
    }

    [Fact]
    public void Should_Allow_Null_Quantity_And_Unit()
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            null,
            PantryItemState.Active,
            quantity: null,
            unit: null
        );

        item.Quantity.ShouldBeNull();
        item.Unit.ShouldBeNull();
        item.ExpirationDate.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    [InlineData(-1)]
    [InlineData(0.005)]
    public void Should_Reject_Zero_Or_NonPositive_Quantity(decimal invalidQuantity)
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new PantryItem(
                Guid.NewGuid(),
                _userId,
                _productId,
                quantity: invalidQuantity
            );
        });

        ex.Code.ShouldBe("SmartPantry:PantryItem:InvalidQuantity");

        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);
        var setterEx = Should.Throw<BusinessException>(() => item.SetQuantity(invalidQuantity));
        setterEx.Code.ShouldBe("SmartPantry:PantryItem:InvalidQuantity");
    }

    [Fact]
    public void Should_Allow_Minimum_Positive_Quantity()
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            quantity: PantryConsts.MinPositiveQuantityDecimal
        );

        item.Quantity.ShouldBe(0.01m);

        item.SetQuantity(0.01m);
        item.Quantity.ShouldBe(0.01m);
    }

    [Fact]
    public void Should_Reject_Unit_Exceeding_Max_Length()
    {
        var tooLongUnit = new string('a', PantryConsts.MaxUnitLength + 1);

        var ex = Should.Throw<BusinessException>(() =>
        {
            new PantryItem(
                Guid.NewGuid(),
                _userId,
                _productId,
                unit: tooLongUnit
            );
        });

        ex.Code.ShouldBe("SmartPantry:PantryItem:UnitTooLong");
    }

    [Fact]
    public void Should_Update_Quantity_And_Unit_Validly()
    {
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);

        item.SetQuantity(10m);
        item.SetUnit(" paquetes ");

        item.Quantity.ShouldBe(10m);
        item.Unit.ShouldBe("paquetes");

        item.SetQuantity(null);
        item.SetUnit(null);

        item.Quantity.ShouldBeNull();
        item.Unit.ShouldBeNull();
    }

    [Fact]
    public void Should_Transition_States_And_ConsumedDate_Correctly()
    {
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);
        item.State.ShouldBe(PantryItemState.Active);
        item.ConsumedDate.ShouldBeNull();

        var consumedDateWithTime = new DateTime(2026, 12, 4, 15, 30, 0);
        item.Consume(consumedDateWithTime);
        item.State.ShouldBe(PantryItemState.Consumed);
        item.ConsumedDate.ShouldBe(new DateTime(2026, 12, 4));

        item.Discard();
        item.State.ShouldBe(PantryItemState.Discarded);
        item.ConsumedDate.ShouldBeNull();

        item.Consume(new DateTime(2026, 12, 3));
        item.SetActive();
        item.State.ShouldBe(PantryItemState.Active);
        item.ConsumedDate.ShouldBeNull();
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(2101)]
    public void Should_Reject_Out_Of_Range_ConsumedDate(int invalidYear)
    {
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);
        var invalidDate = new DateTime(invalidYear, 6, 15);

        var ex = Should.Throw<BusinessException>(() => item.Consume(invalidDate));
        ex.Code.ShouldBe("SmartPantry:PantryItem:InvalidConsumedDate");
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(2101)]
    public void Should_Reject_Out_Of_Range_ExpirationDate(int invalidYear)
    {
        var invalidDate = new DateTime(invalidYear, 6, 15);

        var ctorEx = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), _userId, _productId, expirationDate: invalidDate));
        ctorEx.Code.ShouldBe("SmartPantry:PantryItem:InvalidExpirationDate");

        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);
        var setterEx = Should.Throw<BusinessException>(() => item.SetExpirationDate(invalidDate));
        setterEx.Code.ShouldBe("SmartPantry:PantryItem:InvalidExpirationDate");
    }

    [Fact]
    public void Should_Truncate_ExpirationDate_Time_To_Date()
    {
        var ctorDateWithTime = new DateTime(2026, 12, 20, 18, 45, 30);
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId, expirationDate: ctorDateWithTime);
        item.ExpirationDate.ShouldBe(new DateTime(2026, 12, 20));

        var updatedDateWithTime = new DateTime(2027, 1, 15, 9, 15, 0);
        item.SetExpirationDate(updatedDateWithTime);
        item.ExpirationDate.ShouldBe(new DateTime(2027, 1, 15));

        item.SetExpirationDate(null);
        item.ExpirationDate.ShouldBeNull();
    }

    [Fact]
    public void Should_Set_And_Trim_Valid_PrivateNotes()
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            privateNotes: "  Abrir primero  "
        );

        item.PrivateNotes.ShouldBe("Abrir primero");

        item.SetPrivateNotes("  Comprado en oferta  ");

        item.PrivateNotes.ShouldBe("Comprado en oferta");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Should_Normalize_Null_Empty_Or_Whitespace_PrivateNotes_To_Null(string? notes)
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            privateNotes: "Nota inicial"
        );

        item.SetPrivateNotes(notes);

        item.PrivateNotes.ShouldBeNull();

        var itemFromConstructor = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            privateNotes: notes
        );

        itemFromConstructor.PrivateNotes.ShouldBeNull();
    }

    [Fact]
    public void Should_Allow_PrivateNotes_With_Exact_Max_Length()
    {
        var maxNotes = new string('a', PantryConsts.MaxPrivateNotesLength);
        var paddedMaxNotes = $"  {maxNotes}  ";

        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            privateNotes: paddedMaxNotes
        );

        item.PrivateNotes.ShouldBe(maxNotes);
        item.PrivateNotes!.Length.ShouldBe(PantryConsts.MaxPrivateNotesLength);
    }

    [Fact]
    public void Should_Reject_PrivateNotes_Exceeding_Max_Length()
    {
        var tooLongNotes = new string('a', PantryConsts.MaxPrivateNotesLength + 1);

        var ctorEx = Should.Throw<BusinessException>(() =>
        {
            new PantryItem(
                Guid.NewGuid(),
                _userId,
                _productId,
                privateNotes: tooLongNotes
            );
        });

        ctorEx.Code.ShouldBe("SmartPantry:PantryItem:NotesTooLong");

        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);

        var setterEx = Should.Throw<BusinessException>(() => item.SetPrivateNotes(tooLongNotes));

        setterEx.Code.ShouldBe("SmartPantry:PantryItem:NotesTooLong");
        item.PrivateNotes.ShouldBeNull();
    }
}
