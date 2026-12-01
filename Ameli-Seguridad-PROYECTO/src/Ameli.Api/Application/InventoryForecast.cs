using Ameli.Api.Domain;
using Ameli.Contracts;

namespace Ameli.Api.Application;

public static class InventoryForecast
{
    public static InventoryRisk Evaluate(BaseProduct product, IReadOnlyList<long> completedDays, DateOnly today, AnalyticsOptions options)
    {
        decimal? demand = completedDays.Count >= 7
            ? decimal.Round(completedDays.TakeLast(14).Average(x => (decimal)x) * options.ForecastHorizonDays, 2) : null;
        decimal? accuracy = null;
        // Rolling-origin validation: every held-out day uses only its preceding 14 days.
        if (completedDays.Count >= 28)
        {
            decimal error = 0, actual = 0;
            for (var i = completedDays.Count - 14; i < completedDays.Count; i++)
            {
                var predicted = completedDays.Skip(i - 14).Take(14).Average(x => (decimal)x);
                actual += completedDays[i]; error += Math.Abs(predicted - completedDays[i]);
            }
            if (actual > 0) accuracy = decimal.Round(Math.Max(0, 100m * (1m - error / actual)), 2);
        }
        var review = !accuracy.HasValue || accuracy.Value < options.AccuracyTargetPercent;
        var warning = !accuracy.HasValue
            ? "Exactitud sin validar: se requieren 28 días completos y ventas en la validación. Revisión humana obligatoria."
            : review ? $"Exactitud validada inferior al objetivo del {options.AccuracyTargetPercent}%. Revisión humana obligatoria."
            : "Proyección orientativa con validación histórica; revisa proveedor y plazo de entrega.";
        var target = demand.HasValue ? (int)Math.Min(int.MaxValue, decimal.Ceiling(demand.Value + product.MinimumStock)) : product.MinimumStock;
        var risk = demand is null ? "Datos insuficientes"
            : product.StockQuantity < target ? "Quiebre"
            : product.StockQuantity > Math.Max(1L, target) * 2L ? "Exceso" : "Óptimo";
        var quantity = risk == "Quiebre" ? Math.Max(0, target - product.StockQuantity) : 0;
        var date = today;
        if (demand is > 0)
        {
            var coverage = Math.Max(0m, product.StockQuantity - product.MinimumStock) / (demand.Value / options.ForecastHorizonDays);
            date = today.AddDays((int)Math.Min(3650, decimal.Floor(coverage)));
        }
        return new(product.Id, product.Revision, product.Sku, product.Name, risk, product.StockQuantity,
            product.MinimumStock, demand, options.ForecastHorizonDays, accuracy,
            review ? "Baja" : "Validada históricamente", date, quantity, review, warning, completedDays.Count);
    }
}
