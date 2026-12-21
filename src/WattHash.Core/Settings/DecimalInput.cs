using System.Globalization;

namespace WattHash.Core.Settings;

/// <summary>Text boxes for prices: accepts "2,5" and "2.5"; empty is a valid null (counts as 0).</summary>
public static class DecimalInput
{
    public static bool TryParse(string? text, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var normalized = text.Trim().Replace(',', '.');
        if (!decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            return false;
        value = parsed;
        return true;
    }

    public static string Format(decimal? value) =>
        value is null ? "" : Math.Round(value.Value, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.CurrentCulture);
}
