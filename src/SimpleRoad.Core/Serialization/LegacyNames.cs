using System;
using System.Linq;

namespace SimpleRoad.Core.Serialization;

/// <summary>
/// Прежнее имя плагина — DwgStreets (до 2026-12-07). Чертежи и настройки с прежними именами переводятся на
/// Simple Road при открытии: приложение XData, ключи моделей, слои по умолчанию, папка настроек.
/// </summary>
public static class LegacyNames
{
    /// <summary>Приложение XData меток (вставка плана, оси элементов, границы участков).</summary>
    public const string App = "DWGSTREETS";

    /// <summary>XRecord модели улицы в Extension Dictionary основной оси.</summary>
    public const string StreetKey = "DS_STREET";

    /// <summary>Словарь узлов в Named Objects Dictionary.</summary>
    public const string JunctionsKey = "SF_JUNCTIONS";

    /// <summary>Папка пользовательских настроек в %APPDATA%.</summary>
    public const string UserFolder = "DwgStreets";

    private const string OldPrefix = "DS_";

    private const string NewPrefix = "SR_";

    /// <summary>
    /// Новое имя слоя для прежнего слоя по умолчанию («DS_LANE» → «SR_LANE»); не слой плагина — <c>null</c>.
    /// </summary>
    public static string? Layer(string name)
    {
        if (!name.StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var renamed = NewPrefix + name.Substring(OldPrefix.Length);
        return LayerConfig.DefaultNames.FirstOrDefault(n => string.Equals(n, renamed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>layers.json из прежней папки: прежние имена слоёв по умолчанию заменены новыми.</summary>
    public static string LayersJson(string json) =>
        LayerConfig.DefaultNames.Aggregate(json, (s, n) => s.Replace("\"" + OldPrefix + n.Substring(NewPrefix.Length) + "\"", "\"" + n + "\""));
}
