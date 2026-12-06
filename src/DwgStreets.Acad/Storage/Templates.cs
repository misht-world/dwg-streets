using System.IO;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Storage;

/// <summary>Библиотека шаблонов: поставляемые + пользовательские (разделы сливаются, шаблоны перекрываются по id).</summary>
internal static class Templates
{
    public static TemplateLibrary Load() => TemplateLibrary.Load(DataPaths.ShippedTemplates, DataPaths.UserTemplates);

    /// <summary>Сохранить шаблон в пользовательскую папку раздела; возвращает путь к файлу.</summary>
    public static string SaveToUser(RoadTemplate template, string sectionFolder)
    {
        var dir = Path.Combine(DataPaths.UserTemplates, string.Concat(sectionFolder.Split(Path.GetInvalidFileNameChars())));
        Directory.CreateDirectory(dir);
        var name = string.Concat(template.Id.Split(Path.GetInvalidFileNameChars()));
        var file = Path.Combine(dir, name + ".json");
        File.WriteAllText(file, TemplateLibrary.ToJson(template));
        return file;
    }
}
