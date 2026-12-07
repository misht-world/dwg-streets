using System.Globalization;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.HelloCommand))]

namespace SimpleRoad.Acad.Commands;

/// <summary>SR_HELLO — проверка загрузки плагина и связи с Core.</summary>
public sealed class HelloCommand
{
    [CommandMethod("SIMPLEROAD", "SR_HELLO", CommandFlags.Modal)]
    public void Hello()
    {
        var editor = AcApp.DocumentManager.MdiActiveDocument?.Editor;
        if (editor is null)
        {
            return;
        }

        // Вызов Core: если сборка SimpleRoad.Core не нашлась, команда упадёт здесь.
        editor.WriteMessage(string.Format(
            CultureInfo.InvariantCulture,
            "\nSimple Road {0} ({1}) · AutoCAD {2} · Core: допуск {3} м\n",
            PluginInfo.Version,
            PluginInfo.Runtime,
            AcApp.Version,
            Tolerance.Eps));
    }
}
