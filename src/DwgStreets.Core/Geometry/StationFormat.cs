using System;
using System.Globalization;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Запись пикета в виде «ПК 3+50.00» (3 сотни метров + 50 м). Формат подписи — открытый вопрос №2 SPEC.
/// </summary>
public static class StationFormat
{
    /// <summary>350 → «ПК 3+50.00»; −12.5 → «ПК -0+12.50».</summary>
    public static string Format(double station, int decimals = 2)
    {
        var rounded = Math.Round(Math.Abs(station), decimals, MidpointRounding.AwayFromZero);
        // Округляем до разбиения, чтобы 399.999 дало «ПК 4+00.00», а не «ПК 3+100.00».
        var hundreds = Math.Floor(rounded / 100);
        var rest = Math.Max(0, rounded - (hundreds * 100));
        var restFormat = "00" + (decimals > 0 ? "." + new string('0', decimals) : string.Empty);
        var sign = station < 0 && rounded > 0 ? "-" : string.Empty;
        return string.Format(CultureInfo.InvariantCulture, "ПК {0}{1}+{2}", sign, hundreds, rest.ToString(restFormat, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Разбирает «ПК 3+50», «пк3+50,5», «3+50.25», «350», «-0+12.5». Метры после «+» — в диапазоне [0, 100).
    /// </summary>
    public static bool TryParse(string? text, out double station)
    {
        station = 0;
        if (text is null)
        {
            return false;
        }

        var s = text.Trim();
        foreach (var prefix in new[] { "ПК", "PK" })
        {
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(prefix.Length).Trim();
                break;
            }
        }

        s = s.Replace(',', '.').Replace(" ", string.Empty);
        var sign = 1.0;
        if (s.StartsWith("-", StringComparison.Ordinal))
        {
            sign = -1;
            s = s.Substring(1);
        }

        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        var plus = s.IndexOf('+');
        if (plus < 0)
        {
            if (!double.TryParse(s, style, CultureInfo.InvariantCulture, out var meters))
            {
                return false;
            }

            station = sign * meters;
            return true;
        }

        var head = s.Substring(0, plus);
        var tail = s.Substring(plus + 1);
        if (!int.TryParse(head, NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            || !double.TryParse(tail, style, CultureInfo.InvariantCulture, out var m)
            || m >= 100)
        {
            return false;
        }

        station = sign * ((h * 100) + m);
        return true;
    }
}
