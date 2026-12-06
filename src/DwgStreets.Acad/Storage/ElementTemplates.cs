using System.Collections.Generic;
using System.IO;
using DwgStreets.Core.Model;

namespace DwgStreets.Acad.Storage;

/// <summary>Шаблоны элементов: data\elements рядом с плагином и %APPDATA%\DwgStreets\elements (перекрывают по id).</summary>
internal static class ElementTemplates
{
    public static IReadOnlyList<ElementTemplate> Load(ICollection<string> errors) =>
        ElementTemplate.Load(errors, Path.Combine(DataPaths.Shipped, "elements"), Path.Combine(DataPaths.User, "elements"));
}
