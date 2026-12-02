using System.Security.Claims;
using Ameli.Api.Application;
using Ameli.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ameli.Api.Controllers;

[ApiController, Route("api/v1/admin/recommendations"), Authorize(Roles = Roles.Administrator)]
public sealed class AdminRecommendationsController(RecommendationPerformanceService performance) : ControllerBase
{
    private Actor Actor => new(Guid.Parse(User.FindFirstValue("sub")!), Guid.Parse(User.FindFirstValue("sid")!));

    [HttpGet("performance")]
    public async Task<ActionResult<RecommendationPerformanceView>> Performance(CancellationToken ct)
    {
        try { return Ok(await performance.SnapshotAsync(Actor, ct)); }
        catch (SecurityFault fault) { return StatusCode(fault.Status, fault.ToError()); }
    }
}
