using System.Text.Json;
using Ameli.Api.Domain;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ameli.Api.Application;

public sealed partial class SupplyService
{
    public Task<DemandForecastView> ForecastAsync(Actor actor, DemandForecastRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "inventory_forecast", "demand_projections", request.ProductId, origin, async user =>
        {
            Validate(request);
            var product = await db.BaseProducts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.ProductId, ct)
                ?? throw new SecurityFault("product_not_found", "Producto no encontrado.", 404);
            var firstDay = Today.AddDays(-730);
            if (product.CreatedAtUtc != default)
            {
                var created = DateOnly.FromDateTime(product.CreatedAtUtc.ToOffset(AnalyticsService.BusinessOffset).DateTime);
                if (created > firstDay) firstDay = created;
            }
            if (firstDay > Today) firstDay = Today;
            var historyStart = new DateTimeOffset(firstDay.ToDateTime(TimeOnly.MinValue), AnalyticsService.BusinessOffset);
            var until = new DateTimeOffset(Today.ToDateTime(TimeOnly.MinValue), AnalyticsService.BusinessOffset);
            var sales = await (from line in db.OrderItems.AsNoTracking()
                               join order in db.Orders.AsNoTracking() on line.OrderId equals order.Id
                               where line.ProductId == product.Id && order.PaymentStatus == "Pagado"
                                   && (order.Status == OrderStatuses.Confirmed || order.Status == OrderStatuses.Preparing
                                       || order.Status == OrderStatuses.Shipped || order.Status == OrderStatuses.LegacyShipped || order.Status == OrderStatuses.Delivered)
                                   && order.CreatedAtUtc >= historyStart && order.CreatedAtUtc < until
                               select new { order.CreatedAtUtc, line.Quantity }).ToListAsync(ct);
            var byDay = sales.GroupBy(s => DateOnly.FromDateTime(s.CreatedAtUtc.ToOffset(AnalyticsService.BusinessOffset).DateTime))
                .ToDictionary(g => g.Key, g => g.Sum(s => (long)s.Quantity));
            var history = Enumerable.Range(0, Today.DayNumber - firstDay.DayNumber).Select(i => byDay.GetValueOrDefault(firstDay.AddDays(i))).ToArray();
            var result = SeasonalDemandForecast.Evaluate(product, history, firstDay, Today, request.HorizonDays, Now);
            if (!product.IsActive || !await db.Suppliers.AnyAsync(s => s.Id == product.SupplierId && s.IsActive, ct)
                || !await db.Categories.AnyAsync(c => c.Id == product.CategoryId && c.IsActive, ct))
                result = result with { PurchaseUrl = "", Message = result.Message + " Activa el producto, su categoría y su proveedor antes de iniciar una compra." };
            db.DemandProjections.Add(new DemandProjection { Id = result.Id, ProductId = product.Id, ProductRevision = product.Revision,
                OwnerUserId = actor.UserId, SessionId = actor.SessionId, GeneratedAtUtc = result.GeneratedAtUtc,
                HorizonDays = result.HorizonDays, AvailableStock = product.StockQuantity, ResultJson = Json(result) });
            Log(actor, user, result.HasStockoutAlert ? "inventory_stockout_alert" : "inventory_forecast", "demand_projections", result.Id, origin,
                after: Json(new { product.Id, result.HorizonDays, result.EstimatedDemand, result.AccuracyPercent, result.SuggestedQuantity, result.HasStockoutAlert }));
            return result;
        }, ct);

    private async Task<(DemandProjection Projection, DemandForecastView Result)> ForecastForOrder(Actor actor, Guid id, CancellationToken ct)
    {
        var projection = await db.DemandProjections.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id && p.OwnerUserId == actor.UserId && p.SessionId == actor.SessionId, ct)
            ?? throw new SecurityFault("forecast_unavailable", "La predicción no pertenece a esta sesión.", 404);
        if (projection.GeneratedAtUtc < Now.AddMinutes(-15)) throw new SecurityFault("forecast_expired", "La predicción expiró. Actualízala antes de iniciar una orden.", 409);
        var result = JsonSerializer.Deserialize<DemandForecastView>(projection.ResultJson)
            ?? throw new SecurityFault("forecast_unavailable", "La predicción no está disponible.", 409);
        var product = await db.BaseProducts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projection.ProductId, ct);
        if (product is null || product.Revision != projection.ProductRevision || product.StockQuantity != projection.AvailableStock)
            throw new SecurityFault("forecast_stale", "Las existencias o el producto cambiaron. Actualiza la predicción y revisa la cantidad.", 409);
        return (projection, result);
    }
    public async Task<PurchaseOrderOptions> PurchaseOptionsAsync(Actor actor, Guid? forecastId, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct);
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ToListAsync(ct);
        var products = await (from p in db.BaseProducts.AsNoTracking()
                              join s in db.Suppliers.AsNoTracking() on p.SupplierId equals s.Id
                              join c in db.Categories.AsNoTracking() on p.CategoryId equals c.Id
                              where p.IsActive && s.IsActive && c.IsActive
                              orderby p.Name
                              select new PurchaseProductOption(p.Id, p.SupplierId, p.Sku, p.Name, p.UnitCost, p.StockQuantity)).ToListAsync(ct);
        var forecast = forecastId.HasValue ? (await ForecastForOrder(actor, forecastId.Value, ct)).Result : null;
        return new(suppliers.Select(View).ToArray(), products, Today, forecast);
    }
    private async Task<PurchaseOrderView> PurchaseView(PurchaseOrder order, CancellationToken ct)
    {
        var supplier = JsonSerializer.Deserialize<PurchaseSupplierSnapshot>(order.SupplierSnapshotJson)
            ?? throw new InvalidOperationException("La copia histórica del proveedor está incompleta.");
        var lines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == order.Id).OrderBy(l => l.Sku)
            .Select(l => new PurchaseOrderLineView(l.ProductId, l.Sku, l.ProductName, l.Quantity, l.UnitCost, l.Quantity * l.UnitCost, l.ReceivedQuantity)).ToListAsync(ct);
        // Neither contact details nor product names are resolved from the current catalog.
        return new(order.Id, order.Revision, order.Number, order.Status, order.ExpectedDate, order.Total, supplier,
            lines, order.CreatedAtUtc, order.CreatedByName, order.UpdatedAtUtc, order.CancellationReason, order.SourceForecastId,
            order.HumanReviewed, order.ApprovedAtUtc, order.SentAtUtc, order.ApprovedByUserId, order.ApprovedByName);
    }
    public async Task<PurchaseOrderView> PurchaseAsync(Actor actor, Guid id, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct);
        var order = await db.PurchaseOrders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw new SecurityFault("purchase_not_found", "Orden de compra no encontrada.", 404);
        return await PurchaseView(order, ct);
    }
    public async Task<PagedResult<PurchaseOrderView>> PurchasesAsync(Actor actor, PurchaseOrderQuery query, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct); Validate(query);
        if (!string.IsNullOrEmpty(query.Status) && !PurchaseOrderStatuses.All.Contains(query.Status)) throw new SecurityFault("invalid_status", "Estado de compra inválido.");
        var rows = db.PurchaseOrders.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search)) { var text = query.Search.Trim(); rows = rows.Where(o => o.Number.Contains(text)); }
        if (query.SupplierId.HasValue) rows = rows.Where(o => o.SupplierId == query.SupplierId);
        if (!string.IsNullOrEmpty(query.Status)) rows = rows.Where(o => o.Status == query.Status);
        var total = await rows.CountAsync(ct); var items = await rows.OrderByDescending(o => o.CreatedAtUtc).ThenBy(o => o.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);
        var result = new List<PurchaseOrderView>(); foreach (var item in items) result.Add(await PurchaseView(item, ct));
        return new(result, total, query.Page, query.PageSize);
    }
    public Task<PurchaseOrderView> CreatePurchaseAsync(Actor actor, PurchaseOrderCreateRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "purchase_create", "purchase_orders", null, origin, async user =>
        {
            var errors = ValidationErrors(request);
            if (request.RequestId == Guid.Empty) errors["RequestId"] = ["Falta la referencia de solicitud."];
            if (request.ExpectedDate < Today) errors["ExpectedDate"] = ["La fecha esperada debe ser hoy o posterior."];
            var lines = request.Lines ?? [];
            if (lines.Length is < 1 or > 100) errors["Lines"] = ["Incluye entre 1 y 100 productos."];
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i] is null) { errors[$"Lines[{i}]"] = ["La línea está incompleta."]; continue; }
                foreach (var error in ValidationErrors(lines[i], $"Lines[{i}].")) errors[error.Key] = error.Value;
                if (lines[i].UnitCost.HasValue && decimal.Round(lines[i].UnitCost!.Value, 2) != lines[i].UnitCost)
                    errors[$"Lines[{i}].UnitCost"] = ["El costo admite como máximo dos decimales."];
                if (lines[i].ProductId.HasValue && lines.Take(i).Any(l => l?.ProductId == lines[i].ProductId))
                    errors[$"Lines[{i}].ProductId"] = ["El producto está repetido; ajusta su cantidad en una sola línea."];
            }
            if (errors.Count > 0) throw Fields("Completa los datos obligatorios de la orden.", errors);
            var fingerprint = Fingerprint(new { request.SupplierId, request.ExpectedDate, request.SourceForecastId, request.ReviewAcknowledged,
                Lines = lines.OrderBy(l => l.ProductId).Select(l => new { l.ProductId, l.Quantity, l.UnitCost }).ToArray() });
            var existing = await db.PurchaseOrders.SingleOrDefaultAsync(o => o.CreatedByUserId == actor.UserId && o.RequestId == request.RequestId, ct);
            if (existing is not null)
            {
                if (existing.Fingerprint != fingerprint) throw new SecurityFault("request_conflict", "La referencia ya corresponde a otra orden de compra.", 409);
                return await PurchaseView(existing, ct);
            }
            var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.SupplierId && s.IsActive, ct)
                ?? throw Fields("Selecciona un proveedor activo.", new() { ["SupplierId"] = ["El proveedor no existe o está Inactivo."] }, "supplier_unavailable", 409);
            var productIds = lines.Select(l => l.ProductId!.Value).ToArray();
            var products = await db.BaseProducts.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            var categories = await db.Categories.AsNoTracking().Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct);
            for (var i = 0; i < lines.Length; i++)
                if (!products.TryGetValue(lines[i].ProductId!.Value, out var product) || !product.IsActive || !categories.Contains(product.CategoryId) || product.SupplierId != supplier.Id)
                    errors[$"Lines[{i}].ProductId"] = ["Selecciona un producto activo, de categoría activa y del proveedor elegido."];
            if (errors.Count > 0) throw Fields("Hay productos no disponibles para esta orden.", errors, "product_unavailable", 409);
            if (request.SourceForecastId.HasValue)
            {
                var source = await ForecastForOrder(actor, request.SourceForecastId.Value, ct);
                if (!productIds.Contains(source.Projection.ProductId)) throw Fields("Incluye el producto de la predicción.", new() { ["Lines"] = ["La predicción corresponde a otro producto."] });
                if (source.Result.SuggestedQuantity <= 0) throw new SecurityFault("unnecessary_purchase", "Esta predicción no justifica una reposición.", 409);
                if (source.Result.RequiresHumanReview && !request.ReviewAcknowledged)
                    throw Fields("Revisa la predicción de confianza Baja antes de crear la orden.", new() { ["ReviewAcknowledged"] = ["La revisión humana es obligatoria."] }, "human_review_required", 409);
            }
            var order = new PurchaseOrder
            {
                RequestId = request.RequestId, Fingerprint = fingerprint, SupplierId = supplier.Id,
                SupplierSnapshotJson = Json(new PurchaseSupplierSnapshot(supplier.Id, supplier.Name, supplier.Email, supplier.Phone, supplier.Address, supplier.ContactName)),
                ExpectedDate = request.ExpectedDate!.Value, Total = lines.Sum(l => decimal.Round(l.Quantity!.Value * l.UnitCost!.Value, 2)),
                CreatedByUserId = user.Id, CreatedByName = user.Name, CreatedAtUtc = Now, UpdatedAtUtc = Now,
                SourceForecastId = request.SourceForecastId, HumanReviewed = request.ReviewAcknowledged
            };
            order.Number = "OC-" + order.Id.ToString("N").ToUpperInvariant();
            db.PurchaseOrders.Add(order);
            var savedLines = lines.Select(l => new PurchaseOrderLine { PurchaseOrderId = order.Id, ProductId = l.ProductId!.Value,
                Sku = products[l.ProductId.Value].Sku, ProductName = products[l.ProductId.Value].Name, Quantity = l.Quantity!.Value, UnitCost = l.UnitCost!.Value }).ToArray();
            db.PurchaseOrderLines.AddRange(savedLines);
            Log(actor, user, "purchase_create", "purchase_orders", order.Id, origin,
                after: Json(new { order.Number, order.Status, order.SupplierId, order.SupplierSnapshotJson, order.ExpectedDate, order.Total, Lines = savedLines.Length, LinesDigest = Fingerprint(savedLines.Select(l => new { l.ProductId, l.Quantity, l.UnitCost })) }));
            // Return the staged lines without saving early: the order, audit and lines commit together.
            return new PurchaseOrderView(order.Id, order.Revision, order.Number, order.Status, order.ExpectedDate, order.Total,
                JsonSerializer.Deserialize<PurchaseSupplierSnapshot>(order.SupplierSnapshotJson)!,
                savedLines.OrderBy(l => l.Sku).Select(l => new PurchaseOrderLineView(l.ProductId, l.Sku, l.ProductName, l.Quantity, l.UnitCost, l.Quantity * l.UnitCost, 0)).ToArray(),
                order.CreatedAtUtc, order.CreatedByName, order.UpdatedAtUtc, "", order.SourceForecastId, order.HumanReviewed,
                order.ApprovedAtUtc, order.SentAtUtc, order.ApprovedByUserId, order.ApprovedByName);
        }, ct);
    public Task<PurchaseOrderView> CancelPurchaseAsync(Actor actor, Guid id, PurchaseOrderCancelRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "purchase_cancel", "purchase_orders", id, origin, async user =>
        {
            request.Reason = request.Reason?.Trim() ?? ""; Validate(request);
            if (!request.Confirmed) throw Fields("Confirma la cancelación.", new() { ["Confirmed"] = ["La confirmación es obligatoria."] });
            var order = await db.PurchaseOrders.SingleOrDefaultAsync(o => o.Id == id, ct)
                ?? throw new SecurityFault("purchase_not_found", "Orden no encontrada.", 404);
            if (order.Status == PurchaseOrderStatuses.Cancelled) return await PurchaseView(order, ct);
            Revision(request.Revision, order.Revision);
            if (!PurchaseOrderStatuses.Open.Contains(order.Status)) throw new SecurityFault("purchase_not_open", "La orden ya está completa y no se puede cancelar.", 409);
            var before = Json(new { order.Number, order.Status });
            order.Status = PurchaseOrderStatuses.Cancelled; order.CancellationReason = request.Reason; order.UpdatedAtUtc = Now; order.Revision = Guid.NewGuid();
            Log(actor, user, "purchase_cancel", "purchase_orders", id, origin, before: before, after: Json(new { order.Number, order.Status, order.CancellationReason }));
            return await PurchaseView(order, ct);
        }, ct);
    public Task<PurchaseOrderView> ApproveAndSendPurchaseAsync(Actor actor, Guid id, PurchaseOrderApproveRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "purchase_approve_send", "purchase_orders", id, origin, async user =>
        {
            var order = await db.PurchaseOrders.SingleOrDefaultAsync(o => o.Id == id, ct)
                ?? throw new SecurityFault("purchase_not_found", "Orden no encontrada.", 404);
            if (order.Status == PurchaseOrderStatuses.Cancelled)
                throw new SecurityFault("purchase_cancelled", "La orden cancelada no se puede aprobar ni enviar.", 409);
            if (order.Status is PurchaseOrderStatuses.Approved or PurchaseOrderStatuses.PartiallyReceived or PurchaseOrderStatuses.Received)
                return await PurchaseView(order, ct);
            if (order.Status != PurchaseOrderStatuses.Draft)
                throw new SecurityFault("purchase_invalid_state", "Solo las órdenes en Borrador pueden aprobarse y enviarse.", 409);

            Validate(request);
            if (!request.Confirmed)
                throw Fields("Confirma la aprobación y envío.", new() { ["Confirmed"] = ["La confirmación es obligatoria."] });
            Revision(request.Revision, order.Revision);

            var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == order.SupplierId, ct);
            if (supplier is null || !supplier.IsActive)
                throw Fields("Selecciona un proveedor activo.", new() { ["SupplierId"] = ["El proveedor no existe o está Inactivo."] }, "supplier_unavailable", 409);

            var lines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).OrderBy(l => l.Sku).ToListAsync(ct);
            var errors = new Dictionary<string, string[]>();
            if (lines.Count == 0)
                errors["Lines"] = ["Incluye al menos una línea válida antes de aprobar la orden."];

            var productIds = lines.Select(l => l.ProductId).Distinct().ToArray();
            var products = await db.BaseProducts.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Quantity < 1) errors[$"Lines[{i}].Quantity"] = ["La cantidad debe ser igual o mayor a 1."];
                if (line.UnitCost <= 0 || decimal.Round(line.UnitCost, 2) != line.UnitCost)
                    errors[$"Lines[{i}].UnitCost"] = ["El costo unitario debe ser mayor a cero y con máximo dos decimales."];
                if (!products.TryGetValue(line.ProductId, out var product) || !product.IsActive)
                    errors[$"Lines[{i}].ProductId"] = ["El producto está Inactivo o ya no está disponible para compra."];
            }
            if (errors.Count > 0) throw Fields("Hay líneas de compra que requieren corrección.", errors, "purchase_invalid_lines", 409);

            var before = Json(new { order.Number, order.Status, order.ApprovedAtUtc, order.SentAtUtc, order.ApprovedByUserId, order.ApprovedByName });
            order.Status = PurchaseOrderStatuses.Approved;
            order.ApprovedByUserId = user.Id;
            order.ApprovedByName = user.Name;
            order.ApprovedAtUtc = Now;
            order.SentAtUtc = Now;
            order.UpdatedAtUtc = Now;
            order.Revision = Guid.NewGuid();
            Log(actor, user, "purchase_approve_send", "purchase_orders", id, origin,
                before: before,
                after: Json(new { order.Number, order.Status, order.ApprovedByUserId, order.ApprovedByName, order.ApprovedAtUtc, order.SentAtUtc }));
            return await PurchaseView(order, ct);
        }, ct);

    public Task<PurchaseOrderReceptionResult> ReceivePurchaseAsync(Actor actor, Guid id, PurchaseOrderReceiveRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change<PurchaseOrderReceptionResult>(actor, "purchase_receive", "purchase_orders", id, origin, async user =>
        {
            request.SupplierDocument = (request.SupplierDocument ?? "").Trim();
            Validate(request);
            if (!request.Confirmed)
                throw Fields("Confirma la recepción.", new() { ["Confirmed"] = ["La confirmación es obligatoria."] });
            if (request.ReceptionDate > Today)
                throw Fields("La fecha de recepción no puede ser futura.", new() { ["ReceptionDate"] = ["Ingresa una fecha válida."] });

            var order = await db.PurchaseOrders.SingleOrDefaultAsync(o => o.Id == id, ct)
                ?? throw new SecurityFault("purchase_not_found", "Orden no encontrada.", 404);

            var normalizedDocument = request.SupplierDocument.ToUpperInvariant();
            var existingReception = await db.PurchaseOrderReceptions.AsNoTracking().SingleOrDefaultAsync(r => r.SupplierDocument == normalizedDocument, ct);
            if (existingReception is not null)
            {
                var existingOrder = await db.PurchaseOrders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == existingReception.PurchaseOrderId, ct);
                if (existingReception.PurchaseOrderId != id)
                    throw Fields("Este documento de proveedor ya existe.", new() { ["SupplierDocument"] = [$"Documento ya registrado en la orden {existingOrder?.Number ?? "desconocida"} el {existingReception.ReceptionDate:yyyy-MM-dd}."] }, "supplier_document_duplicate", 409);
                var view = await PurchaseView(order, ct);
                return new PurchaseOrderReceptionResult(view, true, existingReception.SupplierDocument, existingReception.RegisteredAtUtc,
                    $"Documento ya registrado para esta orden el {existingReception.ReceptionDate:yyyy-MM-dd}. No se duplicaron entradas de inventario.");
            }

            Revision(request.Revision, order.Revision);
            if (order.Status == PurchaseOrderStatuses.Cancelled)
                throw new SecurityFault("purchase_cancelled", "La orden cancelada no se puede recibir.", 409);
            if (order.Status == PurchaseOrderStatuses.Draft)
                throw new SecurityFault("purchase_not_approved", "Aprueba y envía la orden antes de registrar la recepción.", 409);
            if (order.Status == PurchaseOrderStatuses.Received)
                throw new SecurityFault("purchase_already_received", "La orden ya fue recibida por completo.", 409);

            if (request.Lines is null || request.Lines.Length == 0)
                throw Fields("Incluye las cantidades recibidas.", new() { ["Lines"] = ["Registra al menos una línea de recepción."] });

            var orderLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).OrderBy(l => l.Sku).ToListAsync(ct);
            var linesByProduct = request.Lines.Where(l => l?.ProductId.HasValue == true)
                .GroupBy(l => l.ProductId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.QuantityReceived ?? 0));

            var errors = new Dictionary<string, string[]>();
            var lineIndex = request.Lines.Select((line, index) => new { line, index }).Where(x => x.line?.ProductId.HasValue == true)
                .GroupBy(x => x.line!.ProductId!.Value).ToDictionary(g => g.Key, g => g.First().index);
            var hasReceipt = false;
            foreach (var line in orderLines)
            {
                var received = linesByProduct.GetValueOrDefault(line.ProductId);
                if (received < 0)
                    errors[$"Lines[{lineIndex.GetValueOrDefault(line.ProductId, 0)}].QuantityReceived"] = ["La cantidad recibida no puede ser negativa."];
                var pending = line.Quantity - line.ReceivedQuantity;
                if (received > pending)
                    errors[$"Lines[{lineIndex.GetValueOrDefault(line.ProductId, 0)}].QuantityReceived"] = ["La cantidad supera las unidades pendientes. Corrige la línea o solicita autorización administrativa."];
                if (received > 0) hasReceipt = true;
            }
            foreach (var requestLine in request.Lines.Select((line, index) => new { line, index }))
            {
                if (requestLine.line is null) continue;
                foreach (var error in ValidationErrors(requestLine.line, $"Lines[{requestLine.index}].")) errors[error.Key] = error.Value;
                if (requestLine.line.ProductId.HasValue && orderLines.All(l => l.ProductId != requestLine.line.ProductId.Value))
                    errors[$"Lines[{requestLine.index}].ProductId"] = ["La línea no pertenece a esta orden de compra."];
            }
            if (!hasReceipt)
                errors["Lines"] = ["Registra una cantidad recibida mayor a cero en al menos una línea."];
            if (errors.Count > 0) throw Fields("Hay líneas de recepción que requieren corrección.", errors, "purchase_receipt_invalid", 409);

            var products = await db.BaseProducts.Where(p => orderLines.Select(l => l.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            var before = Json(new { order.Number, order.Status, Lines = orderLines.Select(l => new { l.ProductId, l.Quantity, l.ReceivedQuantity }) });
            foreach (var line in orderLines)
            {
                var received = linesByProduct.GetValueOrDefault(line.ProductId);
                if (received <= 0) continue;
                line.ReceivedQuantity += received;
                products[line.ProductId].StockQuantity += received;
            }
            order.Status = orderLines.All(l => l.ReceivedQuantity >= l.Quantity)
                ? PurchaseOrderStatuses.Received
                : PurchaseOrderStatuses.PartiallyReceived;
            order.UpdatedAtUtc = Now;
            order.Revision = Guid.NewGuid();

            db.PurchaseOrderReceptions.Add(new PurchaseOrderReception
            {
                PurchaseOrderId = order.Id,
                SupplierDocument = normalizedDocument,
                ReceptionDate = request.ReceptionDate!.Value,
                RegisteredAtUtc = Now,
                RegisteredByUserId = user.Id,
                RegisteredByName = user.Name
            });

            Log(actor, user, "purchase_receive", "purchase_orders", order.Id, origin,
                before: before,
                after: Json(new
                {
                    order.Number,
                    order.Status,
                    request.ReceptionDate,
                    SupplierDocument = normalizedDocument,
                    Lines = orderLines.Select(l => new { l.ProductId, l.Quantity, l.ReceivedQuantity })
                }));
            var supplier = JsonSerializer.Deserialize<PurchaseSupplierSnapshot>(order.SupplierSnapshotJson)
                ?? throw new InvalidOperationException("La copia histórica del proveedor está incompleta.");
            var result = new PurchaseOrderView(order.Id, order.Revision, order.Number, order.Status, order.ExpectedDate, order.Total,
                supplier,
                orderLines.OrderBy(l => l.Sku).Select(l => new PurchaseOrderLineView(l.ProductId, l.Sku, l.ProductName, l.Quantity, l.UnitCost, l.Quantity * l.UnitCost, l.ReceivedQuantity)).ToArray(),
                order.CreatedAtUtc, order.CreatedByName, order.UpdatedAtUtc, order.CancellationReason, order.SourceForecastId,
                order.HumanReviewed, order.ApprovedAtUtc, order.SentAtUtc, order.ApprovedByUserId, order.ApprovedByName);
            return new PurchaseOrderReceptionResult(result, false, normalizedDocument, Now, "Recepción registrada y existencias actualizadas.");
        }, ct);
}
