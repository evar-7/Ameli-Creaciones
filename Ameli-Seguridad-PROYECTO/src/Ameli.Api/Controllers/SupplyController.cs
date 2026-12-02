using System.Security.Claims;
using Ameli.Api.Application;
using Ameli.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ameli.Api.Controllers;

[ApiController, Route("api/v1/admin/supply"), Authorize(Roles = Roles.Administrator)]
public sealed class SupplyController(SupplyService service) : ControllerBase
{
    private Actor Actor => new(Guid.Parse(User.FindFirstValue("sub")!), Guid.Parse(User.FindFirstValue("sid")!));
    [HttpGet("inventory")]
    public Task<InventoryResult> Inventory([FromQuery] InventoryQuery query, CancellationToken ct) => service.InventoryAsync(Actor, query, HttpOrigin.Create(HttpContext), ct);
    [HttpGet("inventory/{productId:guid}/movements")]
    public Task<PagedResult<InventoryMovementView>> Movements(Guid productId, [FromQuery] int page = 1, CancellationToken ct = default) => service.MovementsAsync(Actor, productId, page, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("inventory/adjustments")]
    public Task<InventoryMovementView> Adjust(InventoryAdjustmentRequest request, CancellationToken ct) => service.AdjustAsync(Actor, request, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("forecasts")]
    public Task<DemandForecastView> Forecast(DemandForecastRequest request, CancellationToken ct) => service.ForecastAsync(Actor, request, HttpOrigin.Create(HttpContext), ct);
    [HttpGet("purchases/options")]
    public Task<PurchaseOrderOptions> Options([FromQuery] Guid? forecastId, CancellationToken ct) => service.PurchaseOptionsAsync(Actor, forecastId, HttpOrigin.Create(HttpContext), ct);
    [HttpGet("purchases")]
    public Task<PagedResult<PurchaseOrderView>> Purchases([FromQuery] PurchaseOrderQuery query, CancellationToken ct) => service.PurchasesAsync(Actor, query, HttpOrigin.Create(HttpContext), ct);
    [HttpGet("purchases/{id:guid}")]
    public Task<PurchaseOrderView> Purchase(Guid id, CancellationToken ct) => service.PurchaseAsync(Actor, id, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("purchases")]
    public Task<PurchaseOrderView> Create(PurchaseOrderCreateRequest request, CancellationToken ct) => service.CreatePurchaseAsync(Actor, request, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("purchases/{id:guid}/approve-send")]
    public Task<PurchaseOrderView> ApproveSend(Guid id, PurchaseOrderApproveRequest request, CancellationToken ct) => service.ApproveAndSendPurchaseAsync(Actor, id, request, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("purchases/{id:guid}/receive")]
    public Task<PurchaseOrderReceptionResult> Receive(Guid id, PurchaseOrderReceiveRequest request, CancellationToken ct) => service.ReceivePurchaseAsync(Actor, id, request, HttpOrigin.Create(HttpContext), ct);
    [HttpPost("purchases/{id:guid}/cancel")]
    public Task<PurchaseOrderView> Cancel(Guid id, PurchaseOrderCancelRequest request, CancellationToken ct) => service.CancelPurchaseAsync(Actor, id, request, HttpOrigin.Create(HttpContext), ct);
}
