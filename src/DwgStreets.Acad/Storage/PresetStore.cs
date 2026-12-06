using System;
using System.IO;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Storage;

/// <summary>Умолчания команд из presets.json; при ошибке — пустые (команды спросят значения).</summary>
internal static class PresetStore
{
    public static Presets Load(Action<string>? report = null)
    {
        var file = DataPaths.PresetsFile;
        if (file is null)
        {
            return Presets.Empty;
        }

        try
        {
            return Presets.Parse(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            report?.Invoke($"\n{file}: {ex.Message} Типовые значения не загружены.");
            return Presets.Empty;
        }
    }

    /// <summary>
    /// Запомнить шаблон улицы по умолчанию в пользовательском presets.json (если его нет — копия поставляемого).
    /// </summary>
    public static void SetDefaultTemplate(string templateId)
    {
        var file = DataPaths.PresetsFile;
        var json = file is null ? null : File.ReadAllText(file);
        Directory.CreateDirectory(DataPaths.User);
        File.WriteAllText(Path.Combine(DataPaths.User, "presets.json"), Presets.WithDefaultTemplate(json, templateId));
    }
}
