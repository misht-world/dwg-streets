using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.EditorInput;
using DwgStreets.Acad.Convert;
using DwgStreets.Core.Geometry;
using CoreAlignment = DwgStreets.Core.Geometry.Alignment;

namespace DwgStreets.Acad.Commands;

/// <summary>Точка поперечника: пикет и смещение от оси (влево — плюс).</summary>
internal readonly record struct StationPoint(double Station, double Offset, Vec2 Point);

/// <summary>
/// Запросы в командной строке. Последние введённые значения запоминаются на сеанс.
/// Значений «по умолчанию» из головы нет: если значение ещё не вводилось и не выводится из чертежа — его надо ввести.
/// </summary>
internal static class Prompts
{
    private static readonly Dictionary<string, double> Last = new();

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

    /// <summary>Точка на плане или пикет с клавиатуры (опция «Пикет»: смещение 0).</summary>
    public static StationPoint? Station(Editor ed, CoreAlignment axis, string message, Vec2? basePoint = null, double elevation = 0)
    {
        while (true)
        {
            var options = new PromptPointOptions("\n" + message + " или [Пикет]: ", "Пикет") { AllowNone = false };
            if (basePoint is { } b)
            {
                options.BasePoint = b.ToPoint3d(elevation).TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
                options.UseBasePoint = true;
            }

            var result = ed.GetPoint(options);
            if (result.Status == PromptStatus.Keyword)
            {
                var input = ed.GetString(new PromptStringOptions("\nПикет (3+50 или 350): ") { AllowSpaces = true });
                if (input.Status != PromptStatus.OK)
                {
                    return null;
                }

                if (!StationFormat.TryParse(input.StringResult, out var station) || !axis.Contains(station))
                {
                    ed.WriteMessage(Invariant("\nПикет вне оси ({0} — {1}).", StationFormat.Format(axis.StationStart), StationFormat.Format(axis.StationEnd)));
                    continue;
                }

                return new StationPoint(station, 0, axis.PointAt(station));
            }

            if (result.Status != PromptStatus.OK)
            {
                return null;
            }

            var p = result.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
            var r = axis.Project(p);
            if (r.Position != StationPosition.Within)
            {
                ed.WriteMessage("\nТочка за пределами оси.");
                continue;
            }

            return new StationPoint(r.Station, r.Offset, p);
        }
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
