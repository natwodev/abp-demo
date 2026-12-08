namespace AbpDemo.Catalog;

public static class CatalogErrorCodes
{
    public const string Prefix = "AbpDemo:";
    public const string Fields = Prefix + "CatalogFields";
    public const string CodeExists = Prefix + "CatalogCodeExists";
    public const string InUse = Prefix + "CatalogInUse";
    public const string CustomerFields = Prefix + "CustomerFields";
    public const string CustomerSalesPerson = Prefix + "CustomerSalesPerson";
    public const string DefaultTypeRequired = Prefix + "OrderTypeDefaultRequired";
    public const string DefaultTypeInactive = Prefix + "OrderTypeDefaultInactive";
    public const string DefaultTypeDelete = Prefix + "OrderTypeDefaultDelete";
    public const string DefaultTypeChanged = Prefix + "OrderTypeDefaultChanged";
}
