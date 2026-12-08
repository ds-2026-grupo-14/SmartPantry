using Microsoft.EntityFrameworkCore;
using Volo.Abp.AuditLogging.EntityFrameworkCore;
using SmartPantry.Authors;
using SmartPantry.Books;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.Pantry;
using SmartPantry.Preferences;
using SmartPantry.Products;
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

namespace SmartPantry.EntityFrameworkCore;

[ReplaceDbContext(typeof(IIdentityDbContext))]
[ReplaceDbContext(typeof(ITenantManagementDbContext))]
[ConnectionStringName("Default")]
public class SmartPantryDbContext :
    AbpDbContext<SmartPantryDbContext>,
    ITenantManagementDbContext,
    IIdentityDbContext
{
    /* Add DbSet properties for your Aggregate Roots / Entities here. */

    public DbSet<Author> Authors { get; set; }

    public DbSet<Book> Books { get; set; }

    public DbSet<Product> Products { get; set; }

    public DbSet<PantryItem> PantryItems { get; set; }

    public DbSet<PantryItemWarning> PantryItemWarnings { get; set; }

    public DbSet<ExternalApiCallLog> ExternalApiCallLogs { get; set; }

    public DbSet<UserDietaryPreference> UserDietaryPreferences { get; set; }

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

    public SmartPantryDbContext(DbContextOptions<SmartPantryDbContext> options)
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

        builder.Entity<Author>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "Authors",
                SmartPantryConsts.DbSchema);
            b.ConfigureByConvention(); //auto configure for the base class props
            b.Property(x => x.Name).IsRequired().HasMaxLength(AuthorConsts.MaxNameLength);
            b.Property(x => x.ShortBio).HasMaxLength(AuthorConsts.MaxShortBioLength);
        });

        builder.Entity<Book>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "Books",
                SmartPantryConsts.DbSchema);
            b.ConfigureByConvention(); //auto configure for the base class props
            b.Property(x => x.Name).IsRequired().HasMaxLength(128);
            b.HasOne<Author>().WithMany().HasForeignKey(x => x.AuthorId).IsRequired();
        });

        builder.Entity<Product>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "Products",
                SmartPantryConsts.DbSchema);
            b.ConfigureByConvention(); // auto configure for the base class props
            b.Property(x => x.Barcode).IsRequired().HasMaxLength(ProductConsts.MaxBarcodeLength);
            b.Property(x => x.Name).IsRequired().HasMaxLength(ProductConsts.MaxNameLength);
            b.Property(x => x.Category).IsRequired();
            b.Property(x => x.Brand).HasMaxLength(ProductConsts.MaxBrandLength);
            b.Property(x => x.Quantity).HasMaxLength(ProductConsts.MaxQuantityLength);
            b.Property(x => x.Ingredients).HasMaxLength(ProductConsts.MaxIngredientsLength);
            b.Property(x => x.Allergens).HasMaxLength(ProductConsts.MaxAllergensLength);
            b.Property(x => x.ExternalCategories).HasMaxLength(ProductConsts.MaxExternalCategoriesLength);
            b.Property(x => x.ImageUrl).HasMaxLength(ProductConsts.MaxImageUrlLength);
            b.Property(x => x.NutriScore).HasMaxLength(ProductConsts.MaxNutriScoreLength);
            b.Property(x => x.NovaGroup);

            b.HasIndex(x => x.Barcode).IsUnique();
        });

        builder.Entity<PantryItem>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "PantryItems", SmartPantryConsts.DbSchema);
            b.ConfigureByConvention();
            b.Property(x => x.UserId).IsRequired();
            b.Property(x => x.ProductId).IsRequired();
            b.Property(x => x.State).IsRequired();
            b.Property(x => x.ExpirationDate);
            b.Property(x => x.ConsumedDate);
            b.Property(x => x.Quantity).HasColumnType("decimal(18,2)");
            b.Property(x => x.Unit).HasMaxLength(PantryConsts.MaxUnitLength);
            b.Property(x => x.PrivateNotes).HasMaxLength(PantryConsts.MaxPrivateNotesLength);

            b.HasIndex(x => new { x.UserId, x.CreationTime })
                .IsDescending(false, true)
                .HasDatabaseName("IX_AppPantryItems_UserId_CreationTime");
            b.HasIndex(x => new { x.State, x.ExpirationDate })
                .HasDatabaseName("IX_AppPantryItems_State_ExpirationDate");

            b.HasOne<Product>()
                .WithMany()
                .HasForeignKey(x => x.ProductId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<IdentityUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PantryItemWarning>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "PantryItemWarnings", SmartPantryConsts.DbSchema);
            b.ConfigureByConvention();
            b.Property(x => x.PantryItemId).IsRequired();
            b.Property(x => x.WarningType).IsRequired().HasMaxLength(PantryWarningConsts.MaxWarningTypeLength);
            b.Property(x => x.Message).IsRequired().HasMaxLength(PantryWarningConsts.MaxMessageLength);
            b.Property(x => x.IsActive).IsRequired();

            b.HasIndex(x => new { x.PantryItemId, x.WarningType }).IsUnique();
            b.HasOne<PantryItem>().WithMany().HasForeignKey(x => x.PantryItemId).IsRequired();
        });

        builder.Entity<ExternalApiCallLog>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "ExternalApiCallLogs", SmartPantryConsts.DbSchema);
            b.ConfigureByConvention();
            b.Property(x => x.OperationType).IsRequired().HasMaxLength(ExternalApiConsts.MaxOperationTypeLength);
            b.Property(x => x.OutcomeStatus).IsRequired().HasMaxLength(ExternalApiConsts.MaxOutcomeStatusLength);
            b.Property(x => x.HttpStatusCode);
            b.Property(x => x.DurationMs).IsRequired();
            b.Property(x => x.QueryTermLength).IsRequired();

            b.HasIndex(x => new { x.CreationTime, x.OperationType, x.OutcomeStatus })
                .IsDescending(true, false, false)
                .HasDatabaseName("IX_AppExternalApiCallLogs_CreationTime_OperationType_OutcomeStatus");
        });

        builder.Entity<UserDietaryPreference>(b =>
        {
            b.ToTable(SmartPantryConsts.DbTablePrefix + "UserDietaryPreferences", SmartPantryConsts.DbSchema);
            b.ConfigureByConvention();
            b.Property(x => x.UserId).IsRequired();
            b.Property(x => x.WatchedTerms).IsRequired().HasMaxLength(PreferenceConsts.MaxSerializedWatchedTermsLength);
            b.Property(x => x.ShowAlertsOnScreen).IsRequired().HasDefaultValue(true);

            b.HasIndex(x => x.UserId).IsUnique().HasDatabaseName("IX_AppUserDietaryPreferences_UserId");
            b.HasOne<IdentityUser>()
                .WithOne()
                .HasForeignKey<UserDietaryPreference>(x => x.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
