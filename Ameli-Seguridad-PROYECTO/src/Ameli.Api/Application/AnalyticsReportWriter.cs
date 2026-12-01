using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Ameli.Contracts;

namespace Ameli.Api.Application;

public sealed record ReportTable(string Title, string[] Columns, IReadOnlyList<object?[]> Rows);
public interface IAnalyticsReportWriter
{
    byte[] Write(AnalyticsReportView report, string reportName, string format);
}

public sealed class AnalyticsReportWriter : IAnalyticsReportWriter
{
    public byte[] Write(AnalyticsReportView report, string reportName, string format)
    {
        var tables = Tables(report, reportName);
        return format switch { "xlsx" => Xlsx(report, tables), "pdf" => UnicodeReportPdf.Write(Metadata(report), tables),
            _ => throw new ArgumentException("Formato inválido.", nameof(format)) };
    }
    public static string[] Metadata(AnalyticsReportView r) =>
    [
        "Ameli · Reporte de análisis del negocio",
        $"Periodo: {r.Filters.DateFrom:yyyy-MM-dd} a {r.Filters.DateTo:yyyy-MM-dd} (Costa Rica, UTC-6)",
        $"Periodo anterior: {r.Filters.PreviousFrom:yyyy-MM-dd} a {r.Filters.PreviousTo:yyyy-MM-dd}",
        $"Canal: {Text(r.Filters.Channel)} · Estado: {Text(r.Filters.OrderStatus)} · Segmento: {Text(r.Filters.Segment)}",
        $"Categoría: {r.Filters.CategoryName} · Especie: {Text(r.Filters.Species)} · Comparación por especie: {(r.Filters.CompareSpecies ? "Sí" : "No")}",
        $"Actualizado: {r.UpdatedAtUtc.ToOffset(AnalyticsService.BusinessOffset):yyyy-MM-dd HH:mm:ss zzz}",
        $"Última transacción del periodo: {(r.LastTransactionAtUtc.HasValue ? r.LastTransactionAtUtc.Value.ToOffset(AnalyticsService.BusinessOffset).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) : "Sin transacciones")}",
        $"Corte actual: {r.Filters.DataEndUtc:O} · Corte anterior equivalente: {r.Filters.PreviousDataEndUtc:O}",
        $"Referencia: {r.SnapshotId}", r.Methodology,
        r.RecommendationMetricsAvailable ? "Recomendaciones: métricas disponibles." : "Recomendaciones: no aplican al filtro de estado de pedido.",
        "Datos de clientes agregados. Importes en CRC. Las órdenes de reposición son borradores para revisión.",
        r.HasLegacyProductDimensions ? "Advertencia: hay atributos históricos recuperados del catálogo al migrar; pueden diferir del producto vendido originalmente." : "Atributos de los productos capturados al vender."
    ];
    private static string Text(string value) => value.Length == 0 ? "Todos" : value == "new" ? "Nuevos" : value == "returning" ? "Recurrentes" : value;

    private static List<ReportTable> Tables(AnalyticsReportView r, string selected)
    {
        if (selected is not ("sales" or "purchases" or "trends" or "inventory" or "all")) throw new ArgumentException("Reporte inválido.", nameof(selected));
        var tables = new List<ReportTable>();
        if (selected is "sales" or "all")
        {
            tables.Add(new("Indicadores de ventas", ["Indicador", "Periodo actual", "Periodo anterior"],
            [ ["Ventas CRC", r.Dashboard.Current.Sales, r.Dashboard.Previous.Sales], ["Pedidos", r.Dashboard.Current.Orders, r.Dashboard.Previous.Orders],
              ["Ticket promedio CRC", r.Dashboard.Current.AverageTicket, r.Dashboard.Previous.AverageTicket], ["Unidades", r.Dashboard.Current.Units, r.Dashboard.Previous.Units],
              ["Variación ventas %", r.Dashboard.SalesChangePercent, null], ["Estado", r.Dashboard.Message, null] ]));
            tables.Add(new("Ventas por día", ["Fecha", "Ventas CRC", "Pedidos", "Unidades"],
                r.Dashboard.Days.Select(x => new object?[] { x.Date, x.Sales, x.Orders, x.Units }).ToArray()));
        }
        if (selected is "purchases" or "all")
        {
            tables.Add(new("Comportamiento de compra", ["Indicador", "Valor"],
            [ ["Clientes", r.Purchases.Customers], ["Nuevos", r.Purchases.NewCustomers], ["Recurrentes", r.Purchases.ReturningCustomers],
              ["Frecuencia (pedidos/cliente)", r.Purchases.Frequency], ["Gasto CRC", r.Purchases.Spending],
              ["Gasto promedio por cliente CRC", r.Purchases.AverageCustomerSpending], ["Recurrencia %", r.Purchases.RecurrencePercent], ["Estado", r.Purchases.Message] ]));
            tables.Add(new("Segmentos agregados", ["Segmento", "Clientes", "Pedidos", "Gasto CRC", "Frecuencia", "Gasto medio CRC"],
                r.Purchases.Cohorts.Select(x => new object?[] { x.Segment, x.Customers, x.Orders, x.Spending, x.Frequency, x.AverageCustomerSpending }).ToArray()));
            tables.Add(new("Productos preferidos", ["Producto ID", "Nombre", "Unidades", "Pedidos", "Gasto atribuido CRC"],
                r.Purchases.Products.Select(x => new object?[] { x.ProductId, x.Name, x.Units, x.Orders, x.Spending }).ToArray()));
        }
        if (selected is "trends" or "all")
            tables.Add(new("Tendencias por especie", ["Especie", "Dimensión", "Valor", "Unidades", "Unidades anteriores", "Recomendaciones", "Recomendaciones anteriores", "Variación ventas %", "Base ventas", "Base recomendaciones", "% ventas", "% recomendaciones", "Muestra ventas", "Muestra recomendaciones", "Estado de muestra"],
                r.Trends.Select(x => new object?[] { x.Species, x.Dimension, x.Value, x.Units, x.PreviousUnits,
                    r.RecommendationMetricsAvailable ? x.Recommendations : null, r.RecommendationMetricsAvailable ? x.PreviousRecommendations : null,
                    x.VariationPercent, x.SalesBase, r.RecommendationMetricsAvailable ? x.RecommendationBase : null,
                    x.SalesSharePercent, r.RecommendationMetricsAvailable ? x.RecommendationSharePercent : null,
                    x.SalesSamples, r.RecommendationMetricsAvailable ? x.RecommendationSamples : null,
                    x.InsufficientSample ? "Muestra insuficiente" : "Indicador descriptivo" }).ToArray()));
        if (selected is "inventory" or "all")
            tables.Add(new("Riesgos de inventario", ["Producto ID", "SKU", "Producto", "Riesgo", "Stock actual", "Mínimo", "Demanda estimada", "Horizonte días", "Exactitud validada %", "Confianza", "Fecha sugerida", "Cantidad a comprar", "Revisión humana", "Advertencia", "Días completos"],
                r.Inventory.Select(x => new object?[] { x.ProductId, x.Sku, x.Name, x.Risk, x.Stock, x.MinimumStock, x.EstimatedDemand,
                    x.HorizonDays, x.ValidatedAccuracyPercent, x.Confidence, x.SuggestedDate, x.SuggestedQuantity,
                    x.RequiresHumanReview ? "Obligatoria" : "Recomendada", x.Warning, x.ObservedDays }).ToArray()));
        return tables;
    }

    private static byte[] Xlsx(AnalyticsReportView r, IReadOnlyList<ReportTable> tables)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace package = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace content = "http://schemas.openxmlformats.org/package/2006/content-types";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Put(string path, XElement xml)
            {
                var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                using var stream = entry.Open(); xml.Save(stream);
            }
            Put("[Content_Types].xml", new XElement(content + "Types",
                new XElement(content + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(content + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(content + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                Enumerable.Range(1, tables.Count).Select(i => new XElement(content + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{i}.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
            Put("_rels/.rels", new XElement(package + "Relationships", new XElement(package + "Relationship",
                new XAttribute("Id", "rId1"), new XAttribute("Type", rel.NamespaceName + "/officeDocument"), new XAttribute("Target", "xl/workbook.xml"))));
            Put("xl/workbook.xml", new XElement(ns + "workbook", new XAttribute(XNamespace.Xmlns + "r", rel), new XElement(ns + "sheets",
                tables.Select((t, i) => new XElement(ns + "sheet", new XAttribute("name", t.Title[..Math.Min(t.Title.Length, 31)]),
                    new XAttribute("sheetId", i + 1), new XAttribute(rel + "id", "rId" + (i + 1)))))));
            Put("xl/_rels/workbook.xml.rels", new XElement(package + "Relationships", tables.Select((t, i) => new XElement(package + "Relationship",
                new XAttribute("Id", "rId" + (i + 1)), new XAttribute("Type", rel.NamespaceName + "/worksheet"), new XAttribute("Target", $"worksheets/sheet{i + 1}.xml")))));
            for (var i = 0; i < tables.Count; i++)
            {
                var table = tables[i];
                var rows = Metadata(r).Select(s => new object?[] { s }).ToList();
                rows.Add([table.Title]); rows.Add(table.Columns.Cast<object?>().ToArray());
                rows.AddRange(table.Rows.Count > 0 ? table.Rows : new[] { new object?[] { "Sin registros para los filtros seleccionados." } });
                static string Column(int index)
                {
                    var name = "";
                    for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
                    return name;
                }
                XElement Cell(object? value, int row, int col)
                {
                    var cell = new XElement(ns + "c", new XAttribute("r", Column(col) + (row + 1)));
                    if (value is null) return cell;
                    if (value is decimal or int or long)
                        cell.Add(new XAttribute("t", "n"), new XElement(ns + "v", Convert.ToString(value, CultureInfo.InvariantCulture)));
                    else
                    {
                        var text = Format(value);
                        // inlineStr never interprets user supplied strings as Excel formulae.
                        var safe = string.Concat(text.EnumerateRunes().Where(ch => ch.Value is 9 or 10 or 13
                            || ch.Value is >= 32 and <= 0xd7ff or >= 0xe000 and <= 0xfffd or >= 0x10000 and <= 0x10ffff).Select(ch => ch.ToString()));
                        cell.Add(new XAttribute("t", "inlineStr"), new XElement(ns + "is", new XElement(ns + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), safe)));
                    }
                    return cell;
                }
                Put($"xl/worksheets/sheet{i + 1}.xml", new XElement(ns + "worksheet",
                    new XElement(ns + "cols", Enumerable.Range(1, table.Columns.Length).Select(c => new XElement(ns + "col", new XAttribute("min", c), new XAttribute("max", c), new XAttribute("width", 26), new XAttribute("customWidth", 1)))),
                    new XElement(ns + "sheetData", rows.Select((row, ri) => new XElement(ns + "row", new XAttribute("r", ri + 1), row.Select((v, ci) => Cell(v, ri, ci)))))));
            }
        }
        return buffer.ToArray();
    }
    public static string Format(object? value) => value switch
    { null => "Sin base / no disponible", DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), decimal d => d.ToString("0.##", CultureInfo.InvariantCulture), _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "" };
}
