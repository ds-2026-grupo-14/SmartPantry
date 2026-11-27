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

    [Fact]
    public void Should_Reject_Negative_Quantity()
    {
        var ex = Should.Throw<BusinessException>(() =>
        {
            new PantryItem(
                Guid.NewGuid(),
                _userId,
                _productId,
                quantity: -1m
            );
        });

        ex.Code.ShouldBe("SmartPantry:PantryItem:NegativeQuantity");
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
    public void Should_Reject_Invalid_UserId_And_ProductId()
    {
        var userEx = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), Guid.Empty, _productId));
        userEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidUserId);

        var productEx = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), _userId, Guid.Empty));
        productEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidProductId);
    }

    [Fact]
    public void Should_Reject_Invalid_State_In_Constructor()
    {
        var ex = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), _userId, _productId, state: (PantryItemState)999));

        ex.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidState);
    }

    [Fact]
    public void Should_Reject_Quantity_Exceeding_Max()
    {
        var ex = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), _userId, _productId, quantity: PantryConsts.MaxQuantity + 0.01m));

        ex.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemQuantityTooLarge);
    }

    [Fact]
    public void Should_Allow_Boundary_Quantities()
    {
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId, quantity: 0m);
        item.Quantity.ShouldBe(0m);

        item.SetQuantity(PantryConsts.MaxQuantity);
        item.Quantity.ShouldBe(PantryConsts.MaxQuantity);
    }

    [Fact]
    public void Should_Normalize_And_Validate_ExpirationDate()
    {
        var utcDateTime = new DateTime(2026, 11, 15, 22, 30, 0, DateTimeKind.Utc);
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId, expirationDate: utcDateTime);

        item.ExpirationDate.ShouldBe(new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Unspecified));
        item.ExpirationDate!.Value.Kind.ShouldBe(DateTimeKind.Unspecified);

        var tooOldEx = Should.Throw<BusinessException>(() =>
            item.SetExpirationDate(new DateTime(1899, 12, 31)));
        tooOldEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidExpirationDate);

        var tooFarEx = Should.Throw<BusinessException>(() =>
            new PantryItem(Guid.NewGuid(), _userId, _productId, expirationDate: new DateTime(2101, 1, 1)));
        tooFarEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidExpirationDate);
    }

    [Fact]
    public void Should_Normalize_And_Validate_PrivateNotes()
    {
        var item = new PantryItem(
            Guid.NewGuid(),
            _userId,
            _productId,
            privateNotes: "  Comprar más la semana próxima  ");

        item.PrivateNotes.ShouldBe("Comprar más la semana próxima");

        item.SetPrivateNotes("   ");
        item.PrivateNotes.ShouldBeNull();

        var maxNotes = new string('n', PantryConsts.MaxPrivateNotesLength);
        item.SetPrivateNotes(maxNotes);
        item.PrivateNotes.ShouldBe(maxNotes);

        var tooLongEx = Should.Throw<BusinessException>(() =>
            item.SetPrivateNotes(new string('n', PantryConsts.MaxPrivateNotesLength + 1)));
        tooLongEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemNotesTooLong);
    }

    [Fact]
    public void Should_Enforce_Valid_State_Transitions_And_Idempotency()
    {
        var item = new PantryItem(Guid.NewGuid(), _userId, _productId);
        item.State.ShouldBe(PantryItemState.Active);

        // Active -> Consumed, then idempotent Consume()
        item.Consume();
        item.State.ShouldBe(PantryItemState.Consumed);
        item.Consume();
        item.State.ShouldBe(PantryItemState.Consumed);

        // Consumed -> Discard() is disallowed
        var discardFromConsumed = Should.Throw<BusinessException>(() => item.Discard());
        discardFromConsumed.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidStateTransition);

        // Consumed -> Active -> Discarded, then idempotent Discard()
        item.SetActive();
        item.State.ShouldBe(PantryItemState.Active);
        item.Discard();
        item.State.ShouldBe(PantryItemState.Discarded);
        item.Discard();
        item.State.ShouldBe(PantryItemState.Discarded);

        // Discarded -> Consume() is disallowed
        var consumeFromDiscarded = Should.Throw<BusinessException>(() => item.Consume());
        consumeFromDiscarded.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemInvalidStateTransition);

        // Discarded -> Active
        item.SetActive();
        item.State.ShouldBe(PantryItemState.Active);
    }

    [Fact]
    public void Should_Throw_BusinessException_For_Invalid_PantryItemWarning()
    {
        var itemId = Guid.NewGuid();

        var emptyItemEx = Should.Throw<BusinessException>(() =>
            new PantryItemWarning(Guid.NewGuid(), Guid.Empty, PantryWarningConsts.ExpirationWarningType, "Msg"));
        emptyItemEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemWarningInvalidPantryItemId);

        var emptyTypeEx = Should.Throw<BusinessException>(() =>
            new PantryItemWarning(Guid.NewGuid(), itemId, "   ", "Msg"));
        emptyTypeEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemWarningInvalidType);

        var longTypeEx = Should.Throw<BusinessException>(() =>
            new PantryItemWarning(Guid.NewGuid(), itemId, new string('t', PantryWarningConsts.MaxWarningTypeLength + 1), "Msg"));
        longTypeEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemWarningInvalidType);

        var emptyMsgEx = Should.Throw<BusinessException>(() =>
            new PantryItemWarning(Guid.NewGuid(), itemId, PantryWarningConsts.ExpirationWarningType, " "));
        emptyMsgEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemWarningInvalidMessage);

        var warning = new PantryItemWarning(Guid.NewGuid(), itemId, PantryWarningConsts.ExpirationWarningType, "Valid");
        var longMsgEx = Should.Throw<BusinessException>(() =>
            warning.UpdateMessage(new string('m', PantryWarningConsts.MaxMessageLength + 1)));
        longMsgEx.Code.ShouldBe(SmartPantryDomainErrorCodes.PantryItemWarningInvalidMessage);
    }
}
