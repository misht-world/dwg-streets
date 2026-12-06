using System.Globalization;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.HelloCommand))]

namespace DwgStreets.Acad.Commands;

/// <summary>DS_HELLO — проверка загрузки плагина и связи с Core.</summary>
public sealed class HelloCommand
{
    [CommandMethod("DWGSTREETS", "DS_HELLO", CommandFlags.Modal)]
    public void Hello()
    {
        var editor = AcApp.DocumentManager.MdiActiveDocument?.Editor;
        if (editor is null)
        {
            return;
        }

        // Вызов Core: если сборка DwgStreets.Core не нашлась, команда упадёт здесь.
        editor.WriteMessage(string.Format(
            CultureInfo.InvariantCulture,
            "\nDwgStreets {0} ({1}) · AutoCAD {2} · Core: допуск {3} м\n",
            PluginInfo.Version,
            PluginInfo.Runtime,
            AcApp.Version,
            Tolerance.Eps));
    }
}
