namespace Ameli.Api.Domain;

// Product dimensions are copied at the event time. No customer or pet identity is retained here.
public sealed class RecommendationObservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatchId { get; set; }
    public Guid ProductId { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string Species { get; set; } = "";
    public string Size { get; set; } = "";
    public Guid CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public string Material { get; set; } = "";
    public string ColorsJson { get; set; } = "[]";
    public string Style { get; set; } = "";
    public string Source { get; set; } = "";
    public string Channel { get; set; } = "";
    public DateTimeOffset? CustomerFirstPurchaseAtUtc { get; set; }
}

public sealed class InventoryPurchaseDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SnapshotId { get; set; }
    public Guid ProductId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public bool HumanReviewed { get; set; }
    public decimal? ValidatedAccuracyPercent { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string Status { get; set; } = "Borrador para revisión";
}
