using Autodesk.AutoCAD.Runtime;

[assembly: ExtensionApplication(typeof(DwgStreets.Acad.Plugin))]

namespace DwgStreets.Acad;

/// <summary>Точка входа плагина. Ничего тяжёлого при загрузке не делаем.</summary>
public sealed class Plugin : IExtensionApplication
{
    public void Initialize()
    {
    }

    public void Terminate()
    {
    }
}
