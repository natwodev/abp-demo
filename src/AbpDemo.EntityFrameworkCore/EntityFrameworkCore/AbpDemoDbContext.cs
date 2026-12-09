using AbpDemo.Catalog;
using AbpDemo.Numbering;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.EntityFrameworkCore;
using Volo.Abp.AuditLogging.EntityFrameworkCore;
using Volo.Abp.BackgroundJobs.EntityFrameworkCore;
using Volo.Abp.BlobStoring.Database.EntityFrameworkCore;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore.Modeling;
using Volo.Abp.FeatureManagement.EntityFrameworkCore;
using Volo.Abp.Identity;
using Volo.Abp.Identity.EntityFrameworkCore;
using Volo.Abp.PermissionManagement.EntityFrameworkCore;
using Volo.Abp.SettingManagement.EntityFrameworkCore;
using Volo.Abp.OpenIddict.EntityFrameworkCore;
using Volo.Abp.TenantManagement;
using Volo.Abp.TenantManagement.EntityFrameworkCore;

namespace AbpDemo.EntityFrameworkCore;

[ReplaceDbContext(typeof(IIdentityDbContext))]
[ReplaceDbContext(typeof(ITenantManagementDbContext))]
[ConnectionStringName("Default")]
public class AbpDemoDbContext :
    AbpDbContext<AbpDemoDbContext>,
    ITenantManagementDbContext,
    IIdentityDbContext
{
    public DbSet<NumberingSequence> NumberingSequences { get; set; }
    public DbSet<NumberingCounter> NumberingCounters { get; set; }
    public DbSet<OrderType> OrderTypes { get; set; }
    public DbSet<UnitOfMeasure> UnitOfMeasures { get; set; }
    public DbSet<ProductHierarchy> ProductHierarchies { get; set; }
    public DbSet<ProductClass> ProductClasses { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<ProductUom> ProductUoms { get; set; }
    public DbSet<ProductGroup> ProductGroups { get; set; }
    public DbSet<ProductGroupItem> ProductGroupItems { get; set; }
    public DbSet<Territory> Territories { get; set; }
    public DbSet<SalesChannel> SalesChannels { get; set; }
    public DbSet<PromotionChannel> PromotionChannels { get; set; }
    public DbSet<Company> Companies { get; set; }
    public DbSet<SalesPerson> SalesPersons { get; set; }
    public DbSet<CustomerClass> CustomerClasses { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<CustomerGroup> CustomerGroups { get; set; }
    public DbSet<CustomerGroupItem> CustomerGroupItems { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<WarehouseLocation> WarehouseLocations { get; set; }
    public DbSet<ProductWarehouse> ProductWarehouses { get; set; }
    public DbSet<PromotionProgram> PromotionPrograms { get; set; }
    public DbSet<PromotionBreak> PromotionBreaks { get; set; }
    public DbSet<PromotionFreeItem> PromotionFreeItems { get; set; }
    public DbSet<PromotionExclusion> PromotionExclusions { get; set; }
    public DbSet<PromotionProduct> PromotionProducts { get; set; }
    public DbSet<PromotionProductBundle> PromotionProductBundles { get; set; }
    public DbSet<PromotionDimension> PromotionDimensions { get; set; }
    public DbSet<PromotionPredicatePreset> PromotionPredicatePresets { get; set; }
    public DbSet<PromotionBudget> PromotionBudgets { get; set; }
    public DbSet<PromotionBudgetAllocation> PromotionBudgetAllocations { get; set; }
    public DbSet<PromotionComment> PromotionComments { get; set; }
    public DbSet<PromotionApprovalLevel> PromotionApprovalLevels { get; set; }
    public DbSet<PromotionApprovalStep> PromotionApprovalSteps { get; set; }
    public DbSet<PromotionImage> PromotionImages { get; set; }
    public DbSet<PromotionHistory> PromotionHistories { get; set; }
    public DbSet<SalesOrder> SalesOrders { get; set; }
    public DbSet<SalesOrderLine> SalesOrderLines { get; set; }
    public DbSet<SalesOrderDiscount> SalesOrderDiscounts { get; set; }
    public DbSet<PromotionApplicationLog> PromotionApplicationLogs { get; set; }


    #region Entities from the modules

    /* Notice: We only implemented IIdentityProDbContext and ISaasDbContext
     * and replaced them for this DbContext. This allows you to perform JOIN
     * queries for the entities of these modules over the repositories easily. You
     * typically don't need that for other modules. But, if you need, you can
     * implement the DbContext interface of the needed module and use ReplaceDbContext
     * attribute just like IIdentityProDbContext and ISaasDbContext.
     *
     * More info: Replacing a DbContext of a module ensures that the related module
     * uses this DbContext on runtime. Otherwise, it will use its own DbContext class.
     */

    // Identity
    public DbSet<IdentityUser> Users { get; set; }
    public DbSet<IdentityRole> Roles { get; set; }
    public DbSet<IdentityClaimType> ClaimTypes { get; set; }
    public DbSet<OrganizationUnit> OrganizationUnits { get; set; }
    public DbSet<IdentitySecurityLog> SecurityLogs { get; set; }
    public DbSet<IdentityLinkUser> LinkUsers { get; set; }
    public DbSet<IdentityUserDelegation> UserDelegations { get; set; }
    public DbSet<IdentitySession> Sessions { get; set; }

    // Tenant Management
    public DbSet<Tenant> Tenants { get; set; }
    public DbSet<TenantConnectionString> TenantConnectionStrings { get; set; }

    #endregion

    public AbpDemoDbContext(DbContextOptions<AbpDemoDbContext> options)
        : base(options)
    {

    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        /* Include modules to your migration db context */

        builder.ConfigurePermissionManagement();
        builder.ConfigureSettingManagement();
        builder.ConfigureBackgroundJobs();
        builder.ConfigureAuditLogging();
        builder.ConfigureFeatureManagement();
        builder.ConfigureIdentity();
        builder.ConfigureOpenIddict();
        builder.ConfigureTenantManagement();
        builder.ConfigureBlobStoring();

        builder.ConfigurePromotions();
    }
}
