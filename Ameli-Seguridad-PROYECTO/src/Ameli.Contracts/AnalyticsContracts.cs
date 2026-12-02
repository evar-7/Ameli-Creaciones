using System.ComponentModel.DataAnnotations;

namespace Ameli.Contracts;

public static class SalesChannels
{
    public const string Web = "Web";
    public const string Android = "Android";
    public const string Unknown = "No registrado";
}

public sealed class AnalyticsQuery
{
    public DateOnly? DateFrom { get; set; }
    public DateOnly? DateTo { get; set; }
    public string Channel { get; set; } = "";
    public string OrderStatus { get; set; } = "";
    public string Segment { get; set; } = "";
    public Guid? CategoryId { get; set; }
    public string Species { get; set; } = "";
    public bool CompareSpecies { get; set; }
}

public sealed record AnalyticsFilters(DateOnly DateFrom, DateOnly DateTo, DateOnly PreviousFrom,
    DateOnly PreviousTo, string Channel, string OrderStatus, string Segment, Guid? CategoryId,
    string CategoryName, string Species, bool CompareSpecies, DateTimeOffset DataEndUtc,
    DateTimeOffset PreviousDataEndUtc);
public sealed record AnalyticsCategory(Guid Id, string Name);
public sealed record SalesMetrics(decimal Sales, int Orders, decimal AverageTicket, long Units);
public sealed record SalesDay(DateOnly Date, decimal Sales, int Orders, long Units);
public sealed record SalesDashboard(SalesMetrics Current, SalesMetrics Previous, decimal? SalesChangePercent,
    IReadOnlyList<SalesDay> Days, string Message);
public sealed record PurchaseCohort(string Segment, int Customers, int Orders, decimal Spending,
    decimal Frequency, decimal AverageCustomerSpending);
public sealed record PreferredProduct(Guid ProductId, string Name, long Units, int Orders, decimal Spending);
public sealed record PurchaseAnalysis(int Customers, int NewCustomers, int ReturningCustomers,
    decimal Frequency, decimal Spending, decimal AverageCustomerSpending, decimal RecurrencePercent,
    IReadOnlyList<PurchaseCohort> Cohorts, IReadOnlyList<PreferredProduct> Products, string Message);
public sealed record DemandTrend(string Species, string Dimension, string Value, long Units,
    long PreviousUnits, long Recommendations, long PreviousRecommendations, decimal? VariationPercent,
    long SalesBase, long RecommendationBase, decimal SalesSharePercent, decimal RecommendationSharePercent,
    int SalesSamples, int RecommendationSamples, bool InsufficientSample);
public sealed record InventoryRisk(Guid ProductId, Guid ProductRevision, string Sku, string Name,
    string Risk, int Stock, int MinimumStock, decimal? EstimatedDemand, int HorizonDays,
    decimal? ValidatedAccuracyPercent, string Confidence, DateOnly SuggestedDate, int SuggestedQuantity,
    bool RequiresHumanReview, string Warning, int ObservedDays);
public sealed record AnalyticsReportView(Guid SnapshotId, AnalyticsFilters Filters, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? LastTransactionAtUtc, SalesDashboard Dashboard, PurchaseAnalysis Purchases,
    IReadOnlyList<DemandTrend> Trends, IReadOnlyList<InventoryRisk> Inventory,
    IReadOnlyList<AnalyticsCategory> Categories, int MinimumTrendSamples, decimal AccuracyTargetPercent,
    bool RecommendationMetricsAvailable, bool HasLegacyProductDimensions, string Methodology);

public sealed class AnalyticsExportRequest
{
    [Required] public Guid SnapshotId { get; set; }
    [AllowedValues("sales", "purchases", "trends", "inventory", "all")] public string Report { get; set; } = "all";
    [AllowedValues("xlsx", "pdf")] public string Format { get; set; } = "xlsx";
}
public sealed class PurchaseDraftRequest
{
    [Required] public Guid SnapshotId { get; set; }
    [Required] public Guid ProductId { get; set; }
    public bool ReviewAcknowledged { get; set; }
}
public sealed record PurchaseDraftView(Guid Id, Guid ProductId, string ProductName, int Quantity,
    bool HumanReviewed, DateTimeOffset CreatedAtUtc, string Status);
