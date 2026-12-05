using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Storage;

/// <summary>
/// Узлы чертежа: словарь "SF_JUNCTIONS" в Named Objects Dictionary, в нём по XRecord на узел (ключ — id узла), JSON кусками.
/// </summary>
internal static class JunctionStorage
{
    public const string Key = "SF_JUNCTIONS";

    private const int ChunkLength = 1000;

    private const int TextCode = 300;

    /// <summary>Все узлы. Нечитаемые записи пропускаются, причина — в <paramref name="errors"/>.</summary>
    public static List<Junction> ReadAll(Transaction tr, Database db, List<string>? errors = null)
    {
        var result = new List<Junction>();
        if (Dictionary(tr, db, forWrite: false) is not { } dict)
        {
            return result;
        }

        foreach (DBDictionaryEntry entry in dict)
        {
            if (tr.GetObject(entry.Value, OpenMode.ForRead) is not Xrecord xrec || xrec.Data is null)
            {
                continue;
            }

            var sb = new StringBuilder();
            foreach (var value in xrec.Data.AsArray().Where(v => v.TypeCode == TextCode))
            {
                sb.Append((string)value.Value);
            }

            try
            {
                result.Add(JunctionSerializer.Deserialize(sb.ToString()));
            }
            catch (JsonException ex)
            {
                errors?.Add($"узел {entry.Key}: {ex.Message}");
            }
        }

        return result;
    }

    public static void Write(Transaction tr, Database db, Junction junction)
    {
        var dict = Dictionary(tr, db, forWrite: true)!;
        Xrecord xrec;
        if (dict.Contains(junction.Id))
        {
            xrec = (Xrecord)tr.GetObject(dict.GetAt(junction.Id), OpenMode.ForWrite);
        }
        else
        {
            xrec = new Xrecord();
            dict.SetAt(junction.Id, xrec);
            tr.AddNewlyCreatedDBObject(xrec, true);
        }

        var json = JunctionSerializer.Serialize(junction);
        var buffer = new ResultBuffer();
        for (var i = 0; i < json.Length; i += ChunkLength)
        {
            buffer.Add(new TypedValue(TextCode, json.Substring(i, System.Math.Min(ChunkLength, json.Length - i))));
        }

        xrec.Data = buffer;
    }

    public static void Remove(Transaction tr, Database db, string id)
    {
        if (Dictionary(tr, db, forWrite: true) is { } dict && dict.Contains(id))
        {
            tr.GetObject(dict.GetAt(id), OpenMode.ForWrite).Erase();
        }
    }

    private static DBDictionary? Dictionary(Transaction tr, Database db, bool forWrite)
    {
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        if (nod.Contains(Key))
        {
            return (DBDictionary)tr.GetObject(nod.GetAt(Key), forWrite ? OpenMode.ForWrite : OpenMode.ForRead);
        }

        if (!forWrite)
        {
            return null;
        }

        nod.UpgradeOpen();
        var dict = new DBDictionary();
        nod.SetAt(Key, dict);
        tr.AddNewlyCreatedDBObject(dict, true);
        return dict;
    }
}
