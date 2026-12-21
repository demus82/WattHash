using WattHash.Core.Settings;

namespace WattHash.Core.Costs;

/// <summary>Turns an ex-VAT spot price into the full variable price for one slot. One implementation per country.</summary>
public interface ICountryCostModel
{
    CostBreakdown Calculate(decimal spotExVat, DateTimeOffset slotStartUtc, CostSettings s);
}
