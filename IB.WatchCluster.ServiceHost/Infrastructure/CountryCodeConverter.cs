using System.Globalization;

namespace IB.WatchCluster.ServiceHost.Infrastructure;

/// <summary>
/// Converts ISO 3166-1 alpha-2 country codes into alpha-3
/// </summary>
public static class CountryCodeConverter
{
    /// <summary>
    /// Returns the uppercase ISO 3166-1 alpha-3 code for an alpha-2 code (e.g. "de" -> "DEU"),
    /// or an empty string when the code is missing, malformed, user-assigned (e.g. "XK") or unknown.
    /// </summary>
    public static string ToAlpha3(string? alpha2)
    {
        if (alpha2 is not { Length: 2 })
            return string.Empty;

        var code = alpha2.ToUpperInvariant();
        if (!IsAsciiUpper(code[0]) || !IsAsciiUpper(code[1]) || IsUserAssigned(code))
            return string.Empty;

        try
        {
            var alpha3 = new RegionInfo(code).ThreeLetterISORegionName;
            return alpha3.Length == 3 ? alpha3.ToUpperInvariant() : string.Empty;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static bool IsAsciiUpper(char c) => c is >= 'A' and <= 'Z';

    /// <summary>
    /// ISO 3166-1 alpha-2 user-assigned ranges: AA, QM-QZ, XA-XZ, ZZ
    /// </summary>
    private static bool IsUserAssigned(string code) =>
        code == "AA" || code == "ZZ" || code[0] == 'X' || (code[0] == 'Q' && code[1] >= 'M');
}
