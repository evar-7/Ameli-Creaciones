using Ameli.Contracts;
using Microsoft.AspNetCore.Antiforgery;

namespace Ameli.Web.Security;

public static class SupplyEndpoints
{
    public static void MapSupplyEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/account/supply").RequireAuthorization(p => p.RequireRole(Roles.Administrator));
        group.AddEndpointFilter(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
            {
                try { await context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context.HttpContext); }
                catch (AntiforgeryValidationException) { return Results.BadRequest(new ApiError("invalid_form", "El formulario expiró. Recarga la página.")); }
            }
            return await next(context);
        });
        group.MapGet("/suppliers/{id:guid}", (Guid id, SecurityApiClient api, CancellationToken ct) => api.SendAsync<SupplierEditView>(HttpMethod.Get, $"admin/catalog/suppliers/{id}", ct: ct));
        group.MapPut("/suppliers/{id:guid}", (Guid id, SupplierUpdateRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<SupplierEditView>(HttpMethod.Put, $"admin/catalog/suppliers/{id}", request, ct));
        group.MapPut("/suppliers/{id:guid}/availability", (Guid id, SupplierAvailabilityRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<SupplierEditView>(HttpMethod.Put, $"admin/catalog/suppliers/{id}/availability", request, ct));
        group.MapGet("/inventory", (HttpContext context, SecurityApiClient api) => api.SendAsync<InventoryResult>(HttpMethod.Get, "admin/supply/inventory" + context.Request.QueryString, ct: context.RequestAborted));
        group.MapGet("/inventory/{id:guid}/movements", (Guid id, HttpContext context, SecurityApiClient api) => api.SendAsync<PagedResult<InventoryMovementView>>(HttpMethod.Get, $"admin/supply/inventory/{id}/movements" + context.Request.QueryString, ct: context.RequestAborted));
        group.MapPost("/inventory/adjustments", (InventoryAdjustmentRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<InventoryMovementView>(HttpMethod.Post, "admin/supply/inventory/adjustments", request, ct));
        group.MapPost("/forecasts", (DemandForecastRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<DemandForecastView>(HttpMethod.Post, "admin/supply/forecasts", request, ct));
        group.MapGet("/purchases/options", (HttpContext context, SecurityApiClient api) => api.SendAsync<PurchaseOrderOptions>(HttpMethod.Get, "admin/supply/purchases/options" + context.Request.QueryString, ct: context.RequestAborted));
        group.MapGet("/purchases", (HttpContext context, SecurityApiClient api) => api.SendAsync<PagedResult<PurchaseOrderView>>(HttpMethod.Get, "admin/supply/purchases" + context.Request.QueryString, ct: context.RequestAborted));
        group.MapGet("/purchases/{id:guid}", (Guid id, SecurityApiClient api, CancellationToken ct) => api.SendAsync<PurchaseOrderView>(HttpMethod.Get, $"admin/supply/purchases/{id}", ct: ct));
        group.MapPost("/purchases", (PurchaseOrderCreateRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<PurchaseOrderView>(HttpMethod.Post, "admin/supply/purchases", request, ct));
        group.MapPost("/purchases/{id:guid}/approve-send", (Guid id, PurchaseOrderApproveRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<PurchaseOrderView>(HttpMethod.Post, $"admin/supply/purchases/{id}/approve-send", request, ct));
        group.MapPost("/purchases/{id:guid}/receive", (Guid id, PurchaseOrderReceiveRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<PurchaseOrderReceptionResult>(HttpMethod.Post, $"admin/supply/purchases/{id}/receive", request, ct));
        group.MapPost("/purchases/{id:guid}/cancel", (Guid id, PurchaseOrderCancelRequest request, SecurityApiClient api, CancellationToken ct) => api.SendAsync<PurchaseOrderView>(HttpMethod.Post, $"admin/supply/purchases/{id}/cancel", request, ct));
    }
}
