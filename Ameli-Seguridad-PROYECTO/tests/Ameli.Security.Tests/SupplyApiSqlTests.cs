using System.Net;
using System.Net.Http.Json;
using Ameli.Api.Application;
using Ameli.Api.Domain;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ameli.Security.Tests;

// Run with the existing SQL fixture (LocalDB or AMELI_TEST_SQL), separately from the portable logic tests.
public sealed class SupplyApiSqlTests(SecurityFixture fixture) : IClassFixture<SecurityFixture>, IAsyncLifetime
{
    private const string Catalog = "/api/v1/admin/catalog/suppliers/";
    private const string Supply = "/api/v1/admin/supply/";
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private Task<BaseProduct> Seed() => fixture.Db(async db =>
    {
        var category = new ProductCategory { Name = "Ropa", NormalizedName = "ROPA" };
        var supplier = new Supplier { Name = "Taller original", NormalizedName = "TALLER ORIGINAL", Email = "original@ameli.test", NormalizedEmail = "ORIGINAL@AMELI.TEST", Phone = "88887777", Address = "Dirección original", ContactName = "Contacto original" };
        var product = new BaseProduct { Sku = "AML-SQL-001", Name = "Suéter", NormalizedName = "SUETER", CategoryId = category.Id,
            SupplierId = supplier.Id, Species = "Perro", StockQuantity = 12, MinimumStock = 5, UnitCost = 1000,
            CreatedAtUtc = fixture.Clock.GetUtcNow(), UpdatedAtUtc = fixture.Clock.GetUtcNow() };
        db.Categories.Add(category); db.Suppliers.Add(supplier); db.BaseProducts.Add(product); await db.SaveChangesAsync(); return product;
    });
    [Fact]
    public async Task GOL019_GOL024_SqlOrderRetainsOriginalContactAndSupplierAuditIsSigned()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var create = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
            ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(5),
            Lines = [new() { ProductId = product.Id, Quantity = 3, UnitCost = 1000 }] };
        var response = await http.PostAsJsonAsync(Supply + "purchases", create); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = (await response.Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        var supplier = (await http.GetFromJsonAsync<SupplierEditView>(Catalog + product.SupplierId))!.Supplier;
        var edit = await http.PutAsJsonAsync(Catalog + product.SupplierId, new SupplierUpdateRequest { Revision = supplier.Revision,
            Name = "Taller nuevo", Email = "nuevo@ameli.test", Phone = "88776655", Address = "Dirección nueva", ContactName = "Nuevo contacto" });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var historical = (await http.GetFromJsonAsync<PurchaseOrderView>(Supply + "purchases/" + order.Id))!;
        Assert.Equal("original@ameli.test", historical.Supplier.Email); Assert.Equal("Dirección original", historical.Supplier.Address);
        var entry = await fixture.Db(db => db.Events.SingleAsync(e => e.Action == "catalog_supplier_update" && e.Outcome == "Exitoso"));
        Assert.Contains("original@ameli.test", entry.BeforeJson); Assert.Contains("nuevo@ameli.test", entry.AfterJson); Assert.Equal(1, entry.IntegrityVersion); Assert.NotEmpty(entry.IntegrityHash);
    }
    [Fact]
    public async Task GOL020_SqlOpenDraftBlocksDeactivationAndCancellationUnblocksIt()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var body = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
            ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(1),
            Lines = [new() { ProductId = product.Id, Quantity = 2, UnitCost = 500 }] };
        var create = await http.PostAsJsonAsync(Supply + "purchases", body); var order = (await create.Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        var supplier = (await http.GetFromJsonAsync<SupplierEditView>(Catalog + product.SupplierId))!.Supplier;
        var toggle = new SupplierAvailabilityRequest { Revision = supplier.Revision, IsActive = false, Confirmed = true, Reason = "Suspensión temporal" };
        var blocked = await http.PutAsJsonAsync(Catalog + product.SupplierId + "/availability", toggle); Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains(order.Number, (await blocked.Content.ReadFromJsonAsync<ApiError>())!.Errors!["IsActive"][0]);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(Supply + $"purchases/{order.Id}/cancel", new PurchaseOrderCancelRequest { Revision = order.Revision, Reason = "Compra pospuesta", Confirmed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync(Catalog + product.SupplierId + "/availability", toggle)).StatusCode);
        Assert.True(await fixture.Db(db => db.BaseProducts.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));
    }
    [Fact]
    public async Task GOL022_SqlAdjustmentIsAtomicIdempotentAndHasResponsibleLedger()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var row = Assert.Single((await http.GetFromJsonAsync<InventoryResult>(Supply + "inventory"))!.Products.Items);
        var body = new InventoryAdjustmentRequest { RequestId = Guid.NewGuid(), Sku = product.Sku, Revision = row.Revision,
            Type = "Salida", Quantity = 13, Reason = "Merma", Observation = "Conteo verificado", Confirmed = true };
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(Supply + "inventory/adjustments", body)).StatusCode);
        Assert.Equal(12, await fixture.Db(db => db.BaseProducts.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync()));
        body.Quantity = 2;
        var first = await http.PostAsJsonAsync(Supply + "inventory/adjustments", body); var result = (await first.Content.ReadFromJsonAsync<InventoryMovementView>())!;
        var retry = await http.PostAsJsonAsync(Supply + "inventory/adjustments", body);
        Assert.Equal(result.Id, (await retry.Content.ReadFromJsonAsync<InventoryMovementView>())!.Id); Assert.Equal(10, result.BalanceAfter);
        Assert.Equal(fixture.Admin, result.ResponsibleUserId);
        Assert.Equal(1, await fixture.Db(db => db.InventoryMovements.CountAsync(m => m.RequestId == body.RequestId)));
    }
    [Fact]
    public async Task GOL025_SqlApproveAndSendUpdatesStatusAndIsIdempotent()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var create = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
            ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(2),
            Lines = [new() { ProductId = product.Id, Quantity = 2, UnitCost = 500 }] };
        var created = (await (await http.PostAsJsonAsync(Supply + "purchases", create)).Content.ReadFromJsonAsync<PurchaseOrderView>())!;

        var approve = await http.PostAsJsonAsync(Supply + $"purchases/{created.Id}/approve-send", new PurchaseOrderApproveRequest { Revision = created.Revision, Confirmed = true });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var first = (await approve.Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        Assert.Equal(PurchaseOrderStatuses.Approved, first.Status); Assert.NotNull(first.ApprovedAtUtc); Assert.NotNull(first.SentAtUtc);

        var retry = await http.PostAsJsonAsync(Supply + $"purchases/{created.Id}/approve-send", new PurchaseOrderApproveRequest { Revision = Guid.NewGuid(), Confirmed = false });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var second = (await retry.Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        Assert.Equal(first.ApprovedAtUtc, second.ApprovedAtUtc); Assert.Equal(first.SentAtUtc, second.SentAtUtc);
    }
    [Fact]
    public async Task GOL025_SqlInactiveProductLineBlocksApprovalWithLineError()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var create = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
            ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(3),
            Lines = [new() { ProductId = product.Id, Quantity = 2, UnitCost = 500 }] };
        var created = (await (await http.PostAsJsonAsync(Supply + "purchases", create)).Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        await fixture.Db(async db =>
        {
            var row = await db.BaseProducts.SingleAsync(p => p.Id == product.Id);
            row.IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });

        var response = await http.PostAsJsonAsync(Supply + $"purchases/{created.Id}/approve-send", new PurchaseOrderApproveRequest { Revision = created.Revision, Confirmed = true });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Contains("Lines[0].ProductId", error.Errors!.Keys);
    }
    [Fact]
    public async Task GOL026_SqlReceptionUpdatesStockAndSupportsPartialAndComplete()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        var create = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
            ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(2),
            Lines = [new() { ProductId = product.Id, Quantity = 3, UnitCost = 500 }] };
        var created = (await (await http.PostAsJsonAsync(Supply + "purchases", create)).Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        var approved = (await (await http.PostAsJsonAsync(Supply + $"purchases/{created.Id}/approve-send", new PurchaseOrderApproveRequest { Revision = created.Revision, Confirmed = true })).Content.ReadFromJsonAsync<PurchaseOrderView>())!;

        var partial = await http.PostAsJsonAsync(Supply + $"purchases/{approved.Id}/receive", new PurchaseOrderReceiveRequest
        {
            Revision = approved.Revision,
            SupplierDocument = "FAC-026-PART",
            ReceptionDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime),
            Confirmed = true,
            Lines = [new() { ProductId = product.Id, QuantityReceived = 1 }]
        });
        if (partial.StatusCode != HttpStatusCode.OK)
            throw new Xunit.Sdk.XunitException("Respuesta inesperada en recepción parcial: " + await partial.Content.ReadAsStringAsync());
        var partialResult = (await partial.Content.ReadFromJsonAsync<PurchaseOrderReceptionResult>())!;
        Assert.Equal(PurchaseOrderStatuses.PartiallyReceived, partialResult.Order.Status);

        var complete = await http.PostAsJsonAsync(Supply + $"purchases/{approved.Id}/receive", new PurchaseOrderReceiveRequest
        {
            Revision = partialResult.Order.Revision,
            SupplierDocument = "FAC-026-COMP",
            ReceptionDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime),
            Confirmed = true,
            Lines = [new() { ProductId = product.Id, QuantityReceived = 2 }]
        });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var completeResult = (await complete.Content.ReadFromJsonAsync<PurchaseOrderReceptionResult>())!;
        Assert.Equal(PurchaseOrderStatuses.Received, completeResult.Order.Status);
        Assert.Equal(15, await fixture.Db(db => db.BaseProducts.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync()));
    }
    [Fact]
    public async Task GOL026_SqlDuplicateReceiptDocumentPreventsInventoryDuplication()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("admin@ameli.test"));
        async Task<PurchaseOrderView> NewApproved()
        {
            var create = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), SupplierId = product.SupplierId,
                ExpectedDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime).AddDays(2),
                Lines = [new() { ProductId = product.Id, Quantity = 1, UnitCost = 500 }] };
            var created = (await (await http.PostAsJsonAsync(Supply + "purchases", create)).Content.ReadFromJsonAsync<PurchaseOrderView>())!;
            return (await (await http.PostAsJsonAsync(Supply + $"purchases/{created.Id}/approve-send", new PurchaseOrderApproveRequest { Revision = created.Revision, Confirmed = true })).Content.ReadFromJsonAsync<PurchaseOrderView>())!;
        }

        var first = await NewApproved();
        var firstReceive = await http.PostAsJsonAsync(Supply + $"purchases/{first.Id}/receive", new PurchaseOrderReceiveRequest
        {
            Revision = first.Revision,
            SupplierDocument = "FAC-026-DUP",
            ReceptionDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime),
            Confirmed = true,
            Lines = [new() { ProductId = product.Id, QuantityReceived = 1 }]
        });
        if (firstReceive.StatusCode != HttpStatusCode.OK)
            throw new Xunit.Sdk.XunitException("Respuesta inesperada en primera recepción: " + await firstReceive.Content.ReadAsStringAsync());
        var stockAfterFirst = await fixture.Db(db => db.BaseProducts.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync());

        var second = await NewApproved();
        var duplicate = await http.PostAsJsonAsync(Supply + $"purchases/{second.Id}/receive", new PurchaseOrderReceiveRequest
        {
            Revision = second.Revision,
            SupplierDocument = "FAC-026-DUP",
            ReceptionDate = DateOnly.FromDateTime(fixture.Clock.GetUtcNow().ToOffset(AnalyticsService.BusinessOffset).DateTime),
            Confirmed = true,
            Lines = [new() { ProductId = product.Id, QuantityReceived = 1 }]
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(stockAfterFirst, await fixture.Db(db => db.BaseProducts.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync()));
    }
    [Fact]
    public async Task GOL019_SqlUnauthorizedApiAccessIsDeniedAndRecorded()
    {
        var product = await Seed(); using var http = fixture.Http(await fixture.Login("logistica@ameli.test"));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(Catalog + product.SupplierId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync(Supply + "purchases", new PurchaseOrderCreateRequest())).StatusCode);
        Assert.True(await fixture.Db(db => db.Events.AnyAsync(e => e.Action == "http_access_denied" && e.ActorUserId == fixture.Logistics)));
        Assert.Equal("Taller original", await fixture.Db(db => db.Suppliers.Select(s => s.Name).SingleAsync())); Assert.Equal(0, await fixture.Db(db => db.PurchaseOrders.CountAsync()));
    }
}
