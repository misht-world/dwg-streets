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
    public static string? LayersFile
    {
        get
        {
            var user = Path.Combine(User, "layers.json");
            if (File.Exists(user))
            {
                return user;
            }

            var shipped = Path.Combine(Shipped, "layers.json");
            return File.Exists(shipped) ? shipped : null;
        }
    }
}
