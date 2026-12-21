namespace WattHash.Core.Pricing.Providers;

public interface IPriceProvider
{
    string Name { get; }

    /// <summary>Prices for the Finnish dates [from, to]. A provider may return more or fewer slots; callers validate.</summary>
    Task<RawPrices> FetchAsync(DateOnly fromFinnishDate, DateOnly toFinnishDate, CancellationToken ct);
}
