using System.Globalization;
using Autodesk.AutoCAD.EditorInput;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Model;

namespace DwgStreets.Acad.Commands;

/// <summary>Выбор шаблона поперечника из библиотеки (поставка + пользовательская папка).</summary>
internal static class TemplatePicker
{
    public static RoadTemplate? Pick(Editor ed, string message = "Номер шаблона")
    {
        var library = Templates.Load();
        foreach (var error in library.Errors)
        {
            ed.WriteMessage("\nШаблон пропущен: " + error);
        }

        var templates = library.Templates;
        if (templates.Count == 0)
        {
            ed.WriteMessage($"\nНет шаблонов. Положите *.json в {DataPaths.UserTemplates}.");
            return null;
        }

        ed.WriteMessage("\nШаблоны:");
        for (var i = 0; i < templates.Count; i++)
        {
            ed.WriteMessage(string.Format(CultureInfo.InvariantCulture, "\n  {0}. {1} — {2:0.##} м", i + 1, templates[i].Name, templates[i].TotalWidth));
        }

        var number = ed.GetInteger(new PromptIntegerOptions($"\n{message} <1>: ")
        {
            AllowNone = true,
            LowerLimit = 1,
            UpperLimit = templates.Count,
            DefaultValue = 1,
            UseDefaultValue = true,
        });
        return number.Status == PromptStatus.OK ? templates[number.Value - 1] : null;
    }
}
