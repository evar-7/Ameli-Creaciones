using Ameli.Api.Domain;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ameli.Api.Infrastructure;

public sealed partial class SecurityDbContext
{
    public DbSet<RecommendationObservation> RecommendationObservations => Set<RecommendationObservation>();
    public DbSet<InventoryPurchaseDraft> InventoryPurchaseDrafts => Set<InventoryPurchaseDraft>();

    private static void ConfigureAnalytics(ModelBuilder b)
    {
        b.Entity<CustomerOrder>(e =>
        {
            e.Property(x => x.Channel).HasMaxLength(20).HasDefaultValue(SalesChannels.Unknown);
            e.HasIndex(x => new { x.CreatedAtUtc, x.Channel, x.Status });
        });
        b.Entity<CustomerOrderItem>(e =>
        {
            e.Property(x => x.DimensionsCapturedAtSale).HasDefaultValue(false);
            e.Property(x => x.CategoryName).HasMaxLength(120);
            e.Property(x => x.Species).HasMaxLength(40);
            e.Property(x => x.Material).HasMaxLength(80);
            e.Property(x => x.ColorsJson).HasMaxLength(2000);
            e.Property(x => x.Style).HasMaxLength(40);
            e.HasIndex(x => x.ProductId);
        });
        b.Entity<RecommendationObservation>(e =>
        {
            e.ToTable("recommendation_observations"); e.HasKey(x => x.Id);
            e.Property(x => x.Species).HasMaxLength(40); e.Property(x => x.Size).HasMaxLength(20);
            e.Property(x => x.CategoryName).HasMaxLength(120); e.Property(x => x.Material).HasMaxLength(80);
            e.Property(x => x.ColorsJson).HasMaxLength(2000); e.Property(x => x.Style).HasMaxLength(40);
            e.Property(x => x.Source).HasMaxLength(30);
            e.Property(x => x.Channel).HasMaxLength(20);
            e.HasIndex(x => new { x.OccurredAtUtc, x.Species });
            e.HasIndex(x => new { x.BatchId, x.ProductId }).IsUnique();
        });
        b.Entity<InventoryPurchaseDraft>(e =>
        {
            e.ToTable("inventory_purchase_drafts"); e.HasKey(x => x.Id);
            e.Property(x => x.ProductName).HasMaxLength(160); e.Property(x => x.Status).HasMaxLength(40);
            e.Property(x => x.ValidatedAccuracyPercent).HasPrecision(6, 2);
            e.HasIndex(x => new { x.SnapshotId, x.ProductId }).IsUnique();
            e.HasOne<BaseProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
