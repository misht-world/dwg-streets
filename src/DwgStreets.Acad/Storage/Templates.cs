using System.IO;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Storage;

/// <summary>Библиотека шаблонов: поставляемые + пользовательские (перекрывают по id).</summary>
internal static class Templates
{
    public static TemplateLibrary Load() => TemplateLibrary.Load(DataPaths.ShippedTemplates, DataPaths.UserTemplates);

    /// <summary>Сохранить шаблон в пользовательскую библиотеку; возвращает путь к файлу.</summary>
    public static string SaveToUser(RoadTemplate template)
    {
        Directory.CreateDirectory(DataPaths.UserTemplates);
        var name = string.Concat(template.Id.Split(Path.GetInvalidFileNameChars()));
        var file = Path.Combine(DataPaths.UserTemplates, name + ".json");
        File.WriteAllText(file, TemplateLibrary.ToJson(template));
        return file;
    }
}
