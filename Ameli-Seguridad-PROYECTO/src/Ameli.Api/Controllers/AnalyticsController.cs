using System.Security.Claims;
using Ameli.Api.Application;
using Ameli.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ameli.Api.Controllers;

[ApiController, Route("api/v1/analytics"), Authorize(Roles = Roles.Administrator)]
public sealed class AnalyticsController(AnalyticsService analytics, AnalyticsExportService exports) : ControllerBase
{
    private Actor Actor => new(Guid.Parse(User.FindFirstValue("sub")!), Guid.Parse(User.FindFirstValue("sid")!));
    [HttpGet("report")]
    public Task<AnalyticsReportView> Report([FromQuery] AnalyticsQuery query, CancellationToken ct) => analytics.ReportAsync(Actor, query, ct);
    [HttpPost("export")]
    public async Task<IActionResult> Export(AnalyticsExportRequest request, CancellationToken ct)
    {
        var result = await exports.ExportAsync(Actor, request, ct);
        return File(result.Bytes, result.ContentType, result.FileName);
    }
    [HttpPost("purchase-drafts")]
    public Task<PurchaseDraftView> CreateDraft(PurchaseDraftRequest request, CancellationToken ct) => analytics.CreatePurchaseDraftAsync(Actor, request, ct);
}
