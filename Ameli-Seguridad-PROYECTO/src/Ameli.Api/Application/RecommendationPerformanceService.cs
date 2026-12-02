using System.Diagnostics;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ameli.Api.Application;

public sealed class RecommendationPerformanceService(SecurityDbContext db, ProductInformationService products,
    IProfileRecommendationEngine engine, TimeProvider clock)
{
    private const string RulesVersion = "IAR-RULES-V2";

    public async Task<RecommendationPerformanceView> SnapshotAsync(Actor actor, CancellationToken ct)
    {
        var admin = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == actor.UserId && u.IsActive && u.RoleName == Roles.Administrator, ct)
            ?? throw new SecurityFault("forbidden", "Acceso no permitido.", 403);

        var source = await db.Pets.AsNoTracking()
            .Where(p => p.IsActive && p.AllergiesDeclared && p.HeightCm > 0 && p.WeightKg > 0)
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Select(p => new { Pet = p, p.Name, p.Species, p.Breed })
            .FirstOrDefaultAsync(ct);

        var fallback = source is null;
        var pet = source?.Pet ?? new PetProfile
        {
            Name = "Perfil simulado IAR-006",
            Species = ProductSpecies.Dog,
            Breed = "Mestiza",
            HeightCm = 32,
            WeightKg = 9,
            AllergiesDeclared = true,
            Allergies = "",
            ColorsJson = "[\"Azul\"]",
            MaterialsJson = "[\"Algodon\"]",
            GarmentTypesJson = "[\"Sueter\"]",
            StylesJson = "[\"Clasico\"]",
            IsActive = true
        };

        var candidates = await products.ProductsAsync(new PublicCatalogQuery { PageSize = 100 }, ct);
        if (candidates.Count == 0)
            return new RecommendationPerformanceView(
                "no_candidates",
                "No hay productos activos para ejecutar la evaluación de rendimiento.",
                RulesVersion,
                clock.GetUtcNow(),
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                fallback,
                fallback ? "Perfil simulado (sin mascotas activas)" : $"{source!.Name} · {source.Species}"
            );

        const int iterations = 12;
        _ = engine.Recommend(pet, candidates);
        List<decimal> samples = [];
        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
        var recommendedCount = 0;
        for (var i = 0; i < iterations; i++)
        {
            var watch = Stopwatch.StartNew();
            var result = engine.Recommend(pet, candidates);
            watch.Stop();
            recommendedCount = result.Count;
            samples.Add((decimal)watch.Elapsed.TotalMilliseconds);
        }
        var allocated = Math.Max(0, GC.GetTotalAllocatedBytes(false) - allocatedBefore);
        var ordered = samples.OrderBy(x => x).ToArray();
        var p95Index = Math.Clamp((int)Math.Ceiling(ordered.Length * 0.95m) - 1, 0, ordered.Length - 1);

        db.Events.Add(new SecurityEvent
        {
            OccurredAtUtc = clock.GetUtcNow(),
            ActorUserId = admin.Id,
            ActorName = admin.Name,
            ActorEmail = admin.Email,
            ActorRole = admin.RoleName,
            SessionId = actor.SessionId,
            Action = "recommendation_performance_snapshot",
            Outcome = "Exitoso",
            Module = "Recomendaciones",
            Entity = "recommendation_engine",
            EntityId = "IAR-006"
        });
        await db.SaveChangesAsync(ct);

        return new RecommendationPerformanceView(
            "ok",
            "Evaluación de rendimiento completada.",
            RulesVersion,
            clock.GetUtcNow(),
            iterations,
            candidates.Count,
            recommendedCount,
            decimal.Round(samples.Average(), 3),
            decimal.Round(ordered[p95Index], 3),
            decimal.Round(samples.Max(), 3),
            allocated,
            fallback,
            fallback ? "Perfil simulado (sin mascotas activas)" : $"{source!.Name} · {source.Species}"
        );
    }
}
