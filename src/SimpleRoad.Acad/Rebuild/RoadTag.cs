using Autodesk.AutoCAD.DatabaseServices;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Метка на вставке блока плана дороги: XData приложения <see cref="App"/> с handle оси.
/// По ней находятся ось и модель дороги.
/// </summary>
internal static class RoadTag
{
    public const string App = "SIMPLEROAD";

    private const string Kind = "road";

    public static void Write(Transaction tr, Database db, BlockReference reference, string axisHandle)
    {
        if (Read(reference) == axisHandle)
        {
            return;
        }

        EnsureApp(tr, db);
        if (!reference.IsWriteEnabled)
        {
            reference.UpgradeOpen();
        }

        reference.XData = new ResultBuffer(
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, App),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, Kind),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, axisHandle));
    }

    /// <summary>Зарегистрировать приложение XData в чертеже.</summary>
    public static void EnsureApp(Transaction tr, Database db)
    {
        var apps = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!apps.Has(App))
        {
            apps.UpgradeOpen();
            var record = new RegAppTableRecord { Name = App };
            apps.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
        }
    }

    /// <summary>Handle оси, если вставка — план дороги; иначе <c>null</c>.</summary>
    public static string? Read(Entity entity)
    {
        using var data = entity.GetXDataForApplication(App);
        if (data is null)
        {
            return null;
        }

        var values = data.AsArray();
        return values.Length >= 3 && values[1].Value as string == Kind ? values[2].Value as string : null;
    }
}
