namespace SmartPantry.Permissions;

public static class SmartPantryPermissions
{
    public const string GroupName = "SmartPantry";


    public static class Books
    {
        public const string Default = GroupName + ".Books";
        public const string Create = Default + ".Create";
        public const string Edit = Default + ".Edit";
        public const string Delete = Default + ".Delete";
    }

    public static class Authors
    {
        public const string Default = GroupName + ".Authors";
        public const string Create = Default + ".Create";
        public const string Edit = Default + ".Edit";
        public const string Delete = Default + ".Delete";
    }

    public static class IntegrationMetrics
    {
        public const string Default = GroupName + ".IntegrationMetrics";
    }

    public static class Products
    {
        public const string Default = GroupName + ".Products";
        public const string Edit = Default + ".Edit";
        public const string Delete = Default + ".Delete";
    }
}
