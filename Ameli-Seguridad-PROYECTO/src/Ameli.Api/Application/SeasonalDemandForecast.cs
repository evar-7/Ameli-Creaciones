using Ameli.Api.Domain;
using Ameli.Contracts;

namespace Ameli.Api.Application;

public static class SeasonalDemandForecast
{
    public const int TrainingDays = 56;
    public const decimal AccuracyTarget = 85m;
    public static DemandForecastView Evaluate(BaseProduct product, IReadOnlyList<long> completedDays, DateOnly firstDay,
        DateOnly today, int horizon, DateTimeOffset now)
    {
        if (horizon is not (7 or 30 or 90)) throw new ArgumentOutOfRangeException(nameof(horizon));
        var enough = completedDays.Count >= TrainingDays && completedDays.Count(x => x > 0) >= 8;
        decimal[] Project(int stop, DateOnly start)
        {
            var from = stop - TrainingDays;
            var weekdays = Enumerable.Range(from, TrainingDays).GroupBy(i => firstDay.AddDays(i).DayOfWeek)
                .ToDictionary(g => g.Key, g => g.Average(i => (decimal)completedDays[i]));
            return Enumerable.Range(0, horizon).Select(i => weekdays.GetValueOrDefault(start.AddDays(i).DayOfWeek)).ToArray();
        }
        var daily = enough ? Project(completedDays.Count, today) : [];
        decimal? estimate = enough ? decimal.Round(daily.Sum(), 2) : null;
        decimal? accuracy = null;
        if (enough && completedDays.Count >= TrainingDays + 3 * horizon)
        {
            decimal error = 0, actual = 0;
            for (var stop = completedDays.Count - 3 * horizon; stop < completedDays.Count; stop += horizon)
            {
                var predictions = Project(stop, firstDay.AddDays(stop));
                for (var i = 0; i < horizon; i++) { error += Math.Abs(predictions[i] - completedDays[stop + i]); actual += completedDays[stop + i]; }
            }
            if (actual > 0) accuracy = decimal.Round(Math.Max(0, 100m * (1 - error / actual)), 2);
        }
        var review = !accuracy.HasValue || accuracy < AccuracyTarget;
        var quantity = Math.Max(0m, decimal.Ceiling((estimate ?? 0) + product.MinimumStock - product.StockQuantity));
        var suggested = (int)Math.Min(100000, quantity);
        var projected = estimate.HasValue ? product.StockQuantity - estimate.Value : (decimal?)null;
        var alert = product.StockQuantity < product.MinimumStock || projected < product.MinimumStock;
        var date = today;
        if (enough && product.StockQuantity >= product.MinimumStock)
        {
            decimal balance = product.StockQuantity; date = today.AddDays(horizon);
            for (var i = 0; i < daily.Length; i++)
            {
                balance -= daily[i];
                if (balance < product.MinimumStock) { date = today.AddDays(Math.Max(0, i - 1)); break; }
            }
        }
        var message = !enough ? "Historial o estacionalidad semanal insuficientes. Confianza Baja: se usa el stock mínimo como referencia, sin predicción validada."
            : !accuracy.HasValue ? $"Estimación estacional disponible; falta validación de tres ventanas de {horizon} días. Revisión humana obligatoria."
            : accuracy < AccuracyTarget ? "La exactitud validada es inferior al objetivo del 85%. Revisión humana obligatoria."
            : "Predicción con validación histórica; el 85% es un objetivo, no una garantía futura.";
        if (quantity > 100000) message += " La sugerencia supera el límite por línea; revisa y planifica compras separadas.";
        var id = Guid.NewGuid();
        return new(id, product.Id, product.Sku, product.Name, product.SupplierId, horizon, product.StockQuantity,
            product.MinimumStock, estimate, projected, date, suggested, review ? "Baja" : "Validada históricamente",
            accuracy.HasValue, accuracy, AccuracyTarget, !enough, alert, review, completedDays.Count, message,
            "Estacionalidad semanal: media por día de la semana de 56 días completos. Validación WAPE en tres ventanas posteriores del mismo horizonte; cada ventana usa solo sus 56 días previos. Fecha sugerida sin asumir plazos del proveedor.",
            now, suggested > 0 ? $"/administracion/compras/nueva?prediccion={id}" : "");
    }
}
