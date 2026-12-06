using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Storage;

/// <summary>
/// Модель улицы в Extension Dictionary основной оси: XRecord "DS_STREET" с JSON, порезанным на куски.
/// Модели прототипа v1 (XRecord "SF_ROAD") не читаются: сообщение и пропуск.
/// </summary>
internal static class StreetStorage
{
    public const string Key = "DS_STREET";

    /// <summary>Ключ модели дороги прототипа v1.</summary>
    public const string PrototypeKey = "SF_ROAD";

    /// <summary>Длина куска строки в XRecord (с запасом к ограничению DXF на строку).</summary>
    private const int ChunkLength = 1000;

    private const int TextCode = 300;

    /// <summary>Есть ли у объекта модель улицы (без разбора JSON).</summary>
    public static bool HasRoad(Transaction tr, DBObject obj) => Has(tr, obj, Key);

    /// <summary>Ось дороги прототипа v1.</summary>
    public static bool HasPrototype(Transaction tr, DBObject obj) => Has(tr, obj, PrototypeKey);

    private static bool Has(Transaction tr, DBObject obj, string key)
    {
        if (obj.ExtensionDictionary.IsNull)
        {
            return false;
        }

        var dict = (DBDictionary)tr.GetObject(obj.ExtensionDictionary, OpenMode.ForRead, openErased: true);
        return dict.Contains(key);
    }

    /// <summary>Модель дороги или <c>null</c>, если её нет. Ошибки разбора — <see cref="JsonException"/>.</summary>
    public static Street? Read(Transaction tr, DBObject obj)
    {
        var json = ReadJson(tr, obj);
        return json is null ? null : StreetSerializer.Deserialize(json);
    }

    public static string? ReadJson(Transaction tr, DBObject obj)
    {
        if (!HasRoad(tr, obj))
        {
            return null;
        }

        var dict = (DBDictionary)tr.GetObject(obj.ExtensionDictionary, OpenMode.ForRead, openErased: true);
        var xrec = (Xrecord)tr.GetObject(dict.GetAt(Key), OpenMode.ForRead, openErased: true);
        var data = xrec.Data?.AsArray();
        if (data is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var value in data.Where(v => v.TypeCode == TextCode))
        {
            sb.Append((string)value.Value);
        }

        return sb.ToString();
    }

    public static void Write(Transaction tr, DBObject obj, Street road)
    {
        if (obj.ExtensionDictionary.IsNull)
        {
            if (!obj.IsWriteEnabled)
            {
                obj.UpgradeOpen();
            }

            obj.CreateExtensionDictionary();
        }

        var dict = (DBDictionary)tr.GetObject(obj.ExtensionDictionary, OpenMode.ForWrite);
        Xrecord xrec;
        if (dict.Contains(Key))
        {
            xrec = (Xrecord)tr.GetObject(dict.GetAt(Key), OpenMode.ForWrite);
        }
        else
        {
            xrec = new Xrecord();
            dict.SetAt(Key, xrec);
            tr.AddNewlyCreatedDBObject(xrec, true);
        }

        var json = StreetSerializer.Serialize(road);
        var buffer = new ResultBuffer();
        for (var i = 0; i < json.Length; i += ChunkLength)
        {
            buffer.Add(new TypedValue(TextCode, json.Substring(i, System.Math.Min(ChunkLength, json.Length - i))));
        }

        xrec.Data = buffer;
    }

    public static void Remove(Transaction tr, DBObject obj)
    {
        if (!HasRoad(tr, obj))
        {
            return;
        }

        var dict = (DBDictionary)tr.GetObject(obj.ExtensionDictionary, OpenMode.ForWrite);
        dict.Remove(Key);
    }
}
