using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Ameli.Api.Application;

public sealed class RecommendationProviderOptions
{
    public string Mode { get; set; } = "Local";
    public string Endpoint { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 8;
}
public sealed record RankingCandidate(Guid ProductId, decimal Score, string Style, string Material, string[] Colors);
public sealed record RankingResult(string Source, IReadOnlyList<Guid> ProductIds);
public sealed class RecommendationProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public interface IRecommendationRankingProvider
{
    Task<RankingResult> RankAsync(RecommendationProfile profile, IReadOnlyList<RankingCandidate> safeCandidates, CancellationToken ct);
}

public sealed class RecommendationRankingProvider(HttpClient http, IOptions<RecommendationProviderOptions> options)
    : IRecommendationRankingProvider
{
    public async Task<RankingResult> RankAsync(RecommendationProfile profile, IReadOnlyList<RankingCandidate> safeCandidates, CancellationToken ct)
    {
        var config = options.Value;
        if (config.Mode == "Local") return new("LocalRules", safeCandidates.OrderByDescending(x => x.Score).Select(x => x.ProductId).ToArray());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(config.TimeoutSeconds));
        try
        {
            // Only dimensions and anonymous candidate IDs leave the server; never names, accounts, or photos.
            using var request = new HttpRequestMessage(HttpMethod.Post, config.Endpoint);
            if (config.ApiKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            request.Content = JsonContent.Create(new
            {
                species = profile.Pet.Species, heightCm = profile.Pet.HeightCm, weightKg = profile.Pet.WeightKg,
                colors = profile.Colors, materials = profile.Materials, garmentTypes = profile.GarmentTypes, styles = profile.Styles,
                candidates = safeCandidates
            });
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            // A bounded response avoids accepting an unlimited provider payload.
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var bytes = new byte[4096];
            int count;
            while ((count = await stream.ReadAsync(bytes, timeout.Token)) > 0)
            {
                if (buffer.Length + count > 65536) throw new RecommendationProviderUnavailableException("Respuesta de IA demasiado grande.");
                buffer.Write(bytes, 0, count);
            }
            var result = JsonSerializer.Deserialize<ProviderResponse>(buffer.ToArray(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var allowed = safeCandidates.Select(x => x.ProductId).ToHashSet();
            if (result?.ProductIds is not { Length: > 0 } || result.ProductIds.Any(id => !allowed.Contains(id)))
                throw new RecommendationProviderUnavailableException("La IA devolvió productos fuera de los candidatos seguros.");
            return new("ExternalAI", result.ProductIds.Distinct().ToArray());
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        { throw new RecommendationProviderUnavailableException("Tiempo de espera de IA agotado.", ex); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        { throw new RecommendationProviderUnavailableException("El proveedor de IA no está disponible.", ex); }
    }
    private sealed record ProviderResponse(Guid[] ProductIds);
}
