using System.Text.Json;
using Ameli.Api.Application;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ameli.Security.Tests;

public sealed class SupplyStoriesTests : IAsyncLifetime
{
    private readonly SecurityDbContext db = new(new DbContextOptionsBuilder<SecurityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly TestClock clock = new();
    private readonly Actor admin = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly Actor logistics = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly CaptureAudit audit = new();
    private readonly TestTransactions transactions = new();
    private readonly ProductCategory category = new() { Name = "Ropa" };
    private readonly Supplier supplier = new() { Name = "Taller original", NormalizedName = "TALLER ORIGINAL", Email = "original@ameli.test", NormalizedEmail = "ORIGINAL@AMELI.TEST", Phone = "88887777", ContactName = "Contacto original", Address = "Dirección original" };
    private readonly BaseProduct product = new() { Name = "Suéter original", Sku = "AML-SUPPLY-001", Species = "Perro", StockQuantity = 12, MinimumStock = 5, UnitCost = 1234.56m, CreatedAtUtc = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero) };
    private SupplyService Service => new(db, transactions, audit, clock);
    private static readonly RequestOrigin Origin = new("127.0.0.1", "Supply tests", "supply-test");
    private DateOnly Today => new(2026, 12, 1);
    public async Task InitializeAsync()
    {
        clock.Advance(new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero) - clock.GetUtcNow());
        product.CategoryId = category.Id; product.SupplierId = supplier.Id;
        db.Users.Add(new() { Id = admin.UserId, Name = "Administradora Prueba", Email = "admin@ameli.test", RoleName = Roles.Administrator });
        db.Users.Add(new() { Id = logistics.UserId, Name = "Logística Prueba", Email = "logistica@ameli.test", RoleName = Roles.Logistics });
        db.Categories.Add(category); db.Suppliers.Add(supplier); db.BaseProducts.Add(product); await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); transactions.Dispose(); }
    private sealed class CaptureAudit : ISupplyAudit { public List<SecurityEvent> Events { get; } = []; public void Record(SecurityEvent entry) => Events.Add(entry); }
    private sealed class TestTransactions : ISupplyTransactions, IDisposable
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        public async Task<ISupplyTransaction> BeginAsync(Actor actor, CancellationToken ct) { await gate.WaitAsync(ct); return new Scope(gate); }
        private sealed class Scope(SemaphoreSlim gate) : ISupplyTransaction
        { public Task CommitAsync(CancellationToken ct) => Task.CompletedTask; public ValueTask DisposeAsync() { gate.Release(); return ValueTask.CompletedTask; } }
        public void Dispose() => gate.Dispose();
    }
    private SupplierUpdateRequest Edit(Guid? revision = null) => new() { Revision = revision ?? supplier.Revision,
        Name = "Taller actualizado", Email = "nuevo@ameli.test", Phone = "88776655", Address = "Nueva dirección", ContactName = "Nuevo contacto", Notes = "Atención de lunes a viernes" };
    private PurchaseOrderCreateRequest Purchase(Guid? forecast = null) => new() { RequestId = Guid.NewGuid(), SupplierId = supplier.Id,
        ExpectedDate = Today.AddDays(5), Lines = [new() { ProductId = product.Id, Quantity = 3, UnitCost = 1234.56m }], SourceForecastId = forecast };
    private static PurchaseOrderApproveRequest Approve(Guid revision) => new() { Revision = revision, Confirmed = true };
    private PurchaseOrderReceiveRequest Receive(Guid revision, int quantity = 3, string document = "FAC-001") => new()
    {
        Revision = revision,
        SupplierDocument = document,
        ReceptionDate = Today,
        Confirmed = true,
        Lines = [new() { ProductId = product.Id, QuantityReceived = quantity }]
    };
    private InventoryAdjustmentRequest Adjustment(string type = "Salida", int quantity = 2) => new()
    { RequestId = Guid.NewGuid(), Sku = product.Sku, Revision = product.Revision, Type = type, Quantity = quantity, Reason = "Conteo físico", Observation = "Diferencia verificada en bodega", Confirmed = true };
    private async Task<int> Stock() => await db.BaseProducts.AsNoTracking().Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync();
    private async Task Sale(DateOnly day, int quantity = 2, string status = OrderStatuses.Confirmed, string payment = "Pagado")
    {
        var time = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(-6));
        var order = new CustomerOrder { OwnerUserId = admin.UserId, Number = Guid.NewGuid().ToString(), CreatedAtUtc = time, UpdatedAtUtc = time, Status = status, PaymentStatus = payment };
        db.Orders.Add(order); db.OrderItems.Add(new() { OrderId = order.Id, ProductId = product.Id, Quantity = quantity, ReservedQuantity = quantity }); await db.SaveChangesAsync();
    }

    [Fact]
    public async Task GOL019_UpdateAuditsBeforeAfterAndPreservesPurchaseSnapshots()
    {
        var order = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var result = await Service.UpdateSupplierAsync(admin, supplier.Id, Edit(), Origin, default);
        Assert.Equal("Nueva dirección", result.Supplier.Address); Assert.Equal("Nuevo contacto", result.Supplier.ContactName);
        var entry = Assert.Single(audit.Events, e => e.Action == "catalog_supplier_update" && e.Outcome == "Exitoso");
        Assert.Contains("original@ameli.test", entry.BeforeJson); Assert.Contains("nuevo@ameli.test", entry.AfterJson);
        Assert.Equal(admin.UserId, entry.ActorUserId); Assert.Equal(admin.SessionId, entry.SessionId);
        var historical = await Service.PurchaseAsync(admin, order.Id, Origin, default);
        Assert.Equal("Taller original", historical.Supplier.Name); Assert.Equal("original@ameli.test", historical.Supplier.Email);
        Assert.Equal("88887777", historical.Supplier.Phone); Assert.Equal("Dirección original", historical.Supplier.Address);
    }
    [Fact]
    public async Task GOL019_InvalidContactReportsBothFieldsAndDoesNotMutate()
    {
        var request = Edit(); request.Email = "correo-mal"; request.Phone = "1234";
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.UpdateSupplierAsync(admin, supplier.Id, request, Origin, default));
        Assert.Contains("Email", ex.Errors!.Keys); Assert.Contains("Phone", ex.Errors.Keys);
        var persisted = await db.Suppliers.AsNoTracking().SingleAsync(); Assert.Equal("Taller original", persisted.Name); Assert.Equal("88887777", persisted.Phone);
        Assert.Contains(audit.Events, e => e.Outcome == "Rechazado");
    }
    [Fact]
    public async Task GOL019_LongLegalUnicodeContactsFitAuditAndHistoricalStorageWithoutTruncation()
    {
        var request = Edit(); request.Name = new string('ñ', 160); request.ContactName = new string('ñ', 160);
        request.Address = new string('ñ', 500); request.Notes = new string('ñ', 500);
        await Service.UpdateSupplierAsync(admin, supplier.Id, request, Origin, default);
        var entry = Assert.Single(audit.Events, e => e.Action == "catalog_supplier_update" && e.Outcome == "Exitoso");
        Assert.True(entry.AfterJson.Length <= db.Model.FindEntityType(typeof(SecurityEvent))!.FindProperty(nameof(SecurityEvent.AfterJson))!.GetMaxLength());
        var order = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var persisted = await db.PurchaseOrders.AsNoTracking().SingleAsync();
        Assert.True(persisted.SupplierSnapshotJson.Length <= db.Model.FindEntityType(typeof(PurchaseOrder))!.FindProperty(nameof(PurchaseOrder.SupplierSnapshotJson))!.GetMaxLength());
        Assert.Equal(request.Address, (await Service.PurchaseAsync(admin, order.Id, Origin, default)).Supplier.Address);
    }
    [Fact]
    public async Task GOL019_StaleRevisionCannotOverwriteNewerContact()
    {
        var revision = supplier.Revision; await Service.UpdateSupplierAsync(admin, supplier.Id, Edit(), Origin, default);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.UpdateSupplierAsync(admin, supplier.Id, Edit(revision), Origin, default));
        Assert.Equal(409, ex.Status); Assert.Contains("Revision", ex.Errors!.Keys);
        Assert.Equal("nuevo@ameli.test", (await db.Suppliers.AsNoTracking().SingleAsync()).Email);
    }
    [Theory]
    [InlineData(Roles.Client)] [InlineData(Roles.Logistics)]
    public async Task GOL019_UnauthorizedSupplierEditingIsDeniedLoggedAndPreserved(string role)
    {
        var user = new AppUser { Name = "Sin permiso", RoleName = role }; db.Users.Add(user); await db.SaveChangesAsync();
        var actor = new Actor(user.Id, Guid.NewGuid());
        Assert.Equal(403, (await Assert.ThrowsAsync<SecurityFault>(() => Service.SupplierAsync(actor, supplier.Id, Origin, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<SecurityFault>(() => Service.UpdateSupplierAsync(actor, supplier.Id, Edit(), Origin, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<SecurityFault>(() => Service.AdjustAsync(actor, Adjustment(), Origin, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(actor, Purchase(), Origin, default))).Status);
        Assert.All(audit.Events, e => Assert.Equal("supply_access_denied", e.Action)); Assert.Equal(4, audit.Events.Count);
        Assert.Equal("Taller original", (await db.Suppliers.AsNoTracking().SingleAsync()).Name); Assert.Equal(12, await Stock());
    }
    [Fact]
    public async Task GOL020_DeactivateWithoutOpenOrdersPreservesProductsAndHidesPurchaseOptions()
    {
        var result = await Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = supplier.Revision, IsActive = false, Confirmed = true, Reason = "Cambio de proveedor" }, Origin, default);
        Assert.False(result.Supplier.IsActive); Assert.True((await db.BaseProducts.AsNoTracking().SingleAsync()).IsActive); Assert.Equal(12, await Stock());
        var options = await Service.PurchaseOptionsAsync(admin, null, Origin, default); Assert.Empty(options.Suppliers); Assert.Empty(options.Products);
        Assert.Contains(audit.Events, e => e.Action == "catalog_supplier_deactivate" && e.Detail == "Cambio de proveedor");
    }
    [Theory]
    [InlineData(PurchaseOrderStatuses.Draft)] [InlineData(PurchaseOrderStatuses.Approved)] [InlineData(PurchaseOrderStatuses.PartiallyReceived)]
    public async Task GOL020_EveryOpenPurchaseStateBlocksDeactivationAndIdentifiesOrder(string status)
    {
        var order = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        (await db.PurchaseOrders.SingleAsync()).Status = status; await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.SupplierAvailabilityAsync(admin, supplier.Id,
            new() { Revision = supplier.Revision, IsActive = false, Confirmed = true, Reason = "Suspender" }, Origin, default));
        Assert.Equal("supplier_has_open_orders", ex.Code); Assert.Contains(ex.Errors!["IsActive"], text => text.Contains(order.Number) && text.Contains(status));
        Assert.True((await db.Suppliers.AsNoTracking().SingleAsync()).IsActive);
    }
    [Fact]
    public async Task GOL020_CancellingDraftUnblocksDeactivationAndReactivationRestoresSelection()
    {
        var order = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        await Service.CancelPurchaseAsync(admin, order.Id, new() { Revision = order.Revision, Reason = "Compra pospuesta", Confirmed = true }, Origin, default);
        var inactive = await Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = supplier.Revision, IsActive = false, Confirmed = true, Reason = "Suspensión temporal" }, Origin, default);
        var active = await Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = inactive.Supplier.Revision, IsActive = true, Confirmed = true }, Origin, default);
        Assert.True(active.Supplier.IsActive); var options = await Service.PurchaseOptionsAsync(admin, null, Origin, default);
        Assert.Single(options.Suppliers); Assert.Single(options.Products); Assert.Equal(PurchaseOrderStatuses.Cancelled, (await Service.PurchaseAsync(admin, order.Id, Origin, default)).Status);
    }
    [Fact]
    public async Task GOL020_ReactivationRequiresValidMandatoryContactAndConfirmation()
    {
        supplier.IsActive = false; supplier.Phone = "123"; await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = supplier.Revision, IsActive = true, Confirmed = true }, Origin, default));
        Assert.Contains("Phone", ex.Errors!.Keys); Assert.False((await db.Suppliers.AsNoTracking().SingleAsync()).IsActive);
        ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = supplier.Revision, IsActive = true }, Origin, default));
        Assert.Contains("Confirmed", ex.Errors!.Keys);
    }
    [Fact]
    public async Task GOL020_DeactivationRequiresItsReason()
    {
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.SupplierAvailabilityAsync(admin, supplier.Id, new() { Revision = supplier.Revision, IsActive = false, Confirmed = true }, Origin, default));
        Assert.Contains("Reason", ex.Errors!.Keys); Assert.True((await db.Suppliers.AsNoTracking().SingleAsync()).IsActive);
    }
    [Fact]
    public async Task GOL021_InventorySeparatesAvailableFromOnlyWarehouseReservations()
    {
        await Sale(Today, 2); await Sale(Today, 3, OrderStatuses.Preparing); await Sale(Today, 4, OrderStatuses.Shipped);
        await Sale(Today, 5, OrderStatuses.Delivered); await Sale(Today, 6, OrderStatuses.Cancelled);
        product.IsActive = false; await db.SaveChangesAsync();
        var report = await Service.InventoryAsync(admin, new(), Origin, default); var row = Assert.Single(report.Products.Items);
        Assert.Equal(12, row.AvailableStock); Assert.Equal(5, row.ReservedStock); Assert.Equal(5, row.MinimumStock);
        Assert.Equal(product.Sku, row.Sku); Assert.False(row.IsActive); Assert.NotNull(row.LastMovementAtUtc);
    }
    [Theory]
    [InlineData("out", 0)] [InlineData("low", 3)] [InlineData("normal", 7)] [InlineData("overstock", 12)]
    public async Task GOL021_FiltersSkuCategorySupplierAndStockLevelTogether(string level, int stock)
    {
        product.StockQuantity = stock; await db.SaveChangesAsync();
        var report = await Service.InventoryAsync(admin, new() { Sku = "SUPPLY-001", CategoryId = category.Id, SupplierId = supplier.Id, StockLevel = level }, Origin, default);
        Assert.Equal(product.Id, Assert.Single(report.Products.Items).Id);
        var empty = await Service.InventoryAsync(admin, new() { Sku = "INEXISTENTE", CategoryId = category.Id, StockLevel = level }, Origin, default);
        Assert.Empty(empty.Products.Items); Assert.Equal("No se encontraron existencias para los filtros seleccionados", empty.Message);
        Assert.Single((await Service.InventoryAsync(admin, new(), Origin, default)).Products.Items);
    }
    [Fact]
    public async Task GOL022_ValidAdjustmentRecordsEveryBalanceAndResponsibleWithoutDuplicateLedger()
    {
        var before = await db.InventoryMovements.CountAsync(); var request = Adjustment();
        var result = await Service.AdjustAsync(admin, request, Origin, default);
        Assert.Equal(12, result.BalanceBefore); Assert.Equal(10, result.BalanceAfter); Assert.Equal(10, await Stock());
        Assert.Equal("Administradora Prueba", result.ResponsibleName); Assert.Equal(admin.UserId, result.ResponsibleUserId);
        Assert.Equal(clock.GetUtcNow(), result.OccurredAtUtc); Assert.Equal("Conteo físico", result.Reason);
        Assert.Equal(before + 1, await db.InventoryMovements.CountAsync());
        var retry = await Service.AdjustAsync(admin, request, Origin, default); Assert.Equal(result.Id, retry.Id); Assert.Equal(10, await Stock());
        var row = Assert.Single((await Service.InventoryAsync(admin, new(), Origin, default)).Products.Items); Assert.Equal(result.OccurredAtUtc, row.LastMovementAtUtc);
        var entry = Assert.Single(audit.Events, e => e.Action == "inventory_adjust" && e.Outcome == "Exitoso"); Assert.Contains("12", entry.BeforeJson); Assert.Contains("10", entry.AfterJson);
    }
    [Fact]
    public async Task GOL022_ExcessiveExitRejectsEntireAdjustmentAndShowsMaximum()
    {
        var count = await db.InventoryMovements.CountAsync(); var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.AdjustAsync(admin, Adjustment(quantity: 13), Origin, default));
        Assert.Equal("insufficient_stock", ex.Code); Assert.Contains("12", ex.Errors!["Quantity"][0]); Assert.Equal(12, await Stock()); Assert.Equal(count, await db.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task GOL022_MissingReasonAndObservationNeverChangeStock()
    {
        var request = Adjustment(); request.Reason = "   "; request.Observation = "";
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.AdjustAsync(admin, request, Origin, default));
        Assert.Contains("Reason", ex.Errors!.Keys); Assert.Contains("Observation", ex.Errors.Keys); Assert.Equal(12, await Stock());
    }
    [Theory]
    [InlineData(0)] [InlineData(-1)]
    public async Task GOL022_QuantityMustBePositiveAndInteger(int quantity)
    {
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.AdjustAsync(admin, Adjustment(quantity: quantity), Origin, default)); Assert.Contains("Quantity", ex.Errors!.Keys);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<InventoryAdjustmentRequest>("{\"Quantity\":1.5}")); Assert.Equal(12, await Stock());
    }
    [Fact]
    public async Task GOL022_ChangedInventoryRejectsStaleAdjustment()
    {
        var request = Adjustment(); await Service.AdjustAsync(admin, request, Origin, default); request.RequestId = Guid.NewGuid();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.AdjustAsync(admin, request, Origin, default)); Assert.Contains("Revision", ex.Errors!.Keys); Assert.Equal(10, await Stock());
    }
    [Fact]
    public async Task GOL022_MovementHistoryIsAppendOnlyAndCatalogSavesAreTracked()
    {
        product.StockQuantity = 13; await db.SaveChangesAsync();
        var movement = await db.InventoryMovements.SingleAsync(m => m.BalanceBefore == 12 && m.BalanceAfter == 13);
        Assert.Equal(1, movement.Quantity); movement.Reason = "Alteración";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    [Fact]
    public async Task GOL023_InsufficientSalesUseMinimumReferenceAndRequireHumanReviewForOrder()
    {
        product.StockQuantity = 0; await db.SaveChangesAsync();
        var forecast = await Service.ForecastAsync(admin, new() { ProductId = product.Id, HorizonDays = 30 }, Origin, default);
        Assert.Equal("Baja", forecast.Confidence); Assert.Null(forecast.EstimatedDemand); Assert.Null(forecast.AccuracyPercent);
        Assert.True(forecast.UsesMinimumReference); Assert.Equal(5, forecast.SuggestedQuantity); Assert.True(forecast.HasStockoutAlert);
        Assert.Equal(85, forecast.AccuracyTargetPercent); Assert.Contains(audit.Events, e => e.Action == "inventory_stockout_alert");
        var purchase = Purchase(forecast.Id);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, purchase, Origin, default)); Assert.Equal("human_review_required", ex.Code);
        purchase.ReviewAcknowledged = true; var order = await Service.CreatePurchaseAsync(admin, purchase, Origin, default);
        Assert.Equal(PurchaseOrderStatuses.Draft, order.Status); Assert.True(order.HumanReviewed); Assert.Equal(0, await Stock());
    }
    [Theory]
    [InlineData(7)] [InlineData(30)] [InlineData(90)]
    public void GOL023_SeasonalPredictionHasHonestHorizonSpecificValidation(int horizon)
    {
        var count = SeasonalDemandForecast.TrainingDays + 3 * horizon; var first = Today.AddDays(-count);
        var history = Enumerable.Range(0, count).Select(i => (long)first.AddDays(i).DayOfWeek + 1).ToArray(); product.StockQuantity = 0;
        var forecast = SeasonalDemandForecast.Evaluate(product, history, first, Today, horizon, clock.GetUtcNow());
        var expected = Enumerable.Range(0, horizon).Sum(i => (decimal)Today.AddDays(i).DayOfWeek + 1);
        Assert.Equal(expected, forecast.EstimatedDemand); Assert.Equal(-expected, forecast.ProjectedStock); Assert.Equal(100, forecast.AccuracyPercent);
        Assert.True(forecast.IsValidated); Assert.True(forecast.HasStockoutAlert); Assert.Equal((int)expected + 5, forecast.SuggestedQuantity); Assert.False(forecast.RequiresHumanReview);
    }
    [Fact]
    public void GOL023_ValidationDoesNotUseFutureDemandAndFlagsLowAccuracy()
    {
        var history = Enumerable.Repeat(1L, 56).Concat(Enumerable.Repeat(20L, 21)).ToArray();
        var forecast = SeasonalDemandForecast.Evaluate(product, history, Today.AddDays(-history.Length), Today, 7, clock.GetUtcNow());
        Assert.True(forecast.AccuracyPercent < 85); Assert.Equal("Baja", forecast.Confidence); Assert.True(forecast.RequiresHumanReview);
        var shortHistory = SeasonalDemandForecast.Evaluate(product, Enumerable.Repeat(2L, 56).ToArray(), Today.AddDays(-56), Today, 90, clock.GetUtcNow());
        Assert.NotNull(shortHistory.EstimatedDemand); Assert.False(shortHistory.IsValidated); Assert.Null(shortHistory.AccuracyPercent);
    }
    [Fact]
    public async Task GOL023_TodayFutureCancelledAndUnpaidSalesCannotBiasForecast()
    {
        for (var i = 1; i <= 77; i++) await Sale(Today.AddDays(-i));
        await Sale(Today, 1000); await Sale(Today.AddDays(1), 1000); await Sale(Today.AddDays(-1), 1000, OrderStatuses.Cancelled); await Sale(Today.AddDays(-1), 1000, payment: "Pendiente");
        var forecast = await Service.ForecastAsync(admin, new() { ProductId = product.Id, HorizonDays = 7 }, Origin, default);
        Assert.Equal(14, forecast.EstimatedDemand); Assert.Equal(100, forecast.AccuracyPercent);
        Assert.Single(await db.DemandProjections.ToListAsync());
    }
    [Fact]
    public async Task GOL023_StaleExpiredAndForeignForecastsCannotCreateOrders()
    {
        product.StockQuantity = 0; await db.SaveChangesAsync();
        var forecast = await Service.ForecastAsync(admin, new() { ProductId = product.Id }, Origin, default);
        var source = Purchase(forecast.Id); source.ReviewAcknowledged = true;
        var otherSession = new Actor(admin.UserId, Guid.NewGuid());
        Assert.Equal("forecast_unavailable", (await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(otherSession, source, Origin, default))).Code);
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal("forecast_expired", (await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, source, Origin, default))).Code);
        forecast = await Service.ForecastAsync(admin, new() { ProductId = product.Id }, Origin, default);
        var p = await db.BaseProducts.SingleAsync(); p.StockQuantity = 1; await db.SaveChangesAsync(); source.SourceForecastId = forecast.Id;
        Assert.Equal("forecast_stale", (await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, source, Origin, default))).Code);
        Assert.Empty(await db.PurchaseOrders.ToListAsync());
    }
    [Fact]
    public async Task GOL024_DraftHasUniqueNumberExactTotalsAndNoStockSideEffects()
    {
        var stock = await Stock(); var movements = await db.InventoryMovements.CountAsync(); var request = Purchase();
        var order = await Service.CreatePurchaseAsync(admin, request, Origin, default); var retry = await Service.CreatePurchaseAsync(admin, request, Origin, default);
        Assert.Equal(PurchaseOrderStatuses.Draft, order.Status); Assert.Equal(3703.68m, order.Total); Assert.Equal(3703.68m, Assert.Single(order.Lines).Total);
        Assert.StartsWith("OC-", order.Number); Assert.Equal(order.Id, retry.Id); Assert.Equal(stock, await Stock()); Assert.Equal(movements, await db.InventoryMovements.CountAsync());
        var second = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default); Assert.NotEqual(second.Number, order.Number); Assert.Equal(2, await db.PurchaseOrders.CountAsync());
    }
    [Fact]
    public async Task GOL024_IncompleteOrderIdentifiesAllRequiredFieldsAndCreatesNothing()
    {
        var request = new PurchaseOrderCreateRequest { RequestId = Guid.NewGuid(), Lines = [new() { ProductId = product.Id }] };
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, request, Origin, default));
        Assert.Contains("SupplierId", ex.Errors!.Keys); Assert.Contains("ExpectedDate", ex.Errors.Keys);
        Assert.Contains("Lines[0].Quantity", ex.Errors.Keys); Assert.Contains("Lines[0].UnitCost", ex.Errors.Keys); Assert.Empty(await db.PurchaseOrders.ToListAsync());
    }
    [Theory]
    [InlineData("supplier")] [InlineData("product")] [InlineData("category")] [InlineData("other_supplier")]
    public async Task GOL024_UnavailableRecordsRejectWholeOrder(string kind)
    {
        if (kind == "supplier") supplier.IsActive = false;
        if (kind == "product") product.IsActive = false;
        if (kind == "category") category.IsActive = false;
        if (kind == "other_supplier") product.SupplierId = Guid.NewGuid(); await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, Purchase(), Origin, default));
        Assert.NotEmpty(ex.Errors!); Assert.Empty(await db.PurchaseOrders.ToListAsync()); Assert.Empty(await db.PurchaseOrderLines.ToListAsync()); Assert.Equal(12, await Stock());
    }
    [Fact]
    public async Task GOL024_InvalidLinesDuplicateProductsAndConflictingRetryAreRejected()
    {
        var request = Purchase(); request.Lines = [new() { ProductId = product.Id, Quantity = 1, UnitCost = 1.001m }, new() { ProductId = product.Id, Quantity = 0, UnitCost = -1 }];
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, request, Origin, default));
        Assert.Contains("Lines[0].UnitCost", ex.Errors!.Keys); Assert.Contains("Lines[1].Quantity", ex.Errors.Keys); Assert.Contains("Lines[1].ProductId", ex.Errors.Keys);
        request = Purchase(); await Service.CreatePurchaseAsync(admin, request, Origin, default); request.Lines[0].Quantity = 5;
        Assert.Equal("request_conflict", (await Assert.ThrowsAsync<SecurityFault>(() => Service.CreatePurchaseAsync(admin, request, Origin, default))).Code); Assert.Equal(1, await db.PurchaseOrders.CountAsync());
    }
    [Fact]
    public async Task GOL024_CatalogEditsDoNotRewriteHistoricalProductNamesOrCosts()
    {
        var order = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        product.Name = "Nombre nuevo"; product.Sku = "AML-NUEVO"; product.UnitCost = 9999; await db.SaveChangesAsync();
        var history = await Service.PurchaseAsync(admin, order.Id, Origin, default); var line = Assert.Single(history.Lines);
        Assert.Equal("Suéter original", line.Name); Assert.Equal("AML-SUPPLY-001", line.Sku); Assert.Equal(1234.56m, line.UnitCost);
    }
    [Fact]
    public async Task GOL025_DraftApprovalValidatesAndRegistersApprovalAndSend()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var approved = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default);
        Assert.Equal(PurchaseOrderStatuses.Approved, approved.Status);
        Assert.NotNull(approved.ApprovedAtUtc); Assert.NotNull(approved.SentAtUtc);
        Assert.Equal(admin.UserId, approved.ApprovedByUserId); Assert.Equal("Administradora Prueba", approved.ApprovedByName);
        var eventLog = Assert.Single(audit.Events, e => e.Action == "purchase_approve_send" && e.Outcome == "Exitoso");
        Assert.Contains("Aprobada", eventLog.AfterJson);
    }
    [Fact]
    public async Task GOL025_InvalidLineBlocksApprovalAndIdentifiesLineToFix()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var line = await db.PurchaseOrderLines.SingleAsync(l => l.PurchaseOrderId == created.Id);
        line.Quantity = 0; await db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default));
        Assert.Equal("purchase_invalid_lines", ex.Code); Assert.Contains("Lines[0].Quantity", ex.Errors!.Keys);
        var persisted = await db.PurchaseOrders.AsNoTracking().SingleAsync(o => o.Id == created.Id);
        Assert.Equal(PurchaseOrderStatuses.Draft, persisted.Status); Assert.Null(persisted.ApprovedAtUtc);
    }
    [Fact]
    public async Task GOL025_AlreadyApprovedOrderIsIdempotentAndKeepsOriginalApprovalDate()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var first = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default);
        var second = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, new() { Revision = Guid.NewGuid(), Confirmed = false }, Origin, default);
        Assert.Equal(first.ApprovedAtUtc, second.ApprovedAtUtc); Assert.Equal(first.SentAtUtc, second.SentAtUtc);
        Assert.Equal(PurchaseOrderStatuses.Approved, second.Status);
    }
    [Fact]
    public async Task GOL025_UnauthorizedApprovalAttemptIsBlockedAndAudited()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ApproveAndSendPurchaseAsync(logistics, created.Id, Approve(created.Revision), Origin, default));
        Assert.Equal("forbidden", ex.Code);
        var persisted = await db.PurchaseOrders.AsNoTracking().SingleAsync(o => o.Id == created.Id);
        Assert.Equal(PurchaseOrderStatuses.Draft, persisted.Status);
        Assert.Contains(audit.Events, e => e.Action == "supply_access_denied" && e.Outcome == "Rechazado");
    }
    [Fact]
    public async Task GOL026_FullReceptionMovesStockAndMarksOrderAsReceived()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var approved = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default);
        var before = await Stock();
        var result = await Service.ReceivePurchaseAsync(admin, approved.Id, Receive(approved.Revision), Origin, default);
        Assert.False(result.IsDuplicateDocument);
        Assert.Equal(PurchaseOrderStatuses.Received, result.Order.Status);
        Assert.Equal(before + 3, await Stock());
        Assert.Equal(3, Assert.Single(result.Order.Lines).ReceivedQuantity);
    }
    [Fact]
    public async Task GOL026_PartialReceptionKeepsPendingAndSetsPartiallyReceived()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var approved = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default);
        var result = await Service.ReceivePurchaseAsync(admin, approved.Id, Receive(approved.Revision, quantity: 1), Origin, default);
        Assert.Equal(PurchaseOrderStatuses.PartiallyReceived, result.Order.Status);
        Assert.Equal(1, Assert.Single(result.Order.Lines).ReceivedQuantity);
    }
    [Fact]
    public async Task GOL026_OverPendingQuantityIsRejectedWithLineError()
    {
        var created = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        var approved = await Service.ApproveAndSendPurchaseAsync(admin, created.Id, Approve(created.Revision), Origin, default);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ReceivePurchaseAsync(admin, approved.Id, Receive(approved.Revision, quantity: 4), Origin, default));
        Assert.Equal("purchase_receipt_invalid", ex.Code);
        Assert.Contains("Lines[0].QuantityReceived", ex.Errors!.Keys);
        var persisted = await db.PurchaseOrders.AsNoTracking().SingleAsync(o => o.Id == approved.Id);
        Assert.Equal(PurchaseOrderStatuses.Approved, persisted.Status);
    }
    [Fact]
    public async Task GOL026_DuplicateSupplierDocumentReturnsExistingReceptionWithoutStockChange()
    {
        var firstOrder = await Service.CreatePurchaseAsync(admin, Purchase(), Origin, default);
        firstOrder = await Service.ApproveAndSendPurchaseAsync(admin, firstOrder.Id, Approve(firstOrder.Revision), Origin, default);
        var firstReception = await Service.ReceivePurchaseAsync(admin, firstOrder.Id, Receive(firstOrder.Revision, document: "FAC-DUP"), Origin, default);
        var stockAfterFirst = await Stock();

        var secondRequest = Purchase(); secondRequest.RequestId = Guid.NewGuid();
        var secondOrder = await Service.CreatePurchaseAsync(admin, secondRequest, Origin, default);
        secondOrder = await Service.ApproveAndSendPurchaseAsync(admin, secondOrder.Id, Approve(secondOrder.Revision), Origin, default);
        var ex = await Assert.ThrowsAsync<SecurityFault>(() => Service.ReceivePurchaseAsync(admin, secondOrder.Id, Receive(secondOrder.Revision, quantity: 1, document: "FAC-DUP"), Origin, default));
        Assert.Equal("supplier_document_duplicate", ex.Code);
        Assert.Equal(stockAfterFirst, await Stock());

        var retry = await Service.ReceivePurchaseAsync(admin, firstOrder.Id, Receive(firstReception.Order.Revision, quantity: 3, document: "FAC-DUP"), Origin, default);
        Assert.True(retry.IsDuplicateDocument);
        Assert.Equal(stockAfterFirst, await Stock());
    }
}
