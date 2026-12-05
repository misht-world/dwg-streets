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
        Rebuild.RoadGrips.Register();
        Ribbon.RibbonMenu.Attach();

        // При автозагрузке документа может ещё не быть — тогда просто молчим.
        AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            $"\nDwgStreets {PluginInfo.Version} ({PluginInfo.Runtime}){(PluginInfo.IsPreview ? ", бета-версия" : string.Empty)} загружен. Вкладка ленты «DwgStreets» (SF_MENU). Команды: SF_ROAD, SF_PALETTE, SF_REBUILD, SF_AXIS, SF_STATION, SF_REGION, SF_WIDEN, SF_STOP, SF_SIDEROAD, SF_DRIVEWAY, SF_JUNCTION, SF_TURNLANE, SF_EVENTS.\n");
    }

    public void Terminate()
    {
    }
}
