using System;
using System.IO;

namespace DwgStreets.Acad.Storage;

/// <summary>
/// Папки данных: поставляемые рядом с плагином (data\) и пользовательские (%APPDATA%\DwgStreets\).
/// </summary>
internal static class DataPaths
{
    /// <summary>data\ рядом со сборкой плагина.</summary>
    public static string Shipped { get; } = Path.Combine(
        Path.GetDirectoryName(typeof(DataPaths).Assembly.Location) ?? ".", "data");

    /// <summary>%APPDATA%\DwgStreets</summary>
    public static string User { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DwgStreets");

    public static string ShippedTemplates => Path.Combine(Shipped, "templates");

    public static string UserTemplates => Path.Combine(User, "templates");

    /// <summary>layers.json: пользовательский, если есть, иначе поставляемый.</summary>
    public static string? LayersFile => Find("layers.json");

    /// <summary>presets.json (типовые элементы): пользовательский, если есть, иначе поставляемый.</summary>
    public static string? PresetsFile => Find("presets.json");

    private static string? Find(string name)
    {
        var user = Path.Combine(User, name);
        if (File.Exists(user))
        {
            return user;
        }

        var shipped = Path.Combine(Shipped, name);
        return File.Exists(shipped) ? shipped : null;
    }
}
