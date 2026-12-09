namespace AbpDemo.Permissions;

public static class AbpDemoPermissions
{
    public const string GroupName = "AbpDemo";

    public static class Promotions
    {
        public const string Budgets = "Promotions.Budgets";
        public const string BudgetsManage = "Promotions.BudgetsManage";
        public const string Default = GroupName + ".Promotions";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
        public const string Complete = Default + ".Complete";
        public const string Cancel = Default + ".Cancel";
        public const string Duplicate = Default + ".Duplicate";
        public const string Presets = Default + ".Presets";
        public const string Comment = Default + ".Comment";
        public const string Simulate = Default + ".Simulate";
        public const string Approve = Default + ".Approve";
        public const string ApprovalSetup = Default + ".ApprovalSetup";
        public const string Import = Default + ".Import";
        public const string Export = Default + ".Export";
    }

    public static class SalesOrders
    {
        public const string Default = GroupName + ".SalesOrders";
        public const string Create = Default + ".Create";
        public const string Confirm = Default + ".Confirm";
        public const string Cancel = Default + ".Cancel";
    }

    public static class Numberings
    {
        public const string Default = GroupName + ".Numberings";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class OrderTypes
    {
        public const string Default = GroupName + ".OrderTypes";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class Distributors
    {
        public const string Default = GroupName + ".Distributors";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class Customers
    {
        public const string Default = GroupName + ".Customers";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class ProductHierarchies
    {
        public const string Default = GroupName + ".ProductHierarchies";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class UnitsOfMeasure
    {
        public const string Default = GroupName + ".UnitsOfMeasure";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class Products
    {
        public const string Default = GroupName + ".Products";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }
}
