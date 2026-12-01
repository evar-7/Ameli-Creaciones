using Ameli.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace Ameli.Api.Application;

public sealed class AnalyticsOptions
{
    public int MinimumTrendSamples { get; set; } = 5;
    public int ForecastHorizonDays { get; set; } = 7;
    public decimal AccuracyTargetPercent { get; set; } = 85;
}

public sealed class AnalyticsSnapshotStore(IMemoryCache cache)
{
    private sealed record Entry(Actor Owner, AnalyticsReportView Report);
    public void Save(Actor actor, AnalyticsReportView report) => cache.Set("analytics:" + report.SnapshotId,
        new Entry(actor, report), TimeSpan.FromMinutes(10));
    public AnalyticsReportView Get(Actor actor, Guid snapshotId)
    {
        if (!cache.TryGetValue<Entry>("analytics:" + snapshotId, out var entry)
            || entry is null || entry.Owner.UserId != actor.UserId || entry.Owner.SessionId != actor.SessionId)
            throw new SecurityFault("report_expired", "El reporte expiró. Actualiza con los mismos filtros y reintenta.", 409);
        return entry.Report;
    }
}
