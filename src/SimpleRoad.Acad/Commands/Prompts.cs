using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.EditorInput;

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// Запросы в командной строке. Последние введённые значения запоминаются на сеанс.
/// Значений «по умолчанию» из головы нет: если значение ещё не вводилось и не выводится из чертежа — его надо ввести.
/// </summary>
internal static class Prompts
{
    private static readonly Dictionary<string, double> Last = new();

    /// <summary>Последнее введённое в этом сеансе значение по ключу или <paramref name="fallback"/>.</summary>
    public static double LastOr(string key, double fallback) => Last.TryGetValue(key, out var v) ? v : fallback;

    /// <summary>Число; <paramref name="fallback"/> — подсказка из данных чертежа (например, ширина полосы шаблона).</summary>
    public static double? Number(Editor ed, string message, string key, double? fallback = null, bool allowZero = true)
    {
        var known = Last.TryGetValue(key, out var last) ? last : fallback;
        var options = new PromptDoubleOptions("\n" + message + (known is { } k ? Invariant(" <{0:0.###}>: ", k) : ": "))
        {
            AllowNegative = false,
            AllowZero = allowZero,
            AllowNone = known is not null,
        };
        var result = ed.GetDouble(options);
        if (result.Status == PromptStatus.None && known is { } value)
        {
            Last[key] = value;
            return value;
        }

        if (result.Status != PromptStatus.OK)
        {
            return null;
        }

        Last[key] = result.Value;
        return result.Value;
    }

    public static int? Integer(Editor ed, string message, string key, int fallback, int min, int max)
    {
        var known = Last.TryGetValue(key, out var last) ? (int)last : fallback;
        var result = ed.GetInteger(new PromptIntegerOptions(Invariant("\n{0} <{1}>: ", message, known))
        {
            AllowNone = true,
            LowerLimit = min,
            UpperLimit = max,
        });
        var value = result.Status switch
        {
            PromptStatus.OK => result.Value,
            PromptStatus.None => known,
            _ => (int?)null,
        };
        if (value is { } v)
        {
            Last[key] = v;
        }

        return value;
    }

    /// <summary>
    /// Выбор из ключевых слов (глобальное имя латиницей, на экране — по-русски); Enter — <paramref name="defaultGlobal"/>.
    /// Возвращает глобальное имя.
    /// </summary>
    public static string? Keyword(Editor ed, string message, string defaultGlobal, params (string Global, string Local)[] keywords)
    {
        var options = new PromptKeywordOptions(string.Empty) { AllowNone = true };
        var local = defaultGlobal;
        foreach (var (global, name) in keywords)
        {
            options.Keywords.Add(global, name, name);
            if (global == defaultGlobal)
            {
                local = name;
            }
        }

        options.Message = "\n" + message + " <" + local + ">";
        options.Keywords.Default = defaultGlobal;
        var result = ed.GetKeywords(options);
        return result.Status switch
        {
            PromptStatus.OK => result.StringResult,
            PromptStatus.None => defaultGlobal,
            _ => null,
        };
    }

    public static string Side(double offset) => offset >= 0 ? "слева" : "справа";

    public static string Invariant(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
