using Ameli.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ameli.Api.Infrastructure;

public sealed partial class SecurityDbContext
{
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<PurchaseOrderReception> PurchaseOrderReceptions => Set<PurchaseOrderReception>();
    public DbSet<DemandProjection> DemandProjections => Set<DemandProjection>();

    private static void ConfigureSupply(ModelBuilder b)
    {
        b.Entity<BaseProduct>().ToTable(t => t.HasCheckConstraint("CK_base_products_stock_nonnegative", "[stock_quantity] >= 0"));
        b.Entity<Supplier>(e => { e.Property(x => x.Revision).IsConcurrencyToken(); e.Property(x => x.Address).HasMaxLength(500); });
        // Serialized legal Unicode contact fields can exceed the original 4K audit columns.
        b.Entity<SecurityEvent>(e => { e.Property(x => x.BeforeJson).HasMaxLength(12000); e.Property(x => x.AfterJson).HasMaxLength(12000); });
        b.Entity<InventoryMovement>(e =>
        {
            e.ToTable("inventory_movements"); e.HasKey(x => x.Id);
            e.ToTable(t => t.HasCheckConstraint("CK_inventory_movements_balances", "[balance_before] >= 0 AND [balance_after] >= 0 AND [quantity] >= 0"));
            e.Property(x => x.Sku).HasMaxLength(40); e.Property(x => x.ProductName).HasMaxLength(160);
            e.Property(x => x.Type).HasMaxLength(30); e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Observation).HasMaxLength(1000); e.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false);
            e.Property(x => x.ResponsibleName).HasMaxLength(160); e.Property(x => x.ResponsibleRole).HasMaxLength(30);
            e.HasIndex(x => new { x.ProductId, x.OccurredAtUtc });
            e.HasIndex(x => new { x.ResponsibleUserId, x.RequestId }).IsUnique().HasFilter("[request_id] IS NOT NULL");
            e.HasOne<BaseProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PurchaseOrder>(e =>
        {
            e.ToTable("purchase_orders"); e.HasKey(x => x.Id); e.Property(x => x.Revision).IsConcurrencyToken();
            e.Property(x => x.Number).HasMaxLength(40).IsUnicode(false); e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false);
            e.Property(x => x.SupplierSnapshotJson).HasMaxLength(8000); e.Property(x => x.Status).HasMaxLength(30);
            e.Property(x => x.Total).HasPrecision(18, 2); e.Property(x => x.CreatedByName).HasMaxLength(160);
            e.Property(x => x.ApprovedByName).HasMaxLength(160);
            e.Property(x => x.CancellationReason).HasMaxLength(500);
            e.HasIndex(x => new { x.CreatedByUserId, x.RequestId }).IsUnique();
            e.HasIndex(x => new { x.SupplierId, x.Status });
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PurchaseOrderLine>(e =>
        {
            e.ToTable("purchase_order_lines"); e.HasKey(x => x.Id);
            e.ToTable(t => t.HasCheckConstraint("CK_purchase_lines_quantities", "[quantity] > 0 AND [unit_cost] >= 0 AND [received_quantity] >= 0 AND [received_quantity] <= [quantity]"));
            e.Property(x => x.Sku).HasMaxLength(40); e.Property(x => x.ProductName).HasMaxLength(160);
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            e.HasIndex(x => new { x.PurchaseOrderId, x.ProductId }).IsUnique();
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BaseProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PurchaseOrderReception>(e =>
        {
            e.ToTable("purchase_order_receptions"); e.HasKey(x => x.Id);
            e.Property(x => x.SupplierDocument).HasMaxLength(120);
            e.Property(x => x.RegisteredByName).HasMaxLength(160);
            e.HasIndex(x => x.SupplierDocument).IsUnique();
            e.HasIndex(x => new { x.PurchaseOrderId, x.RegisteredAtUtc });
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RegisteredByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DemandProjection>(e =>
        {
            e.ToTable("demand_projections"); e.HasKey(x => x.Id);
            e.Property(x => x.ResultJson).HasMaxLength(6000);
            e.HasIndex(x => new { x.ProductId, x.GeneratedAtUtc });
            e.HasOne<BaseProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private void RecordInventoryMutations()
    {
        if (ChangeTracker.Entries<InventoryMovement>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Los movimientos de inventario no se editan ni eliminan; registra un ajuste compensatorio.");
        var audit = ChangeTracker.Entries<SecurityEvent>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).LastOrDefault();
        foreach (var entry in ChangeTracker.Entries<BaseProduct>().Where(e => e.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            var p = entry.Entity;
            var before = entry.State == EntityState.Added ? 0 : entry.Property(x => x.StockQuantity).OriginalValue;
            if (before == p.StockQuantity) continue;
            if (p.StockQuantity < 0) throw new InvalidOperationException("El inventario no puede tener un saldo negativo.");
            var explicitMovement = ChangeTracker.Entries<InventoryMovement>().Where(e => e.State == EntityState.Added)
                .Select(e => e.Entity).LastOrDefault(m => m.ProductId == p.Id && m.BalanceBefore == before && m.BalanceAfter == p.StockQuantity);
            var time = explicitMovement?.OccurredAtUtc ?? audit?.OccurredAtUtc ?? DateTimeOffset.UtcNow;
            p.LastInventoryMovementAtUtc = time;
            if (entry.State == EntityState.Modified) p.Revision = Guid.NewGuid();
            if (explicitMovement is not null) continue;
            InventoryMovements.Add(new InventoryMovement
            {
                ProductId = p.Id, Sku = p.Sku, ProductName = p.Name, Type = p.StockQuantity > before ? "Entrada" : "Salida",
                Quantity = Math.Abs(p.StockQuantity - before), BalanceBefore = before, BalanceAfter = p.StockQuantity,
                Reason = entry.State == EntityState.Added ? "Existencia inicial registrada" : "Movimiento de " + (audit?.Action ?? "existencias"),
                Observation = audit is null ? "Cambio registrado al guardar existencias." : $"Operación {audit.Action}; referencia {audit.EntityId}.",
                OccurredAtUtc = time, ResponsibleUserId = audit?.ActorUserId,
                ResponsibleName = audit?.ActorName ?? "", ResponsibleRole = audit?.ActorRole ?? ""
            });
        }
    }
}
