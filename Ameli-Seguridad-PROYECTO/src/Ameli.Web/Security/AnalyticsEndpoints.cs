using Ameli.Contracts;
using Microsoft.AspNetCore.Antiforgery;

namespace Ameli.Web.Security;

public static class AnalyticsEndpoints
{
    public static void MapAnalyticsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/account/analytics").RequireAuthorization(p => p.RequireRole(Roles.Administrator));
        group.AddEndpointFilter(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
            {
                try { await context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context.HttpContext); }
                catch (AntiforgeryValidationException) { return Results.BadRequest(new ApiError("invalid_form", "El formulario expiró. Recarga la página.")); }
            }
            return await next(context);
        });
        group.MapGet("/report", async (HttpContext context, SecurityApiClient api) =>
            Results.Ok(await api.SendAsync<AnalyticsReportView>(HttpMethod.Get, "analytics/report" + context.Request.QueryString, ct: context.RequestAborted)));
        group.MapPost("/export", async (AnalyticsExportRequest request, SecurityApiClient api, CancellationToken ct) =>
        {
            var bytes = await api.SendAsync<byte[]>(HttpMethod.Post, "analytics/export", request, ct);
            return Results.File(bytes, request.Format == "pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Ameli-{request.Report}.{request.Format}");
        });
        group.MapPost("/purchase-drafts", async (PurchaseDraftRequest request, SecurityApiClient api, CancellationToken ct) =>
            Results.Ok(await api.SendAsync<PurchaseDraftView>(HttpMethod.Post, "analytics/purchase-drafts", request, ct)));
    }
}
