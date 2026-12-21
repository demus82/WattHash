using WattHash.Core.Costs;

namespace WattHash.Core.Settings;

public enum TransferFeeType { Flat, DayNight, Seasonal }

/// <summary>All prices in c/kWh. Every decimal is optional: null means the field was left empty and counts as 0.</summary>
public sealed class CostSettings
{
    public const int MinCheapRunStepMinutes = 15;
    public const int MinCheapRunLowestMinutes = 15;
    public const int MinCheapRunHighestMinutes = 240;

    public string Country { get; set; } = "FI";
    public decimal? Threshold { get; set; }

    /// <summary>
    /// How far ahead every slot must be at or under the threshold before an automatic start (spec §7.4).
    /// 15-240 minutes in 15-minute steps; <see cref="NormalizeMinCheapRunMinutes"/> is applied on load and on use.
    /// </summary>
    public int MinCheapRunMinutes { get; set; } = 60;

    /// <summary>Clamps to 15-240 and rounds a value between steps up to the next 15-minute step.</summary>
    public static int NormalizeMinCheapRunMinutes(int minutes)
    {
        var clamped = Math.Clamp(minutes, MinCheapRunLowestMinutes, MinCheapRunHighestMinutes);
        return (clamped + MinCheapRunStepMinutes - 1) / MinCheapRunStepMinutes * MinCheapRunStepMinutes;
    }
    public decimal? VatPercent { get; set; } = FinlandDefaults.VatPercent;
    public decimal? ElectricityTaxExVat { get; set; } = FinlandDefaults.ElectricityTaxExVat;
    public decimal? Margin { get; set; }

    public TransferFeeType TransferType { get; set; } = TransferFeeType.Flat;
    public decimal? TransferFlat { get; set; }

    /// <summary>Aikasiirto: day rate between DayStart and DayEnd, night rate otherwise.</summary>
    public decimal? TransferDay { get; set; }
    public decimal? TransferNight { get; set; }
    public TimeOnly DayStart { get; set; } = new(7, 0);
    public TimeOnly DayEnd { get; set; } = new(22, 0);

    /// <summary>Kausisiirto: winter weekday rate (1.11.-31.3., Mon-Sat, SeasonalStart-SeasonalEnd), other rate otherwise.</summary>
    public decimal? TransferWinterWeekday { get; set; }
    public decimal? TransferOther { get; set; }
    public TimeOnly SeasonalStart { get; set; } = new(7, 0);
    public TimeOnly SeasonalEnd { get; set; } = new(22, 0);
}
