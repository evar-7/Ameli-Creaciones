using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ameli.Api.Application;
using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Ameli.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ameli.Security.Tests;

public sealed class RecommendationFallbackTests : IAsyncLifetime
{
    private readonly SecurityDbContext db = new(new DbContextOptionsBuilder<SecurityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly TestClock clock = new();
    private readonly Actor actor = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly ProductCategory category = new() { Name = "Ropa" };
    private readonly PetProfile pet = new() { Name = "Luna", Species = "Perro", HeightCm = 30, WeightKg = 8, Allergies = "Lana", AllergiesDeclared = true };
    private readonly StubRanking provider = new();
    private RecommendationService Service => new(db, new(db, new(db), clock), new DbRecommendationProfileProvider(db), clock, provider, NullLogger<RecommendationService>.Instance);
    public async Task InitializeAsync()
    {
        pet.OwnerUserId = actor.UserId; db.Users.Add(new() { Id = actor.UserId, RoleName = Roles.Client }); db.Categories.Add(category); db.Pets.Add(pet); await db.SaveChangesAsync();
    }
    public Task DisposeAsync() => db.DisposeAsync().AsTask();
    private async Task<BaseProduct> Product(string name, int sold = 0, string material = "Algodón", string species = "Perro", int stock = 8, bool ambiguous = false)
    {
        var p = new BaseProduct { Name = name, CategoryId = category.Id, Species = species, Material = material, StockQuantity = stock, Style = "Casual", ColorsJson = "[\"Azul\"]" };
        db.BaseProducts.Add(p); db.ProductSizes.Add(new() { ProductId = p.Id, Name = "M", MinHeightCm = 20, MaxHeightCm = 40, MinWeightKg = 2, MaxWeightKg = 12 });
        if (ambiguous) db.ProductSizes.Add(new() { ProductId = p.Id, Name = "L", MinHeightCm = 25, MaxHeightCm = 45, MinWeightKg = 4, MaxWeightKg = 15 });
        if (sold > 0)
        {
            var order = new CustomerOrder { OwnerUserId = actor.UserId, Number = p.Id.ToString(), CreatedAtUtc = clock.GetUtcNow().AddDays(-2), PaymentStatus = "Pagado" };
            db.Orders.Add(order); db.OrderItems.Add(new() { OrderId = order.Id, ProductId = p.Id, Quantity = sold });
        }
        await db.SaveChangesAsync(); return p;
    }
    private Task<RecommendationResultView> Recommend() => Service.RecommendationsAsync(actor, new() { PetId = pet.Id }, default);
    private sealed class StubRanking : IRecommendationRankingProvider
    {
        public bool Fail = true;
        public int Calls;
        public bool Duplicate;
        public Task<RankingResult> RankAsync(RecommendationProfile profile, IReadOnlyList<RankingCandidate> candidates, CancellationToken ct)
        {
            Calls++;
            if (Fail) throw new RecommendationProviderUnavailableException("IA HTTP 503");
            var ids = candidates.Select(x => x.ProductId).ToArray();
            return Task.FromResult(new RankingResult("ExternalAI", Duplicate ? ids.Concat(ids).ToArray() : ids));
        }
    }
    [Fact]
    public async Task IAR005_FailureFallsBackToSafeBestsellersWithoutGuessingSizes()
    {
        var low = await Product("A venta menor", 2); var bestseller = await Product("Z más vendido", 20);
        await Product("Alérgico", 100, material: "Lana"); await Product("Sin stock", 150, stock: 0);
        await Product("Otra especie", 300, species: "Gato"); await Product("Talla ambigua", 500, ambiguous: true);
        var r = await Recommend(); Assert.Equal("fallback", r.Status); Assert.Empty(r.Items);
        Assert.Contains("no personalizadas por IA", r.Message); Assert.Equal("Reintentar", r.ActionLabel);
        Assert.Equal(new[] { bestseller.Id, low.Id }, r.Alternatives.Select(x => x.ProductId));
        Assert.All(r.Alternatives, x => Assert.Equal("M", x.SuggestedSize));
        Assert.Empty(await db.RecommendationObservations.ToListAsync());
    }
    [Fact]
    public async Task IAR005_MissingBiometricsListsEachFieldAndNeverCallsProvider()
    {
        pet.HeightCm = 0; pet.WeightKg = 0; pet.AllergiesDeclared = false; await db.SaveChangesAsync();
        var r = await Recommend(); Assert.Equal("incomplete_pet", r.Status); Assert.Empty(r.Items); Assert.Empty(r.Alternatives);
        Assert.Equal(0, provider.Calls); Assert.Contains(r.MissingFields, f => f.Field == "HeightCm");
        Assert.Contains(r.MissingFields, f => f.Field == "WeightKg"); Assert.Contains(r.MissingFields, f => f.Field == "AllergiesDeclared");
        Assert.Equal($"/perfil/mascotas/{pet.Id}", r.ActionUrl);
    }
    [Fact]
    public async Task IAR005_RetryReplacesFallbackWithFreshDeduplicatedPersonalization()
    {
        var p = await Product("Producto seguro", 4); var first = await Recommend(); Assert.Single(first.Alternatives);
        provider.Fail = false; provider.Duplicate = true; clock.Advance(TimeSpan.FromMinutes(1));
        var second = await Recommend(); Assert.Equal("ok", second.Status); Assert.Empty(second.Alternatives);
        Assert.Equal(p.Id, Assert.Single(second.Items).ProductId); Assert.True(second.GeneratedAtUtc > first.GeneratedAtUtc);
        Assert.Contains("por IA", second.Message); Assert.Single(await db.RecommendationObservations.ToListAsync());
    }
    [Fact]
    public async Task IAR005_CancelledSalesCannotMakeProductABestseller()
    {
        var canceled = await Product("A cancelado", 100); var paid = await Product("Z pagado", 3);
        (await db.Orders.SingleAsync(o => o.Number == canceled.Id.ToString())).Status = OrderStatuses.Cancelled; await db.SaveChangesAsync();
        var r = await Recommend(); Assert.Equal(paid.Id, r.Alternatives[0].ProductId);
    }
    [Fact]
    public async Task IAR005_NoCompatibleAlternativesDoesNotRelaxRestrictions()
    {
        await Product("No compatible", material: "Lana");
        var r = await Recommend(); Assert.Equal("no_matches", r.Status); Assert.Empty(r.Items); Assert.Empty(r.Alternatives);
    }
    [Fact]
    public async Task IAR005_ExternalAdapterHandlesHttpFailureAndRecoversWithoutIdentityLeak()
    {
        var p = await Product("Producto seguro"); var profile = new RecommendationProfile(pet, ["Azul"], [], [], []);
        var handler = new Handler(); using var http = new HttpClient(handler);
        var ranker = new RecommendationRankingProvider(http, Options.Create(new RecommendationProviderOptions { Mode = "External", Endpoint = "https://ai.example.test/rank" }));
        var candidates = new[] { new RankingCandidate(p.Id, 70, "Casual", "Algodón", ["Azul"]) };
        await Assert.ThrowsAsync<RecommendationProviderUnavailableException>(() => ranker.RankAsync(profile, candidates, default));
        handler.Response = () => new(HttpStatusCode.OK) { Content = JsonContent.Create(new { productIds = new[] { p.Id, p.Id } }) };
        var r = await ranker.RankAsync(profile, candidates, default); Assert.Equal("ExternalAI", r.Source); Assert.Single(r.ProductIds);
        Assert.DoesNotContain(pet.Name, handler.Body); Assert.DoesNotContain(actor.UserId.ToString(), handler.Body);
        Assert.DoesNotContain("allergies", handler.Body, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task IAR005_ExternalAdapterRejectsUnexpectedProductsAndPropagatesCallerCancellation()
    {
        var handler = new Handler { Response = () => new(HttpStatusCode.OK) { Content = JsonContent.Create(new { productIds = new[] { Guid.NewGuid() } }) } };
        using var http = new HttpClient(handler);
        var ranker = new RecommendationRankingProvider(http, Options.Create(new RecommendationProviderOptions { Mode = "External", Endpoint = "https://ai.example.test/rank" }));
        var profile = new RecommendationProfile(pet, [], [], [], []);
        await Assert.ThrowsAsync<RecommendationProviderUnavailableException>(() => ranker.RankAsync(profile, [], default));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ranker.RankAsync(profile, [], cts.Token));
    }
    private sealed class Handler : HttpMessageHandler
    {
        public string Body = "";
        public Func<HttpResponseMessage> Response = () => new(HttpStatusCode.ServiceUnavailable);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        { ct.ThrowIfCancellationRequested(); Body = await request.Content!.ReadAsStringAsync(ct); return Response(); }
    }
}
