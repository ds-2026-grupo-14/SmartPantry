namespace SmartPantry;

public static class SmartPantryDomainErrorCodes
{
    /* You can add your business exception error codes here, as constants */
    public const string DuplicateProductBarcode = "SmartPantry:Product:DuplicateBarcode";
    public const string CannotEditClosedPantryItem = "SmartPantry:PantryItem:CannotEditClosedItem";
}
