namespace WattHash.Core.Costs;

/// <summary>One slot's price per kWh, in c/kWh, split into its parts for the breakdown view.</summary>
public sealed record CostBreakdown(decimal SpotExVat, decimal SpotVat, decimal ElectricityTaxInclVat, decimal Transfer, decimal Margin)
{
    public decimal Total => SpotExVat + SpotVat + ElectricityTaxInclVat + Transfer + Margin;
}
