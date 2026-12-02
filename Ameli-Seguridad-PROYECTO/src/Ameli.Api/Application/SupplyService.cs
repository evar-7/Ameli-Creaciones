using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ameli.Api.Application;

public sealed partial class SupplyService(SecurityDbContext db, ISupplyTransactions transactions,
    ISupplyAudit audit, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(Now.ToOffset(AnalyticsService.BusinessOffset).DateTime);
    private static string Json(object value) => JsonSerializer.Serialize(value);
    private static string Fingerprint(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json(value))));
    private static SecurityFault Fields(string message, Dictionary<string, string[]> errors, string code = "invalid_fields", int status = 400) =>
        new(code, message, status) { Errors = errors };
    private static void Validate(object value, string prefix = "")
    {
        var errors = ValidationErrors(value, prefix);
        if (errors.Count > 0) throw Fields("Revisa los datos señalados.", errors);
    }
    private static Dictionary<string, string[]> ValidationErrors(object value, string prefix = "")
    {
        var results = new List<ValidationResult>(); Validator.TryValidateObject(value, new(value), results, true);
        return results.SelectMany(r => r.MemberNames.DefaultIfEmpty("Form").Select(n => (Name: prefix + n, Error: r.ErrorMessage ?? "Valor inválido.")))
            .GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Select(x => x.Error).ToArray());
    }
    private void Log(Actor actor, AppUser? user, string action, string entity, Guid? id, RequestOrigin origin,
        string outcome = "Exitoso", string before = "", string after = "", string detail = "") => audit.Record(new SecurityEvent
    {
        OccurredAtUtc = Now, ActorUserId = user?.Id ?? (actor.UserId == Guid.Empty ? null : actor.UserId),
        ActorName = user?.Name ?? "", ActorEmail = user?.Email ?? "", ActorRole = user?.RoleName ?? "",
        SessionId = actor.SessionId, Module = "Proveedores e inventario", Action = action, Entity = entity,
        EntityId = id?.ToString() ?? "", Outcome = outcome, BeforeJson = before, AfterJson = after,
        Detail = detail, Origin = origin.Ip, CorrelationId = origin.CorrelationId
    });
    private async Task<AppUser> Admin(Actor actor, RequestOrigin origin, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == actor.UserId, ct);
        if (user is { IsActive: true, RoleName: Roles.Administrator }) return user;
        Log(actor, user, "supply_access_denied", "supply", null, origin, "Rechazado");
        await db.SaveChangesAsync(ct);
        throw new SecurityFault("forbidden", "No tienes permiso para administrar proveedores, inventario u órdenes de compra.", 403);
    }
    private async Task<T> Change<T>(Actor actor, string action, string entity, Guid? id, RequestOrigin origin,
        Func<AppUser, Task<T>> work, CancellationToken ct)
    {
        var user = await Admin(actor, origin, ct);
        await using var tx = await transactions.BeginAsync(actor, ct);
        try
        {
            if (!await db.Users.AnyAsync(u => u.Id == actor.UserId && u.IsActive && u.RoleName == Roles.Administrator, ct))
                throw new SecurityFault("forbidden", "Tu cuenta ya no tiene permiso para esta operación.", 403);
            var result = await work(user); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return result;
        }
        catch (SecurityFault ex)
        {
            // A validation rejection cannot commit partially changed entities.
            db.ChangeTracker.Clear(); Log(actor, user, action, entity, id, origin, "Rechazado", detail: ex.Code);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); throw;
        }
        catch (DbUpdateConcurrencyException)
        { throw new SecurityFault("supply_conflict", "El registro cambió durante la operación. Revisa la versión vigente antes de reintentar.", 409); }
    }
    private static void Revision(Guid? supplied, Guid current)
    {
        if (supplied != current) throw Fields("El registro cambió. Revisa la versión vigente antes de guardar.",
            new() { ["Revision"] = ["Existe una versión más reciente."] }, "supply_conflict", 409);
    }
    private static SupplierView View(Supplier s) => new(s.Id, s.Name, s.ContactName, s.Email, s.Phone, s.Notes,
        s.IsActive, s.CreatedAtUtc, s.UpdatedAtUtc, s.Address, s.Revision);
    private static object SupplierState(Supplier s) => new { s.Name, s.Email, s.Phone, s.Address, s.ContactName, s.Notes, s.IsActive };
    private Task<List<BlockingPurchaseOrder>> OpenOrders(Guid supplierId, CancellationToken ct) => db.PurchaseOrders.AsNoTracking()
        .Where(o => o.SupplierId == supplierId && PurchaseOrderStatuses.Open.Contains(o.Status)).OrderBy(o => o.CreatedAtUtc)
        .Select(o => new BlockingPurchaseOrder(o.Id, o.Number, o.Status)).ToListAsync(ct);
    public async Task<SupplierEditView> SupplierAsync(Actor actor, Guid id, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct);
        var supplier = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new SecurityFault("supplier_not_found", "Proveedor no encontrado.", 404);
        return new(View(supplier), await OpenOrders(id, ct));
    }
    public Task<SupplierEditView> UpdateSupplierAsync(Actor actor, Guid id, SupplierUpdateRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "catalog_supplier_update", "suppliers", id, origin, async user =>
        {
            request.Name = request.Name?.Trim() ?? ""; request.Email = request.Email?.Trim() ?? "";
            request.Phone = request.Phone?.Trim() ?? ""; request.Address = request.Address?.Trim() ?? "";
            request.ContactName = request.ContactName?.Trim() ?? ""; request.Notes = request.Notes?.Trim() ?? "";
            Validate(request);
            var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == id, ct)
                ?? throw new SecurityFault("supplier_not_found", "Proveedor no encontrado.", 404);
            Revision(request.Revision, supplier.Revision);
            var name = request.Name.ToUpperInvariant(); var email = SecurityService.NormalizeEmail(request.Email);
            var errors = new Dictionary<string, string[]>();
            if (await db.Suppliers.AnyAsync(s => s.Id != id && s.NormalizedName == name, ct)) errors["Name"] = ["Otro proveedor utiliza ese nombre."];
            if (await db.Suppliers.AnyAsync(s => s.Id != id && s.NormalizedEmail == email, ct)) errors["Email"] = ["Otro proveedor utiliza ese correo."];
            if (errors.Count > 0) throw Fields("El proveedor tiene datos duplicados.", errors, "duplicate_supplier", 409);
            var before = Json(SupplierState(supplier));
            supplier.Name = request.Name; supplier.NormalizedName = name; supplier.Email = request.Email; supplier.NormalizedEmail = email;
            supplier.Phone = request.Phone; supplier.Address = request.Address; supplier.ContactName = request.ContactName; supplier.Notes = request.Notes;
            supplier.Revision = Guid.NewGuid(); supplier.UpdatedAtUtc = Now;
            Log(actor, user, "catalog_supplier_update", "suppliers", id, origin, before: before, after: Json(SupplierState(supplier)));
            return new SupplierEditView(View(supplier), await OpenOrders(id, ct));
        }, ct);

    public Task<SupplierEditView> SupplierAvailabilityAsync(Actor actor, Guid id, SupplierAvailabilityRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, request.IsActive ? "catalog_supplier_reactivate" : "catalog_supplier_deactivate", "suppliers", id, origin, async user =>
        {
            request.Reason = request.Reason?.Trim() ?? ""; Validate(request);
            var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == id, ct)
                ?? throw new SecurityFault("supplier_not_found", "Proveedor no encontrado.", 404);
            if (!request.Confirmed) throw Fields("Confirma el cambio de disponibilidad.", new() { ["Confirmed"] = ["La confirmación es obligatoria."] });
            if (supplier.IsActive == request.IsActive) return new SupplierEditView(View(supplier), await OpenOrders(id, ct));
            Revision(request.Revision, supplier.Revision);
            var open = await OpenOrders(id, ct);
            if (!request.IsActive)
            {
                if (request.Reason.Length == 0) throw Fields("Indica el motivo de desactivación.", new() { ["Reason"] = ["El motivo es obligatorio."] });
                if (open.Count > 0) throw Fields("Completa o cancela las órdenes en proceso antes de desactivar el proveedor.",
                    new() { ["IsActive"] = open.Select(o => $"{o.Number}: {o.Status}.").ToArray() }, "supplier_has_open_orders", 409);
            }
            else Validate(new SupplierUpdateRequest { Revision = supplier.Revision, Name = supplier.Name, Email = supplier.Email,
                Phone = supplier.Phone, Address = supplier.Address, ContactName = supplier.ContactName, Notes = supplier.Notes });
            var before = Json(SupplierState(supplier)); supplier.IsActive = request.IsActive; supplier.Revision = Guid.NewGuid(); supplier.UpdatedAtUtc = Now;
            Log(actor, user, request.IsActive ? "catalog_supplier_reactivate" : "catalog_supplier_deactivate", "suppliers", id, origin,
                before: before, after: Json(SupplierState(supplier)), detail: request.Reason);
            return new SupplierEditView(View(supplier), open);
        }, ct);

    public async Task<InventoryResult> InventoryAsync(Actor actor, InventoryQuery query, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct); query.StockLevel ??= ""; Validate(query);
        await using var tx = await transactions.BeginAsync(actor, ct);
        var products = from p in db.BaseProducts.AsNoTracking()
                       join c in db.Categories.AsNoTracking() on p.CategoryId equals c.Id
                       join s in db.Suppliers.AsNoTracking() on p.SupplierId equals s.Id
                       select new { Product = p, Category = c.Name, Supplier = s.Name };
        if (!string.IsNullOrWhiteSpace(query.Sku)) { var sku = query.Sku.Trim().ToUpperInvariant(); products = products.Where(x => x.Product.Sku.Contains(sku)); }
        if (query.CategoryId.HasValue) products = products.Where(x => x.Product.CategoryId == query.CategoryId);
        if (query.SupplierId.HasValue) products = products.Where(x => x.Product.SupplierId == query.SupplierId);
        if (query.IsActive.HasValue) products = products.Where(x => x.Product.IsActive == query.IsActive);
        products = query.StockLevel switch
        {
            "out" => products.Where(x => x.Product.StockQuantity == 0),
            "low" => products.Where(x => x.Product.StockQuantity > 0 && x.Product.StockQuantity < x.Product.MinimumStock),
            "overstock" => products.Where(x => x.Product.MinimumStock > 0 && x.Product.StockQuantity > x.Product.MinimumStock * 2),
            "normal" => products.Where(x => x.Product.StockQuantity > 0 && x.Product.StockQuantity >= x.Product.MinimumStock
                && (x.Product.MinimumStock == 0 || x.Product.StockQuantity <= x.Product.MinimumStock * 2)), _ => products
        };
        var total = await products.CountAsync(ct);
        var page = await products.OrderBy(x => x.Product.Sku).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new InventoryItemView(x.Product.Id, x.Product.Revision, x.Product.Sku, x.Product.Name,
                x.Product.CategoryId, x.Category, x.Product.SupplierId, x.Supplier, x.Product.StockQuantity, 0,
                x.Product.MinimumStock, x.Product.IsActive, "", x.Product.LastInventoryMovementAtUtc)).ToListAsync(ct);
        var ids = page.Select(p => p.Id).ToArray();
        var reserved = await (from line in db.OrderItems.AsNoTracking()
                              join order in db.Orders.AsNoTracking() on line.OrderId equals order.Id
                              where ids.Contains(line.ProductId) && (order.Status == OrderStatuses.Confirmed || order.Status == OrderStatuses.Preparing)
                              group line by line.ProductId into g
                              select new { Id = g.Key, Quantity = g.Sum(i => (long)i.ReservedQuantity) }).ToDictionaryAsync(x => x.Id, x => x.Quantity, ct);
        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).Select(c => new LookupItem(c.Id, c.Name, c.IsActive)).ToListAsync(ct);
        var suppliers = await db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Select(s => new LookupItem(s.Id, s.Name, s.IsActive)).ToListAsync(ct);
        var result = page.Select(p => p with { ReservedStock = reserved.GetValueOrDefault(p.Id), StockLevel = Level(p.AvailableStock, p.MinimumStock) }).ToList();
        await tx.CommitAsync(ct);
        return new(new(result, total, query.Page, query.PageSize), categories, suppliers, Now,
            total == 0 ? "No se encontraron existencias para los filtros seleccionados" : "Disponible excluye reservas de pedidos Confirmados o En preparación. Sobreinventario: más del doble del mínimo configurado.");
    }
    private static string Level(int available, int minimum) => available == 0 ? "Agotado" : available < minimum ? "Bajo mínimo"
        : minimum > 0 && available > minimum * 2 ? "Sobreinventario" : "Disponible";
    private static InventoryMovementView View(InventoryMovement m) => new(m.Id, m.ProductId, m.Sku, m.ProductName, m.Type,
        m.Quantity, m.BalanceBefore, m.BalanceAfter, m.Reason, m.Observation, m.OccurredAtUtc, m.ResponsibleUserId, m.ResponsibleName, m.ResponsibleRole);
    public Task<InventoryMovementView> AdjustAsync(Actor actor, InventoryAdjustmentRequest request, RequestOrigin origin, CancellationToken ct) =>
        Change(actor, "inventory_adjust", "base_products", null, origin, async user =>
        {
            request.Sku = request.Sku?.Trim().ToUpperInvariant() ?? ""; request.Reason = request.Reason?.Trim() ?? ""; request.Observation = request.Observation?.Trim() ?? "";
            Validate(request);
            if (request.RequestId == Guid.Empty || !request.Confirmed) throw Fields("Confirma el ajuste y su referencia de solicitud.", new() { ["Confirmed"] = ["Confirma la diferencia comprobada antes de ajustar."] });
            var fingerprint = Fingerprint(new { request.Sku, request.Type, request.Quantity, request.Reason, request.Observation, request.Revision });
            var existing = await db.InventoryMovements.SingleOrDefaultAsync(m => m.ResponsibleUserId == actor.UserId && m.RequestId == request.RequestId, ct);
            if (existing is not null)
            {
                if (existing.Fingerprint != fingerprint) throw new SecurityFault("request_conflict", "La referencia ya corresponde a un ajuste diferente.", 409);
                return View(existing);
            }
            var product = await db.BaseProducts.SingleOrDefaultAsync(p => p.Sku == request.Sku, ct)
                ?? throw Fields("No se encontró el SKU.", new() { ["Sku"] = ["Revisa el SKU del producto."] }, "product_not_found", 404);
            Revision(request.Revision, product.Revision);
            var before = product.StockQuantity; var quantity = request.Quantity!.Value;
            if (request.Type == "Salida" && quantity > before) throw Fields($"La salida excede el stock. Máximo disponible: {before}.",
                new() { ["Quantity"] = [$"Máximo disponible: {before}."] }, "insufficient_stock", 409);
            var after = request.Type == "Entrada" ? before + quantity : before - quantity;
            if (after > 100000) throw Fields("La entrada supera el límite de existencias del catálogo.", new() { ["Quantity"] = [$"Máxima entrada admitida: {100000 - before}."] });
            product.StockQuantity = after; product.Revision = Guid.NewGuid(); product.UpdatedAtUtc = Now; product.LastInventoryMovementAtUtc = Now;
            var movement = new InventoryMovement { ProductId = product.Id, RequestId = request.RequestId, Fingerprint = fingerprint,
                Sku = product.Sku, ProductName = product.Name, Type = request.Type, Quantity = quantity, BalanceBefore = before, BalanceAfter = after,
                Reason = request.Reason, Observation = request.Observation, OccurredAtUtc = Now,
                ResponsibleUserId = user.Id, ResponsibleName = user.Name, ResponsibleRole = user.RoleName };
            db.InventoryMovements.Add(movement);
            Log(actor, user, "inventory_adjust", "base_products", product.Id, origin,
                before: Json(new { AvailableStock = before }), after: Json(new { AvailableStock = after, movement.Id }), detail: request.Reason);
            return View(movement);
        }, ct);
    public async Task<PagedResult<InventoryMovementView>> MovementsAsync(Actor actor, Guid productId, int page, RequestOrigin origin, CancellationToken ct)
    {
        await Admin(actor, origin, ct);
        if (page < 1 || page > 100000) throw new SecurityFault("invalid_page", "Página inválida.");
        var rows = db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == productId);
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(m => m.OccurredAtUtc).ThenByDescending(m => m.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        return new(items.Select(View).ToList(), total, page, 20);
    }
}
