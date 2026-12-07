using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(SimpleRoad.Acad.Plugin))]

namespace SimpleRoad.Acad;

/// <summary>Точка входа плагина. Ничего тяжёлого при загрузке не делаем.</summary>
public sealed class Plugin : IExtensionApplication
{
    public void Initialize()
    {
        Storage.LegacyDrawing.Attach();
        Rebuild.RoadWatcher.Attach();
        Display.GripTips.Attach();
        Display.RadiusGripOverrule.Attach();
        Ribbon.RibbonMenu.Attach();

        // При автозагрузке документа может ещё не быть — тогда просто молчим.
        AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            $"\nSimple Road {PluginInfo.Version} ({PluginInfo.Runtime}){(PluginInfo.IsPreview ? ", бета-версия" : string.Empty)} загружен. Вкладка ленты «Simple Road» (SR_MENU). Команды: SR_STREET, SR_PALETTE, SR_ADD, SR_CROSS, SR_REBUILD, SR_RADII, SR_JUNCTION.\n");
    }

    public void Terminate()
    {
    }
}
