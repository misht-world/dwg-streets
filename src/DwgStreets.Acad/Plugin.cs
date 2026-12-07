using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(DwgStreets.Acad.Plugin))]

namespace DwgStreets.Acad;

/// <summary>Точка входа плагина. Ничего тяжёлого при загрузке не делаем.</summary>
public sealed class Plugin : IExtensionApplication
{
    public void Initialize()
    {
        Rebuild.RoadWatcher.Attach();
        Display.GripTips.Attach();
        Display.RadiusGripOverrule.Attach();
        Ribbon.RibbonMenu.Attach();

        // При автозагрузке документа может ещё не быть — тогда просто молчим.
        AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            $"\nDwgStreets {PluginInfo.Version} ({PluginInfo.Runtime}){(PluginInfo.IsPreview ? ", бета-версия" : string.Empty)} загружен. Вкладка ленты «DwgStreets» (DS_MENU). Команды: DS_STREET, DS_PALETTE, DS_ADD, DS_CROSS, DS_REBUILD, DS_RADII, DS_JUNCTION.\n");
    }

    public void Terminate()
    {
    }
}
