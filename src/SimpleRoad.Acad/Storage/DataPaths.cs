using System;
using System.IO;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Storage;

/// <summary>
/// Папки данных: поставляемые рядом с плагином (data\) и пользовательские (%APPDATA%\SimpleRoad\).
/// </summary>
internal static class DataPaths
{
    /// <summary>data\ рядом со сборкой плагина.</summary>
    public static string Shipped { get; } = Path.Combine(
        Path.GetDirectoryName(typeof(DataPaths).Assembly.Location) ?? ".", "data");

    /// <summary>%APPDATA%\SimpleRoad (при первом запуске — копия настроек прежнего DwgStreets, если они есть).</summary>
    public static string User { get; } = UserFolder();

    public static string ShippedTemplates => Path.Combine(Shipped, "templates");

    public static string UserTemplates => Path.Combine(User, "templates");

    /// <summary>layers.json: пользовательский, если есть, иначе поставляемый.</summary>
    public static string? LayersFile => Find("layers.json");

    /// <summary>presets.json (типовые элементы): пользовательский, если есть, иначе поставляемый.</summary>
    public static string? PresetsFile => Find("presets.json");

    private static string UserFolder()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folder = Path.Combine(appData, "SimpleRoad");
        var legacy = Path.Combine(appData, LegacyNames.UserFolder);
        if (!Directory.Exists(folder) && Directory.Exists(legacy))
        {
            try
            {
                Copy(legacy, folder);
                var layers = Path.Combine(folder, "layers.json");
                if (File.Exists(layers))
                {
                    File.WriteAllText(layers, LegacyNames.LayersJson(File.ReadAllText(layers)));
                }
            }
            catch (IOException)
            {
                // Не скопировалось — работаем с поставляемыми настройками; прежняя папка остаётся как есть.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return folder;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (var dir in Directory.GetDirectories(from))
        {
            Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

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
