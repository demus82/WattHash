namespace WattHash.Core.Pricing;

public enum VatBasis { ExcludesVat, IncludesVat }

/// <summary>
/// Prices exactly as a provider published them, in c/kWh. <see cref="IncludedVatPercent"/> is a fact about the
/// provider (set by its parser), never the user's VAT setting.
/// </summary>
public sealed record RawPrices(IReadOnlyDictionary<DateTimeOffset, decimal> CentsPerKwh, VatBasis Basis, decimal IncludedVatPercent = 0);
