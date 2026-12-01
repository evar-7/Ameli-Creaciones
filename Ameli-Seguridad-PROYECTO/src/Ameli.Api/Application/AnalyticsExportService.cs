using Ameli.Contracts;

namespace Ameli.Api.Application;

public sealed record AnalyticsExportFile(byte[] Bytes, string ContentType, string FileName);
public sealed class AnalyticsExportService(AnalyticsService analytics, AnalyticsSnapshotStore snapshots,
    IAnalyticsReportWriter writer, ILogger<AnalyticsExportService> logger)
{
    public async Task<AnalyticsExportFile> ExportAsync(Actor actor, AnalyticsExportRequest request, CancellationToken ct)
    {
        await analytics.RequireAdminAsync(actor, ct);
        var snapshot = snapshots.Get(actor, request.SnapshotId);
        if (request.Format is not ("xlsx" or "pdf") || request.Report is not ("sales" or "purchases" or "trends" or "inventory" or "all"))
            throw new SecurityFault("invalid_export", "Selecciona un reporte y formato válidos.");
        try
        {
            ct.ThrowIfCancellationRequested();
            var bytes = writer.Write(snapshot, request.Report, request.Format);
            if (bytes.Length == 0) throw new InvalidOperationException("La exportación quedó vacía.");
            var type = request.Format == "pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            logger.LogInformation("Exportación ABI {Report} {Format} completada; referencia {SnapshotId}.", request.Report, request.Format, request.SnapshotId);
            return new(bytes, type, $"Ameli-{request.Report}-{snapshot.Filters.DateFrom:yyyyMMdd}-{snapshot.Filters.DateTo:yyyyMMdd}.{request.Format}");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Falló exportación ABI {Report} {Format}; referencia {SnapshotId}.", request.Report, request.Format, request.SnapshotId);
            throw new SecurityFault("export_failed", "No se pudo generar el archivo completo. Conservamos el reporte y los filtros; puedes reintentar.", 503);
        }
    }
}
