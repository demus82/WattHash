namespace WattHash.Core.Costs;

/// <summary>Finnish defaults as of 1.4.2026. The user can edit both in Settings.</summary>
public static class FinlandDefaults
{
    public const decimal VatPercent = 25.5m;

    /// <summary>Electricity tax class I (2.24) + security-of-supply fee (0.085), c/kWh excluding VAT.</summary>
    public const decimal ElectricityTaxExVat = 2.325m;
}
