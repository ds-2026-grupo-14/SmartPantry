namespace SmartPantry;

public static class SmartPantryDomainErrorCodes
{
    /* You can add your business exception error codes here, as constants */
    public const string DuplicateProductBarcode = "SmartPantry:Product:DuplicateBarcode";

    public const string PantryItemInvalidUserId = "SmartPantry:PantryItem:InvalidUserId";
    public const string PantryItemInvalidProductId = "SmartPantry:PantryItem:InvalidProductId";
    public const string PantryItemInvalidState = "SmartPantry:PantryItem:InvalidState";
    public const string PantryItemInvalidStateTransition = "SmartPantry:PantryItem:InvalidStateTransition";
    public const string PantryItemNotActive = "SmartPantry:PantryItem:NotActive";
    public const string PantryItemNegativeQuantity = "SmartPantry:PantryItem:NegativeQuantity";
    public const string PantryItemQuantityTooLarge = "SmartPantry:PantryItem:QuantityTooLarge";
    public const string PantryItemUnitTooLong = "SmartPantry:PantryItem:UnitTooLong";
    public const string PantryItemNotesTooLong = "SmartPantry:PantryItem:NotesTooLong";
    public const string PantryItemInvalidExpirationDate = "SmartPantry:PantryItem:InvalidExpirationDate";

    public const string PantryItemWarningInvalidPantryItemId = "SmartPantry:PantryItemWarning:InvalidPantryItemId";
    public const string PantryItemWarningInvalidType = "SmartPantry:PantryItemWarning:InvalidWarningType";
    public const string PantryItemWarningInvalidMessage = "SmartPantry:PantryItemWarning:InvalidMessage";
}
