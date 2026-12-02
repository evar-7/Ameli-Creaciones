using Ameli.Contracts;

namespace Ameli.Api.Domain;

public sealed class InventoryMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Guid? RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Sku { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string Type { get; set; } = "";
    public int Quantity { get; set; }
    public int BalanceBefore { get; set; }
    public int BalanceAfter { get; set; }
    public string Reason { get; set; } = "";
    public string Observation { get; set; } = "";
    public DateTimeOffset OccurredAtUtc { get; set; }
    public Guid? ResponsibleUserId { get; set; }
    public string ResponsibleName { get; set; } = "";
    public string ResponsibleRole { get; set; } = "";
}
public sealed class PurchaseOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Revision { get; set; } = Guid.NewGuid();
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Number { get; set; } = "";
    public Guid SupplierId { get; set; }
    public string SupplierSnapshotJson { get; set; } = "";
    public string Status { get; set; } = PurchaseOrderStatuses.Draft;
    public DateOnly ExpectedDate { get; set; }
    public decimal Total { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string CreatedByName { get; set; } = "";
    public Guid? ApprovedByUserId { get; set; }
    public string ApprovedByName { get; set; } = "";
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CancellationReason { get; set; } = "";
    public Guid? SourceForecastId { get; set; }
    public bool HumanReviewed { get; set; }
}
public sealed class PurchaseOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; set; }
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = "";
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public int ReceivedQuantity { get; set; }
}
public sealed class PurchaseOrderReception
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; set; }
    public string SupplierDocument { get; set; } = "";
    public DateOnly ReceptionDate { get; set; }
    public DateTimeOffset RegisteredAtUtc { get; set; }
    public Guid RegisteredByUserId { get; set; }
    public string RegisteredByName { get; set; } = "";
}
public sealed class DemandProjection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public Guid ProductRevision { get; set; }
    public Guid OwnerUserId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset GeneratedAtUtc { get; set; }
    public int HorizonDays { get; set; }
    public int AvailableStock { get; set; }
    public string ResultJson { get; set; } = "";
}
