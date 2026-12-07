using System.Collections.Generic;
using System.IO;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Acad.Storage;

/// <summary>Шаблоны элементов: data\elements рядом с плагином и %APPDATA%\SimpleRoad\elements (перекрывают по id).</summary>
internal static class ElementTemplates
{
    public static IReadOnlyList<ElementTemplate> Load(ICollection<string> errors) =>
        ElementTemplate.Load(errors, Path.Combine(DataPaths.Shipped, "elements"), Path.Combine(DataPaths.User, "elements"));
}
