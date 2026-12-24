using WattHash.Core.Logging;
using WattHash.Core.Pricing.Providers;

namespace WattHash.Core.Pricing;

public sealed record FetchResult(string ProviderName, IReadOnlyDictionary<DateTimeOffset, decimal> SpotExVat, DateTimeOffset FetchedUtc);

/// <summary>
/// Tries providers in order; the first valid answer that has the current slot wins. A valid answer without it (a source
/// that stopped updating) doesn't block the next ones, but is used when no source has the current slot. Prices come back ex VAT.
/// </summary>
public sealed class PriceFetcher(IReadOnlyList<IPriceProvider> providers, TimeProvider time, ILog log)
{
    public async Task<FetchResult?> FetchAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var current = Slot.Floor(time.GetUtcNow());
        FetchResult? firstValid = null;
        foreach (var provider in providers)
        {
            var slots = await TryFetchAsync(provider, from, to, ct).ConfigureAwait(false);
            if (slots is null) continue;

            var result = new FetchResult(provider.Name, slots, time.GetUtcNow());
            if (slots.ContainsKey(current))
            {
                log.Info($"Prices fetched from {provider.Name}: {slots.Count} slots");
                return result;
            }
            log.Warn($"{provider.Name} has no price for the current slot: trying the next source");
            firstValid ??= result;
        }

        if (firstValid is not null)
        {
            log.Info($"Prices fetched from {firstValid.ProviderName}: {firstValid.SpotExVat.Count} slots (no source has the current slot)");
            return firstValid;
        }
        log.Warn("All price sources failed");
        return null;
    }

    /// <summary>Fetches from the provider after <paramref name="primary"/>'s and compares. Null when there is no other provider or it fails.</summary>
    public async Task<CrossCheckResult?> CrossCheckAsync(FetchResult primary, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (providers.Count < 2) return null;
        var index = providers.ToList().FindIndex(p => p.Name == primary.ProviderName);
        var other = providers[(index + 1) % providers.Count];
        var slots = await TryFetchAsync(other, from, to, ct).ConfigureAwait(false);
        return slots is null ? null : PriceCrossCheck.Compare(primary.SpotExVat, slots);
    }

    private async Task<IReadOnlyDictionary<DateTimeOffset, decimal>?> TryFetchAsync(IPriceProvider provider, DateOnly from, DateOnly to, CancellationToken ct)
    {
        try
        {
            var slots = PriceNormalizer.ToExVat(await provider.FetchAsync(from, to, ct).ConfigureAwait(false));
            if (PriceValidator.IsValid(slots)) return slots;
            log.Warn($"{provider.Name} returned unusable prices ({slots.Count} slots, gaps or not 15-minute)");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Warn($"{provider.Name} failed: {ex.GetType().Name}: {ex.Message}");
        }
        return null;
    }
}
