using System.Data;
using System.Text.Json;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ameli.Api.Application;

public sealed class AnalyticsService(SecurityDbContext db, TimeProvider clock, IOptions<AnalyticsOptions> options,
    AnalyticsSnapshotStore snapshots)
{
    public static readonly TimeSpan BusinessOffset = TimeSpan.FromHours(-6);
    private static readonly string[] SaleStatuses = [OrderStatuses.Confirmed, OrderStatuses.Preparing, OrderStatuses.Shipped,
        OrderStatuses.LegacyShipped, OrderStatuses.Delivered];
    private sealed record Sale(CustomerOrder Order, List<CustomerOrderItem> Items, decimal Revenue, bool Returning);
    private sealed record Observation(string Species, string Dimension, string Value, long Volume, Guid Sample, bool Recommendation, bool Previous);

    public async Task RequireAdminAsync(Actor actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == actor.UserId && u.IsActive && u.RoleName == Roles.Administrator, ct))
            throw new SecurityFault("forbidden", "El análisis requiere una cuenta administradora activa.", 403);
    }
    private static DateTimeOffset Start(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), BusinessOffset);
    private static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(BusinessOffset).DateTime);
    private static decimal? Change(decimal current, decimal previous) => previous == 0 ? null : decimal.Round((current - previous) / previous * 100, 2);

    private AnalyticsFilters Validate(AnalyticsQuery query, DateTimeOffset now)
    {
        var today = Day(now);
        var from = query.DateFrom ?? today; var to = query.DateTo ?? today;
        if (to < from) throw new SecurityFault("invalid_range", "La fecha final debe ser igual o posterior a la inicial.");
        if (to.DayNumber - from.DayNumber > 365 || from.Year < 2000 || to >= new DateOnly(9999, 12, 30))
            throw new SecurityFault("invalid_range", "Usa un periodo de hasta 366 días, a partir del año 2000.");
        var channel = query.Channel?.Trim() ?? ""; var status = query.OrderStatus?.Trim() ?? "";
        var segment = query.Segment?.Trim() ?? ""; var species = query.Species?.Trim() ?? "";
        if (channel is not ("" or SalesChannels.Web or SalesChannels.Android or SalesChannels.Unknown)
            || (status.Length > 0 && !OrderStatuses.All.Contains(status)) || segment is not ("" or "new" or "returning")
            || (species.Length > 0 && species.Length > 40))
            throw new SecurityFault("invalid_filter", "Revisa el canal, estado, segmento o especie del reporte.");
        var days = to.DayNumber - from.DayNumber + 1;
        var previousFrom = from.AddDays(-days); var previousTo = from.AddDays(-1);
        var fullEnd = Start(to.AddDays(1));
        var effectiveEnd = fullEnd < now ? fullEnd : now;
        var elapsed = effectiveEnd > Start(from) ? effectiveEnd - Start(from) : TimeSpan.Zero;
        return new(from, to, previousFrom, previousTo, channel, status, segment, query.CategoryId, "", species,
            query.CompareSpecies, effectiveEnd.ToUniversalTime(), (Start(previousFrom) + elapsed).ToUniversalTime());
    }

    public async Task<AnalyticsReportView> ReportAsync(Actor actor, AnalyticsQuery query, CancellationToken ct)
    {
        await RequireAdminAsync(actor, ct);
        var now = clock.GetUtcNow(); var filters = Validate(query, now);
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).Select(c => new AnalyticsCategory(c.Id, c.Name)).ToListAsync(ct);
        if (filters.CategoryId.HasValue && !categories.Any(c => c.Id == filters.CategoryId))
            throw new SecurityFault("invalid_category", "La categoría seleccionada no existe.");
        filters = filters with { CategoryName = categories.FirstOrDefault(c => c.Id == filters.CategoryId)?.Name ?? "Todas" };
        var paid = db.Orders.AsNoTracking().Where(o => o.PaymentStatus == "Pagado" && SaleStatuses.Contains(o.Status));
        var firstPurchase = await paid.Where(o => o.CreatedAtUtc <= now).GroupBy(o => o.OwnerUserId)
            .Select(g => new { Owner = g.Key, First = g.Min(o => o.CreatedAtUtc) }).ToDictionaryAsync(x => x.Owner, x => x.First, ct);
        var begin = Start(filters.PreviousFrom).ToUniversalTime();
        var end = filters.DataEndUtc;
        var orderQuery = paid.Where(o => o.CreatedAtUtc >= begin && o.CreatedAtUtc < end);
        if (filters.Channel.Length > 0) orderQuery = orderQuery.Where(o => o.Channel == filters.Channel);
        if (filters.OrderStatus.Length > 0)
            orderQuery = filters.OrderStatus == OrderStatuses.Shipped
                ? orderQuery.Where(o => o.Status == OrderStatuses.Shipped || o.Status == OrderStatuses.LegacyShipped)
                : orderQuery.Where(o => o.Status == filters.OrderStatus);
        var orders = await orderQuery.ToListAsync(ct);
        var orderIds = orders.Select(o => o.Id).ToArray();
        var items = await db.OrderItems.AsNoTracking().Where(x => orderIds.Contains(x.OrderId)).ToListAsync(ct);
        var productQuery = db.BaseProducts.AsNoTracking().Where(p => p.IsActive);
        if (filters.CategoryId.HasValue) productQuery = productQuery.Where(p => p.CategoryId == filters.CategoryId);
        if (filters.Species.Length > 0) productQuery = productQuery.Where(p => p.Species == filters.Species || p.Species == ProductSpecies.All);
        var products = await productQuery.OrderBy(p => p.Name).Select(p => new BaseProduct
        { Id = p.Id, Revision = p.Revision, Sku = p.Sku, Name = p.Name, StockQuantity = p.StockQuantity, MinimumStock = p.MinimumStock, CreatedAtUtc = p.CreatedAtUtc }).ToListAsync(ct);
        var recQuery = db.RecommendationObservations.AsNoTracking().Where(r => r.OccurredAtUtc >= begin && r.OccurredAtUtc < end);
        if (filters.CategoryId.HasValue) recQuery = recQuery.Where(r => r.CategoryId == filters.CategoryId);
        if (filters.Species.Length > 0) recQuery = recQuery.Where(r => r.Species == filters.Species);
        if (filters.Channel.Length > 0) recQuery = recQuery.Where(r => r.Channel == filters.Channel);
        var recommendationsAvailable = filters.OrderStatus.Length == 0;
        var recs = recommendationsAvailable ? await recQuery.ToListAsync(ct) : [];
        if (tx is not null) await tx.CommitAsync(ct);

        List<Sale> Slices(DateTimeOffset start, DateTimeOffset finish)
        {
            var grouped = items.ToLookup(x => x.OrderId);
            var result = new List<Sale>();
            foreach (var order in orders.Where(o => o.CreatedAtUtc >= start && o.CreatedAtUtc < finish))
            {
                var returning = firstPurchase.GetValueOrDefault(order.OwnerUserId, order.CreatedAtUtc) < start;
                if (filters.Segment == "returning" && !returning || filters.Segment == "new" && returning) continue;
                var allLines = grouped[order.Id].ToList();
                var selected = allLines.Where(i => (!filters.CategoryId.HasValue || i.CategoryId == filters.CategoryId)
                    && (filters.Species.Length == 0 || i.Species == filters.Species)).ToList();
                if (selected.Count == 0) continue;
                var total = allLines.Sum(i => i.UnitPrice * i.Quantity);
                var revenue = selected.Count == allLines.Count ? order.Total
                    : total > 0 ? decimal.Round(order.Total * selected.Sum(i => i.UnitPrice * i.Quantity) / total, 2) : 0;
                result.Add(new(order, selected, revenue, returning));
            }
            return result;
        }
        var current = Slices(Start(filters.DateFrom), filters.DataEndUtc);
        var previous = Slices(Start(filters.PreviousFrom), filters.PreviousDataEndUtc);
        SalesMetrics Metrics(List<Sale> sales) => new(sales.Sum(s => s.Revenue), sales.Count,
            sales.Count == 0 ? 0 : decimal.Round(sales.Sum(s => s.Revenue) / sales.Count, 2), sales.Sum(s => s.Items.Sum(i => (long)i.Quantity)));
        var metrics = Metrics(current); var prior = Metrics(previous);
        var days = current.GroupBy(s => Day(s.Order.CreatedAtUtc)).OrderBy(g => g.Key)
            .Select(g => new SalesDay(g.Key, g.Sum(s => s.Revenue), g.Count(), g.Sum(s => s.Items.Sum(i => (long)i.Quantity)))).ToArray();
        var dashboard = new SalesDashboard(metrics, prior, Change(metrics.Sales, prior.Sales), days,
            current.Count == 0 ? "Sin ventas para el periodo" : "Ventas pagadas y confirmadas; se excluyen cancelaciones.");
        var owners = current.GroupBy(s => s.Order.OwnerUserId).ToArray();
        var returningCount = owners.Count(g => g.First().Returning);
        var recurrence = owners.Count(g => g.First().Returning || g.Count() > 1);
        var cohorts = current.GroupBy(s => s.Returning).OrderBy(g => g.Key).Select(g =>
        {
            var count = g.Select(s => s.Order.OwnerUserId).Distinct().Count(); var spent = g.Sum(s => s.Revenue);
            return new PurchaseCohort(g.Key ? "Recurrentes" : "Nuevos", count, g.Count(), spent,
                decimal.Round((decimal)g.Count() / count, 2), decimal.Round(spent / count, 2));
        }).ToArray();
        var preferred = current.SelectMany(s => s.Items.Select(i => new { Item = i, s.Order.Id, Revenue =
            s.Items.Sum(x => x.UnitPrice * x.Quantity) > 0 ? s.Revenue * (i.UnitPrice * i.Quantity) / s.Items.Sum(x => x.UnitPrice * x.Quantity) : 0 }))
            .GroupBy(x => x.Item.ProductId).Select(g => new PreferredProduct(g.Key, g.First().Item.ProductName,
                g.Sum(x => (long)x.Item.Quantity), g.Select(x => x.Id).Distinct().Count(), decimal.Round(g.Sum(x => x.Revenue), 2)))
            .OrderByDescending(x => x.Units).ThenBy(x => x.Name).ToArray();
        var purchases = new PurchaseAnalysis(owners.Length, owners.Length - returningCount, returningCount,
            owners.Length == 0 ? 0 : decimal.Round((decimal)current.Count / owners.Length, 2), metrics.Sales,
            owners.Length == 0 ? 0 : decimal.Round(metrics.Sales / owners.Length, 2),
            owners.Length == 0 ? 0 : decimal.Round(100m * recurrence / owners.Length, 2), cohorts, preferred,
            current.Count == 0 ? "Sin coincidencias para los filtros seleccionados." : "Datos agregados; no se incluyen nombres, correos ni direcciones de clientes.");
        var inventory = products.Select(p =>
        {
            var createdDay = p.CreatedAtUtc == default ? filters.DateFrom : Day(p.CreatedAtUtc);
            var startDay = filters.DateFrom > createdDay ? filters.DateFrom : createdDay;
            var stopDay = filters.DateTo.AddDays(1) < Day(now) ? filters.DateTo.AddDays(1) : Day(now);
            var demand = current.SelectMany(s => s.Items.Where(i => i.ProductId == p.Id)
                .Select(i => new { Date = Day(s.Order.CreatedAtUtc), i.Quantity })).GroupBy(x => x.Date)
                .ToDictionary(g => g.Key, g => g.Sum(x => (long)x.Quantity));
            var history = Enumerable.Range(0, Math.Max(0, stopDay.DayNumber - startDay.DayNumber))
                .Select(offset => demand.GetValueOrDefault(startDay.AddDays(offset))).ToArray();
            return InventoryForecast.Evaluate(p, history, Day(now), options.Value);
        }).ToArray();
        var report = new AnalyticsReportView(Guid.NewGuid(), filters, now,
            current.Count == 0 ? null : current.Max(s => s.Order.UpdatedAtUtc), dashboard, purchases,
            Trends(current, previous, recs, filters), inventory, categories, options.Value.MinimumTrendSamples,
            options.Value.AccuracyTargetPercent, recommendationsAvailable, current.Concat(previous).Any(s => s.Items.Any(i => !i.DimensionsCapturedAtSale)),
            "Fechas en Costa Rica (UTC-6). Comparación con igual cantidad de días y tiempo transcurrido. " +
            "Ventas: total pagado con impuestos y descuentos; categoría/especie prorratean el total por importe de línea. " +
            "Clientes nuevos: primera compra histórica dentro del periodo; recurrentes: con compras anteriores. " +
            "Recurrencia: clientes con compras previas o varias compras en el periodo. " +
            "Colores múltiples: una atribución por color; cada porcentaje usa la base de su especie y dimensión. " +
            "Inventario: stock actual, media móvil de hasta 14 días completos y validación WAPE de 14 días posteriores, sin usar datos futuros. " +
            "Las recomendaciones no tienen estado de pedido; su métrica no está disponible al filtrar un estado. " +
            "Los atributos de pedidos anteriores a esta actualización se recuperan del catálogo al migrar; no certifican el atributo original de la venta.");
        snapshots.Save(actor, report);
        return report;
    }

    private List<DemandTrend> Trends(List<Sale> current, List<Sale> previous, List<RecommendationObservation> recs, AnalyticsFilters filters)
    {
        var observations = new List<Observation>();
        void Add(string species, string size, string material, string style, string colorsJson, string category,
            long volume, Guid sample, bool recommendation, bool prior)
        {
            var dims = new List<(string, string)> { ("Talla", size), ("Material", material), ("Estilo", style), ("Categoría", category) };
            string[] colors;
            try { colors = JsonSerializer.Deserialize<string[]>(colorsJson) ?? []; } catch (JsonException) { colors = []; }
            dims.AddRange(colors.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).Select(c => ("Color", c)));
            foreach (var (dimension, value) in dims.Where(d => !string.IsNullOrWhiteSpace(d.Item2)))
                observations.Add(new(string.IsNullOrWhiteSpace(species) ? "No registrada" : species, dimension, value.Trim(), volume, sample, recommendation, prior));
        }
        foreach (var (sales, prior) in new[] { (current, false), (previous, true) })
            foreach (var sale in sales) foreach (var i in sale.Items)
                Add(i.Species, i.Size, i.Material, i.Style, i.ColorsJson, i.CategoryName, i.Quantity, sale.Order.Id, false, prior);
        foreach (var rec in recs)
        {
            var prior = rec.OccurredAtUtc < Start(filters.DateFrom);
            var start = Start(prior ? filters.PreviousFrom : filters.DateFrom);
            if (prior && rec.OccurredAtUtc >= filters.PreviousDataEndUtc) continue;
            var returning = rec.CustomerFirstPurchaseAtUtc.HasValue && rec.CustomerFirstPurchaseAtUtc < start;
            if (filters.Segment == "new" && returning || filters.Segment == "returning" && !returning) continue;
            Add(rec.Species, rec.Size, rec.Material, rec.Style, rec.ColorsJson, rec.CategoryName, 1, rec.BatchId, true, prior);
        }
        var bases = observations.Where(x => !x.Previous).GroupBy(x => (x.Species, x.Dimension))
            .ToDictionary(g => g.Key, g => (Sales: g.Where(x => !x.Recommendation).Sum(x => x.Volume), Recs: g.Where(x => x.Recommendation).Sum(x => x.Volume)));
        return observations.GroupBy(x => (x.Species, x.Dimension, x.Value)).Select(g =>
        {
            var sales = g.Where(x => !x.Previous && !x.Recommendation).Sum(x => x.Volume);
            var old = g.Where(x => x.Previous && !x.Recommendation).Sum(x => x.Volume);
            var recommendations = g.Where(x => !x.Previous && x.Recommendation).Sum(x => x.Volume);
            var oldRecs = g.Where(x => x.Previous && x.Recommendation).Sum(x => x.Volume);
            var samples = g.Where(x => !x.Previous && !x.Recommendation).Select(x => x.Sample).Distinct().Count();
            var recSamples = g.Where(x => !x.Previous && x.Recommendation).Select(x => x.Sample).Distinct().Count();
            var basis = bases.GetValueOrDefault((g.Key.Species, g.Key.Dimension));
            return new DemandTrend(g.Key.Species, g.Key.Dimension, g.Key.Value, sales, old, recommendations, oldRecs,
                Change(sales, old), basis.Sales, basis.Recs, basis.Sales == 0 ? 0 : decimal.Round(100m * sales / basis.Sales, 2),
                basis.Recs == 0 ? 0 : decimal.Round(100m * recommendations / basis.Recs, 2), samples, recSamples,
                samples < options.Value.MinimumTrendSamples && recSamples < options.Value.MinimumTrendSamples);
        }).OrderBy(x => x.Dimension).ThenBy(x => x.Species).ThenByDescending(x => x.Units).ThenBy(x => x.Value).ToList();
    }

    public async Task<PurchaseDraftView> CreatePurchaseDraftAsync(Actor actor, PurchaseDraftRequest request, CancellationToken ct)
    {
        await RequireAdminAsync(actor, ct);
        var report = snapshots.Get(actor, request.SnapshotId);
        var risk = report.Inventory.SingleOrDefault(x => x.ProductId == request.ProductId)
            ?? throw new SecurityFault("product_unavailable", "El producto no está en el reporte.", 404);
        if (risk.Risk != "Quiebre" || risk.SuggestedQuantity <= 0)
            throw new SecurityFault("unnecessary_order", "No hay una compra de reposición justificada para este producto.", 409);
        if (risk.RequiresHumanReview && !request.ReviewAcknowledged)
            throw new SecurityFault("human_review_required", "La exactitud es baja o no está validada. Confirma la revisión humana antes de crear la orden.", 409);
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var existing = await db.InventoryPurchaseDrafts.SingleOrDefaultAsync(d => d.SnapshotId == report.SnapshotId && d.ProductId == risk.ProductId, ct);
        if (existing is not null) return DraftView(existing);
        var product = await db.BaseProducts.SingleOrDefaultAsync(p => p.Id == risk.ProductId && p.IsActive, ct)
            ?? throw new SecurityFault("product_unavailable", "El producto ya no está activo.", 409);
        if (product.Revision != risk.ProductRevision || product.StockQuantity != risk.Stock || Day(clock.GetUtcNow()) != Day(report.UpdatedAtUtc))
            throw new SecurityFault("inventory_changed", "El inventario cambió. Actualiza el reporte y revisa la sugerencia.", 409);
        var draft = new InventoryPurchaseDraft { SnapshotId = report.SnapshotId, ProductId = product.Id, ProductName = product.Name,
            Quantity = risk.SuggestedQuantity, CreatedByUserId = actor.UserId, HumanReviewed = request.ReviewAcknowledged,
            ValidatedAccuracyPercent = risk.ValidatedAccuracyPercent, CreatedAtUtc = clock.GetUtcNow() };
        db.InventoryPurchaseDrafts.Add(draft); await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return DraftView(draft);
    }
    private static PurchaseDraftView DraftView(InventoryPurchaseDraft d) => new(d.Id, d.ProductId, d.ProductName, d.Quantity, d.HumanReviewed, d.CreatedAtUtc, d.Status);
}
