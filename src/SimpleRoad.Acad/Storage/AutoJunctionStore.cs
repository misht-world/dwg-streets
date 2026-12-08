using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Storage;

/// <summary>
/// Настройки автоматических перекрёстков чертежа: XRecord "SR_AUTOJUNCTIONS" в Named Objects Dictionary, JSON
/// кусками. Нет записи — включены, подавленных нет. Пишется в транзакции команды — Undo откатывает.
/// </summary>
internal static class AutoJunctionStore
{
    public const string Key = "SR_AUTOJUNCTIONS";

    private const int ChunkLength = 1000;

    private const int TextCode = 300;

    public static AutoJunctionSettings Read(Transaction tr, Database db)
    {
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        if (!nod.Contains(Key) || tr.GetObject(nod.GetAt(Key), OpenMode.ForRead) is not Xrecord { Data: { } data })
        {
            return AutoJunctionSettings.Default;
        }

        var sb = new StringBuilder();
        foreach (var value in data.AsArray().Where(v => v.TypeCode == TextCode))
        {
            sb.Append((string)value.Value);
        }

        try
        {
            return AutoJunctionSerializer.Deserialize(sb.ToString());
        }
        catch (JsonException)
        {
            return AutoJunctionSettings.Default;
        }
    }

    public static void Write(Transaction tr, Database db, AutoJunctionSettings settings)
    {
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        Xrecord xrec;
        if (nod.Contains(Key))
        {
            xrec = (Xrecord)tr.GetObject(nod.GetAt(Key), OpenMode.ForWrite);
        }
        else
        {
            nod.UpgradeOpen();
            xrec = new Xrecord();
            nod.SetAt(Key, xrec);
            tr.AddNewlyCreatedDBObject(xrec, true);
        }

        var json = AutoJunctionSerializer.Serialize(settings);
        var buffer = new ResultBuffer();
        for (var i = 0; i < json.Length; i += ChunkLength)
        {
            buffer.Add(new TypedValue(TextCode, json.Substring(i, System.Math.Min(ChunkLength, json.Length - i))));
        }

        xrec.Data = buffer;
    }
}
