using System.Globalization;

namespace SmallSteps.UI.Services;

/// <summary>A currency for money saved on habits to quit.</summary>
/// <param name="Code">ISO code, "INR".</param>
/// <param name="Symbol">"₹".</param>
/// <param name="Name">"Indian rupee".</param>
/// <param name="Culture">Culture whose digit grouping it uses (en-IN groups 1,00,000).</param>
public sealed record Currency(string Code, string Symbol, string Name, string Culture)
{
    /// <summary>"₹1,440": whole amounts, the symbol first.</summary>
    public string Format(double amount) =>
        Symbol + Math.Round(amount).ToString("N0", CultureInfo.GetCultureInfo(Culture));
}

public static class Currencies
{
    public static IReadOnlyList<Currency> All { get; } =
    [
        new("INR", "₹", "Indian rupee", "en-IN"),
        new("USD", "$", "US dollar", "en-US"),
        new("EUR", "€", "Euro", "en-IE"),
        new("GBP", "£", "British pound", "en-GB"),
        new("AED", "AED ", "UAE dirham", "en-US"),
        new("SGD", "S$", "Singapore dollar", "en-SG"),
        new("AUD", "A$", "Australian dollar", "en-AU"),
        new("CAD", "C$", "Canadian dollar", "en-CA"),
        new("JPY", "¥", "Japanese yen", "ja-JP"),
        new("LKR", "Rs ", "Sri Lankan rupee", "en-US"),
        new("MYR", "RM", "Malaysian ringgit", "en-US"),
    ];

    public static Currency? Find(string? code) => All.FirstOrDefault(c => c.Code == code);

    /// <summary>The phone's region currency when it's in the list; Indian rupee otherwise.</summary>
    public static Currency FromRegion()
    {
        try
        {
            return Find(RegionInfo.CurrentRegion.ISOCurrencySymbol) ?? All[0];
        }
        catch (ArgumentException)
        {
            return All[0];
        }
    }
}
