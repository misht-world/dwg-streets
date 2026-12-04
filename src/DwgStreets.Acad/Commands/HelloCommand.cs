using System.Globalization;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.HelloCommand))]

namespace DwgStreets.Acad.Commands;

/// <summary>SF_HELLO — проверка загрузки плагина и связи с Core.</summary>
public sealed class HelloCommand
{
    [CommandMethod("DWGSTREETS", "SF_HELLO", CommandFlags.Modal)]
    public void Hello()
    {
        var editor = AcApp.DocumentManager.MdiActiveDocument?.Editor;
        if (editor is null)
        {
            return;
        }

        // Вызов Core: если сборка DwgStreets.Core не нашлась, команда упадёт здесь.
        var sample = StationFormat.Format(350);
        editor.WriteMessage(string.Format(
            CultureInfo.InvariantCulture,
            "\nDwgStreets {0} ({1}) · AutoCAD {2} · Core: допуск {3} м, 350 м = {4}\n",
            PluginInfo.Version,
            PluginInfo.Runtime,
            AcApp.Version,
            Tolerance.Eps,
            sample));
    }
}
