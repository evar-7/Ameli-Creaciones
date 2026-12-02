using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ameli.Api.Application;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ameli.Security.Tests;

public sealed class AnalyticsStoriesTests : IAsyncLifetime
{
    private readonly SecurityDbContext db = new(new DbContextOptionsBuilder<SecurityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly MemoryCache cache = new(new MemoryCacheOptions());
    private readonly TestClock clock = new();
    private readonly Actor admin = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly Guid buyer = Guid.NewGuid(), returningBuyer = Guid.NewGuid();
    private readonly ProductCategory category = new() { Name = "Ropa" }, otherCategory = new() { Name = "Accesorios" };
    private readonly BaseProduct product = new() { Name = "Suéter algodón azul", Species = "Perro", Material = "Algodón", Style = "Casual", ColorsJson = "[\"Azul\"]", StockQuantity = 20, MinimumStock = 3, CreatedAtUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
    private AnalyticsSnapshotStore Snapshots => new(cache);
    private AnalyticsService Service => new(db, clock, Options.Create(new AnalyticsOptions()), Snapshots);
    private DateTimeOffset Now => clock.GetUtcNow();
    private static DateTimeOffset Time(int day, int hour = 10, int month = 12) => new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(-6));
    public async Task InitializeAsync()
    {
        clock.Advance(Time(1, 12) - clock.GetUtcNow());
        product.CategoryId = category.Id;
        db.Users.AddRange(new AppUser { Id = admin.UserId, Name = "Nombre privado", Email = "privado@ameli.test", RoleName = Roles.Administrator },
            new AppUser { Id = buyer, RoleName = Roles.Client }, new AppUser { Id = returningBuyer, RoleName = Roles.Client });
        db.Categories.AddRange(category, otherCategory); db.BaseProducts.Add(product); await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); cache.Dispose(); }
    private async Task<CustomerOrder> Sale(DateTimeOffset date, int quantity = 2, decimal total = 2400, Guid? owner = null,
        string channel = SalesChannels.Web, string status = OrderStatuses.Confirmed, string payment = "Pagado", BaseProduct? itemProduct = null)
    {
        var p = itemProduct ?? product;
        var order = new CustomerOrder { OwnerUserId = owner ?? buyer, Number = Guid.NewGuid().ToString(), CreatedAtUtc = date, UpdatedAtUtc = date,
            Total = total, Status = status, PaymentStatus = payment, Channel = channel };
        db.Orders.Add(order); db.OrderItems.Add(new CustomerOrderItem { OrderId = order.Id, ProductId = p.Id, ProductName = p.Name,
            UnitPrice = 1000, Quantity = quantity, Size = "M", CategoryId = p.CategoryId, CategoryName = p.CategoryId == category.Id ? category.Name : otherCategory.Name,
            Species = p.Species, Material = p.Material, Style = p.Style, ColorsJson = p.ColorsJson });
        await db.SaveChangesAsync(); return order;
    }

    [Fact]
    public async Task ABI001_DashboardHasCorrectTotalsAndEquivalentPreviousPeriod()
    {
        await Sale(Time(1), 3, 3300); await Sale(Time(30, month: 11), 2, 2200);
        await Sale(Time(30, 15, 11), 9, 9900); // After the previous period's equivalent noon cutoff.
        await Sale(Time(1), status: OrderStatuses.Cancelled);
        await Sale(Time(1), payment: "Pendiente de verificación");
        var r = await Service.ReportAsync(admin, new(), default);
        Assert.Equal(3300, r.Dashboard.Current.Sales); Assert.Equal(1, r.Dashboard.Current.Orders);
        Assert.Equal(3300, r.Dashboard.Current.AverageTicket); Assert.Equal(3, r.Dashboard.Current.Units);
        Assert.Equal(2200, r.Dashboard.Previous.Sales); Assert.Equal(50, r.Dashboard.SalesChangePercent);
        Assert.Equal(Now, r.UpdatedAtUtc); Assert.Equal(Time(30, 12, 11).ToUniversalTime(), r.Filters.PreviousDataEndUtc);
    }
    [Fact]
    public async Task ABI001_RefreshReflectsNewSaleWithoutAccumulatingOldRows()
    {
        var first = await Service.ReportAsync(admin, new(), default);
        await Sale(Time(1)); var second = await Service.ReportAsync(admin, new(), default);
        Assert.Equal(0, first.Dashboard.Current.Orders); Assert.Equal(1, second.Dashboard.Current.Orders);
        Assert.NotEqual(first.SnapshotId, second.SnapshotId); Assert.Single(second.Dashboard.Days);
    }
    [Fact]
    public async Task ABI001_EmptyPeriodHasZeroMetricsAndNoInventedSeries()
    {
        var r = await Service.ReportAsync(admin, new(), default);
        Assert.Equal(new SalesMetrics(0, 0, 0, 0), r.Dashboard.Current);
        Assert.Equal("Sin ventas para el periodo", r.Dashboard.Message); Assert.Empty(r.Dashboard.Days);
        Assert.Null(r.Dashboard.SalesChangePercent); Assert.Empty(r.Purchases.Products); Assert.Null(r.LastTransactionAtUtc);
    }
    [Fact]
    public async Task ABI001_BusinessDayUsesCostaRicaInclusiveStartAndExclusiveEnd()
    {
        await Sale(new(2026, 12, 1, 5, 59, 59, TimeSpan.Zero));
        await Sale(new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero));
        await Sale(Time(1, 13)); // Future relative to the captured report.
        var r = await Service.ReportAsync(admin, new(), default);
        Assert.Equal(1, r.Dashboard.Current.Orders); Assert.Equal(new(2026, 12, 1), r.Filters.DateFrom);
    }
    [Fact]
    public async Task ABI002_AllFiltersApplyAndNewVsReturningUsesPriorHistory()
    {
        await Sale(Time(1, month: 11), owner: returningBuyer, channel: SalesChannels.Android);
        await Sale(Time(1), quantity: 5, total: 5000, owner: returningBuyer);
        await Sale(Time(1), owner: buyer); await Sale(Time(1), owner: returningBuyer, channel: SalesChannels.Android);
        var r = await Service.ReportAsync(admin, new() { Channel = "Web", Segment = "returning", CategoryId = category.Id, Species = "Perro", OrderStatus = OrderStatuses.Confirmed }, default);
        Assert.Equal(5000, r.Dashboard.Current.Sales); Assert.Equal(5, r.Dashboard.Current.Units);
        Assert.Equal(1, r.Purchases.ReturningCustomers); Assert.Equal(0, r.Purchases.NewCustomers);
        Assert.Equal(100, r.Purchases.RecurrencePercent); Assert.Single(r.Purchases.Products);
        Assert.Equal("returning", r.Filters.Segment); Assert.False(r.RecommendationMetricsAvailable);
    }
    [Fact]
    public async Task ABI002_CategoryFilterProratesTaxAndDiscountInsteadOfCountingWholeOrder()
    {
        var secondProduct = new BaseProduct { Name = "Collar", CategoryId = otherCategory.Id, Species = "Gato" }; db.BaseProducts.Add(secondProduct);
        var order = await Sale(Time(1), 2, 3300);
        db.OrderItems.Add(new() { OrderId = order.Id, ProductId = secondProduct.Id, ProductName = "Collar", CategoryId = otherCategory.Id,
            CategoryName = otherCategory.Name, Species = "Gato", Quantity = 1, UnitPrice = 1000 }); await db.SaveChangesAsync();
        var r = await Service.ReportAsync(admin, new() { CategoryId = category.Id }, default);
        Assert.Equal(2200, r.Dashboard.Current.Sales); Assert.Equal(2, r.Dashboard.Current.Units); Assert.Equal(2200, Assert.Single(r.Purchases.Products).Spending);
        var all = await Service.ReportAsync(admin, new(), default); Assert.Equal(3300, all.Dashboard.Current.Sales);
    }
    [Fact]
    public async Task ABI002_EmptyResultsRetainFiltersAndNeverExposeCustomerIdentity()
    {
        await Sale(Time(1));
        var r = await Service.ReportAsync(admin, new() { Channel = "Android", Segment = "returning", CategoryId = category.Id }, default);
        Assert.Equal("Android", r.Filters.Channel); Assert.Equal(category.Id, r.Filters.CategoryId); Assert.Empty(r.Purchases.Cohorts);
        var full = await Service.ReportAsync(admin, new(), default); var json = JsonSerializer.Serialize(full);
        Assert.DoesNotContain("privado@ameli.test", json); Assert.DoesNotContain("Nombre privado", json);
        Assert.DoesNotContain(buyer.ToString(), json); Assert.DoesNotContain(admin.UserId.ToString(), json);
    }
    [Fact]
    public async Task ABI003_SpeciesBasesRemainSeparateAndSmallSamplesAreFlagged()
    {
        await Sale(Time(1), 10);
        var cat = new BaseProduct { Name = "Suéter gato", CategoryId = category.Id, Species = "Gato", Material = "Lana", Style = "Clásico" }; db.BaseProducts.Add(cat);
        await Sale(Time(1), 1, itemProduct: cat);
        var r = await Service.ReportAsync(admin, new() { CompareSpecies = true }, default);
        var dogs = Assert.Single(r.Trends, x => x.Species == "Perro" && x.Dimension == "Talla");
        var cats = Assert.Single(r.Trends, x => x.Species == "Gato" && x.Dimension == "Talla");
        Assert.Equal(10, dogs.SalesBase); Assert.Equal(1, cats.SalesBase);
        Assert.Equal(100, dogs.SalesSharePercent); Assert.Equal(100, cats.SalesSharePercent);
        Assert.True(dogs.InsufficientSample); Assert.True(cats.InsufficientSample); Assert.Null(dogs.VariationPercent);
    }
    [Fact]
    public async Task ABI003_SoldAttributesDoNotChangeWhenCatalogIsEdited()
    {
        await Sale(Time(1)); product.Material = "Cuero"; product.Style = "Nuevo"; product.ColorsJson = "[\"Rojo\"]"; await db.SaveChangesAsync();
        var r = await Service.ReportAsync(admin, new(), default);
        Assert.Contains(r.Trends, x => x.Dimension == "Material" && x.Value == "Algodón");
        Assert.DoesNotContain(r.Trends, x => x.Value == "Cuero" || x.Value == "Nuevo" || x.Value == "Rojo");
    }
    [Fact]
    public async Task ABI003_RecommendationSamplesRespectChannelSpeciesAndCategory()
    {
        for (var i = 0; i < 5; i++) db.RecommendationObservations.Add(new() { BatchId = Guid.NewGuid(), ProductId = product.Id,
            OccurredAtUtc = Time(1), Species = "Perro", CategoryId = category.Id, CategoryName = category.Name,
            Material = "Algodón", Size = "M", Style = "Casual", Channel = "Web" });
        db.RecommendationObservations.Add(new() { BatchId = Guid.NewGuid(), ProductId = product.Id,
            OccurredAtUtc = Time(1), Species = "Gato", CategoryId = category.Id, Material = "Lana", Size = "S", Channel = "Android" });
        await db.SaveChangesAsync();
        var r = await Service.ReportAsync(admin, new() { Channel = "Web", Species = "Perro", CategoryId = category.Id }, default);
        var trend = Assert.Single(r.Trends, x => x.Dimension == "Talla");
        Assert.Equal(5, trend.Recommendations); Assert.Equal(5, trend.RecommendationSamples); Assert.False(trend.InsufficientSample);
        Assert.All(r.Trends, x => Assert.Equal("Perro", x.Species));
    }
    [Fact]
    public async Task ABI004_LowConfidenceRequiresReviewAndDraftRetriesAreIdempotent()
    {
        product.StockQuantity = 1; await db.SaveChangesAsync();
        for (var day = 24; day <= 30; day++) await Sale(Time(day, month: 11), 2);
        var r = await Service.ReportAsync(admin, new() { DateFrom = new(2026, 11, 24), DateTo = new(2026, 11, 30) }, default);
        var risk = Assert.Single(r.Inventory); Assert.Equal("Quiebre", risk.Risk); Assert.True(risk.RequiresHumanReview);
        var request = new PurchaseDraftRequest { SnapshotId = r.SnapshotId, ProductId = product.Id };
        var error = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseDraftAsync(admin, request, default)); Assert.Equal("human_review_required", error.Code);
        request.ReviewAcknowledged = true;
        var draft = await Service.CreatePurchaseDraftAsync(admin, request, default);
        var retry = await Service.CreatePurchaseDraftAsync(admin, request, default);
        Assert.Equal(draft.Id, retry.Id); Assert.True(draft.HumanReviewed); Assert.Equal(16, draft.Quantity); Assert.Equal(1, await db.InventoryPurchaseDrafts.CountAsync());
    }
    [Fact]
    public async Task ABI004_ChangedStockRejectsStaleDraft()
    {
        product.StockQuantity = 0;
        for (var day = 24; day <= 30; day++) await Sale(Time(day, month: 11), 2);
        var r = await Service.ReportAsync(admin, new() { DateFrom = new(2026, 11, 24), DateTo = new(2026, 11, 30) }, default);
        product.StockQuantity = 100; product.Revision = Guid.NewGuid(); await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseDraftAsync(admin, new() { SnapshotId = r.SnapshotId, ProductId = product.Id, ReviewAcknowledged = true }, default));
        Assert.Equal("inventory_changed", ex.Code); Assert.Empty(await db.InventoryPurchaseDrafts.ToListAsync());
    }
    [Fact]
    public void ABI004_AccuracyIsValidatedOnHeldOutDataAndOptimalStockDoesNotOrder()
    {
        var history = Enumerable.Repeat(2L, 28).ToArray();
        product.StockQuantity = 20;
        var risk = InventoryForecast.Evaluate(product, history, new(2026, 12, 1), new());
        Assert.Equal(100, risk.ValidatedAccuracyPercent); Assert.Equal(14, risk.EstimatedDemand); Assert.Equal("Óptimo", risk.Risk); Assert.Equal(0, risk.SuggestedQuantity);
        product.StockQuantity = 50;
        risk = InventoryForecast.Evaluate(product, history, new(2026, 12, 1), new()); Assert.Equal("Exceso", risk.Risk); Assert.Equal(0, risk.SuggestedQuantity);
    }
    [Fact]
    public void ABI004_ErraticOrAbsentHistoryCannotClaimValidatedAccuracy()
    {
        var erratic = Enumerable.Repeat(0L, 14).Concat(Enumerable.Repeat(10L, 14)).ToArray();
        var risk = InventoryForecast.Evaluate(product, erratic, new(2026, 12, 1), new());
        Assert.True(risk.ValidatedAccuracyPercent < 85); Assert.True(risk.RequiresHumanReview);
        var empty = InventoryForecast.Evaluate(product, Enumerable.Repeat(0L, 28).ToArray(), new(2026, 12, 1), new());
        Assert.Null(empty.ValidatedAccuracyPercent); Assert.Equal(0, empty.SuggestedQuantity);
        var shortSample = InventoryForecast.Evaluate(product, [1, 2, 1], new(2026, 12, 1), new());
        Assert.Null(shortSample.EstimatedDemand); Assert.Null(shortSample.ValidatedAccuracyPercent); Assert.Equal("Datos insuficientes", shortSample.Risk);
    }
    [Fact]
    public async Task ABI004_OptimalOrUnknownDemandDoesNotAllowAnUnnecessaryOrder()
    {
        var r = await Service.ReportAsync(admin, new(), default);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseDraftAsync(admin, new() { SnapshotId = r.SnapshotId, ProductId = product.Id, ReviewAcknowledged = true }, default));
        Assert.Equal("unnecessary_order", ex.Code);
    }
    [Fact]
    public async Task ABI005_ExportUsesScreenSnapshotEvenAfterNewSalesAndKeepsAllColumns()
    {
        product.Name = "=SUM(A1) · Edición ñ 🐕"; await db.SaveChangesAsync(); await Sale(Time(1), 2, 2200);
        var r = await Service.ReportAsync(admin, new(), default); await Sale(Time(1), 3, 3300);
        var writer = new AnalyticsReportWriter();
        var exports = new AnalyticsExportService(Service, Snapshots, writer, NullLogger<AnalyticsExportService>.Instance);
        var file = await exports.ExportAsync(admin, new() { SnapshotId = r.SnapshotId, Report = "all" }, default);
        using var zip = new ZipArchive(new MemoryStream(file.Bytes));
        var workbook = XDocument.Load(zip.GetEntry("xl/workbook.xml")!.Open());
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(7, workbook.Descendants(ns + "sheet").Count());
        var sheets = zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/")).Select(e => XDocument.Load(e.Open())).ToArray();
        Assert.Contains(sheets.SelectMany(s => s.Descendants(ns + "t")), e => e.Value.Contains(product.Name));
        Assert.DoesNotContain(sheets.SelectMany(s => s.Descendants()), e => e.Name.LocalName == "f");
        Assert.Contains(sheets.Last().Descendants(ns + "t"), e => e.Value == "Advertencia");
        Assert.Contains(sheets.First().Descendants(ns + "v"), e => e.Value == "2200");
        Assert.DoesNotContain(sheets.First().Descendants(ns + "v"), e => e.Value == "5500");
    }
    [Fact]
    public async Task ABI005_PdfAndXlsxAreCompleteAndCanBeIndependentlyInspected()
    {
        for (var i = 0; i < 45; i++)
        {
            var p = new BaseProduct { Name = $"Producto {i:00} · algodón y diseño para mascotas con nombre extenso ñ áéíóú", CategoryId = category.Id,
                Species = i % 2 == 0 ? "Perro" : "Gato", Material = "Algodón", Style = "Clásico", ColorsJson = "[\"Azul\",\"Verde\"]", CreatedAtUtc = product.CreatedAtUtc, StockQuantity = i + 1, MinimumStock = 2 };
            db.BaseProducts.Add(p); await Sale(Time(1), i + 1, (i + 1) * 1000, itemProduct: p);
        }
        var report = await Service.ReportAsync(admin, new() { CompareSpecies = true }, default);
        var writer = new AnalyticsReportWriter(); var pdf = writer.Write(report, "all", "pdf"); var xlsx = writer.Write(report, "all", "xlsx");
        Assert.StartsWith("%PDF-1.7", Encoding.ASCII.GetString(pdf[..8])); Assert.EndsWith("%%EOF\n", Encoding.ASCII.GetString(pdf[^6..]));
        Assert.Contains("/ToUnicode", Encoding.ASCII.GetString(pdf)); Assert.True(pdf.Length > 10000); Assert.True(xlsx.Length > 5000);
        if (Environment.GetEnvironmentVariable("AMELI_REPORT_ARTIFACTS") is { Length: > 0 } path)
        { Directory.CreateDirectory(path); await File.WriteAllBytesAsync(Path.Combine(path, "ABI-verification.pdf"), pdf); await File.WriteAllBytesAsync(Path.Combine(path, "ABI-verification.xlsx"), xlsx); }
    }
    [Fact]
    public async Task ABI005_FailureDoesNotReturnPartialFileAndRetryRetainsSnapshot()
    {
        var report = await Service.ReportAsync(admin, new() { Channel = "Android" }, default);
        var writer = new SwitchWriter(); var exports = new AnalyticsExportService(Service, Snapshots, writer, NullLogger<AnalyticsExportService>.Instance);
        var request = new AnalyticsExportRequest { SnapshotId = report.SnapshotId };
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => exports.ExportAsync(admin, request, default)); Assert.Equal("export_failed", ex.Code);
        writer.Fail = false; var result = await exports.ExportAsync(admin, request, default); Assert.NotEmpty(result.Bytes);
        Assert.Equal("Android", Snapshots.Get(admin, report.SnapshotId).Filters.Channel);
    }
    private sealed class SwitchWriter : IAnalyticsReportWriter
    { public bool Fail = true; public byte[] Write(AnalyticsReportView r, string report, string format) => Fail ? throw new IOException("No space") : new AnalyticsReportWriter().Write(r, report, format); }
    [Fact]
    public async Task ABI005_SnapshotsAreRestrictedToTheirOwnerAndSession()
    {
        var report = await Service.ReportAsync(admin, new(), default);
        Assert.Throws<SecurityFault>(() => Snapshots.Get(new(admin.UserId, Guid.NewGuid()), report.SnapshotId));
        Assert.Throws<SecurityFault>(() => Snapshots.Get(new(Guid.NewGuid(), admin.SessionId), report.SnapshotId));
        cache.Compact(1); Assert.Throws<SecurityFault>(() => Snapshots.Get(admin, report.SnapshotId));
    }
    [Fact]
    public async Task ABI006_InvalidRangeIsRejectedAndClearRestoresToday()
    {
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ReportAsync(admin, new() { DateFrom = new(2026, 12, 2), DateTo = new(2026, 12, 1) }, default));
        Assert.Equal("invalid_range", ex.Code);
        var r = await Service.ReportAsync(admin, new() { DateFrom = new(2026, 11, 1), DateTo = new(2026, 11, 30), Channel = "Android" }, default);
        Assert.Equal("Android", r.Filters.Channel);
        var cleared = await Service.ReportAsync(admin, new(), default);
        Assert.Equal(new(2026, 12, 1), cleared.Filters.DateFrom); Assert.Equal(cleared.Filters.DateFrom, cleared.Filters.DateTo); Assert.Empty(cleared.Filters.Channel);
    }
    [Theory]
    [InlineData(Roles.Client)] [InlineData(Roles.Logistics)]
    public async Task ABI002_NonAdministratorsCannotAccessAggregatesOrExports(string role)
    {
        var user = new AppUser { RoleName = role }; db.Users.Add(user); await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ReportAsync(new(user.Id, Guid.NewGuid()), new(), default)); Assert.Equal(403, ex.Status);
    }
}
