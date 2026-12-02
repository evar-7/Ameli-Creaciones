using System.ComponentModel.DataAnnotations;

namespace Ameli.Contracts;

public sealed class SupplierUpdateRequest
{
    [Required] public Guid? Revision { get; set; }
    [Required, StringLength(160, MinimumLength = 2)] public string Name { get; set; } = "";
    [Required, EmailAddress, MaxLength(254)] public string Email { get; set; } = "";
    [Required, RegularExpression("^[0-9]{8}$", ErrorMessage = "El teléfono debe contener exactamente 8 dígitos.")] public string Phone { get; set; } = "";
    [MaxLength(500)] public string Address { get; set; } = "";
    [MaxLength(160)] public string ContactName { get; set; } = "";
    [MaxLength(500)] public string Notes { get; set; } = "";
}
public sealed class SupplierAvailabilityRequest
{
    [Required] public Guid? Revision { get; set; }
    public bool IsActive { get; set; }
    public bool Confirmed { get; set; }
    [MaxLength(500)] public string Reason { get; set; } = "";
}
public sealed record BlockingPurchaseOrder(Guid Id, string Number, string Status);
public sealed record SupplierEditView(SupplierView Supplier, IReadOnlyList<BlockingPurchaseOrder> OpenOrders);

public sealed class InventoryQuery
{
    [MaxLength(40)] public string? Sku { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? SupplierId { get; set; }
    [AllowedValues("", "out", "low", "normal", "overstock")] public string StockLevel { get; set; } = "";
    public bool? IsActive { get; set; }
    [Range(1, 100000)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
}
public sealed record InventoryItemView(Guid Id, Guid Revision, string Sku, string Name, Guid CategoryId,
    string CategoryName, Guid SupplierId, string SupplierName, int AvailableStock, long ReservedStock,
    int MinimumStock, bool IsActive, string StockLevel, DateTimeOffset? LastMovementAtUtc);
public sealed record InventoryResult(PagedResult<InventoryItemView> Products, IReadOnlyList<LookupItem> Categories,
    IReadOnlyList<LookupItem> Suppliers, DateTimeOffset UpdatedAtUtc, string Message);
public sealed class InventoryAdjustmentRequest
{
    public Guid RequestId { get; set; }
    [Required, MaxLength(40)] public string Sku { get; set; } = "";
    [Required] public Guid? Revision { get; set; }
    [Required, AllowedValues("Entrada", "Salida")] public string Type { get; set; } = "";
    [Required, Range(1, 100000)] public int? Quantity { get; set; }
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
    [Required, MaxLength(1000)] public string Observation { get; set; } = "";
    public bool Confirmed { get; set; }
}
public sealed record InventoryMovementView(Guid Id, Guid ProductId, string Sku, string ProductName, string Type,
    int Quantity, int BalanceBefore, int BalanceAfter, string Reason, string Observation, DateTimeOffset OccurredAtUtc,
    Guid? ResponsibleUserId, string ResponsibleName, string ResponsibleRole);

public sealed class DemandForecastRequest
{
    [Required] public Guid? ProductId { get; set; }
    [AllowedValues(7, 30, 90)] public int HorizonDays { get; set; } = 7;
}
public sealed record DemandForecastView(Guid Id, Guid ProductId, string Sku, string ProductName, Guid SupplierId,
    int HorizonDays, int AvailableStock, int MinimumStock, decimal? EstimatedDemand, decimal? ProjectedStock,
    DateOnly SuggestedDate, int SuggestedQuantity, string Confidence, bool IsValidated, decimal? AccuracyPercent,
    decimal AccuracyTargetPercent, bool UsesMinimumReference, bool HasStockoutAlert, bool RequiresHumanReview,
    int ObservedDays, string Message, string Method, DateTimeOffset GeneratedAtUtc, string PurchaseUrl);

public static class PurchaseOrderStatuses
{
    public const string Draft = "Borrador";
    public const string Approved = "Aprobada";
    public const string PartiallyReceived = "Parcialmente recibida";
    public const string Received = "Recibida";
    public const string Cancelled = "Cancelada";
    public static readonly string[] Open = [Draft, Approved, PartiallyReceived];
    public static readonly string[] All = [Draft, Approved, PartiallyReceived, Received, Cancelled];
}
public sealed class PurchaseOrderLineRequest
{
    [Required] public Guid? ProductId { get; set; }
    [Required, Range(1, 100000)] public int? Quantity { get; set; }
    [Required, Range(0.0, 99999999.99)] public decimal? UnitCost { get; set; }
}
public sealed class PurchaseOrderCreateRequest
{
    public Guid RequestId { get; set; }
    [Required] public Guid? SupplierId { get; set; }
    [Required] public DateOnly? ExpectedDate { get; set; }
    public PurchaseOrderLineRequest[] Lines { get; set; } = [];
    public Guid? SourceForecastId { get; set; }
    public bool ReviewAcknowledged { get; set; }
}
public sealed record PurchaseSupplierSnapshot(Guid Id, string Name, string Email, string Phone, string Address, string ContactName);
public sealed record PurchaseOrderLineView(Guid ProductId, string Sku, string Name, int Quantity, decimal UnitCost,
    decimal Total, int ReceivedQuantity);
public sealed record PurchaseOrderView(Guid Id, Guid Revision, string Number, string Status, DateOnly ExpectedDate,
    decimal Total, PurchaseSupplierSnapshot Supplier, IReadOnlyList<PurchaseOrderLineView> Lines,
    DateTimeOffset CreatedAtUtc, string CreatedByName, DateTimeOffset UpdatedAtUtc, string CancellationReason,
    Guid? SourceForecastId, bool HumanReviewed, DateTimeOffset? ApprovedAtUtc = null,
    DateTimeOffset? SentAtUtc = null, Guid? ApprovedByUserId = null, string ApprovedByName = "");
public sealed class PurchaseOrderQuery
{
    [MaxLength(50)] public string? Search { get; set; }
    public Guid? SupplierId { get; set; }
    public string Status { get; set; } = "";
    [Range(1, 100000)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
}
public sealed class PurchaseOrderCancelRequest
{
    [Required] public Guid? Revision { get; set; }
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
    public bool Confirmed { get; set; }
}
public sealed class PurchaseOrderApproveRequest
{
    [Required] public Guid? Revision { get; set; }
    public bool Confirmed { get; set; }
}
public sealed class PurchaseOrderReceiveLineRequest
{
    [Required] public Guid? ProductId { get; set; }
    [Required, Range(0, 100000)] public int? QuantityReceived { get; set; }
}
public sealed class PurchaseOrderReceiveRequest
{
    [Required] public Guid? Revision { get; set; }
    [Required, MaxLength(120)] public string SupplierDocument { get; set; } = "";
    [Required] public DateOnly? ReceptionDate { get; set; }
    public PurchaseOrderReceiveLineRequest[] Lines { get; set; } = [];
    public bool Confirmed { get; set; }
}
public sealed record PurchaseOrderReceptionResult(PurchaseOrderView Order, bool IsDuplicateDocument,
    string SupplierDocument, DateTimeOffset? RegisteredAtUtc, string Message);
public sealed record PurchaseProductOption(Guid Id, Guid SupplierId, string Sku, string Name, decimal UnitCost, int AvailableStock);
public sealed record PurchaseOrderOptions(IReadOnlyList<SupplierView> Suppliers, IReadOnlyList<PurchaseProductOption> Products,
    DateOnly Today, DemandForecastView? Forecast);
