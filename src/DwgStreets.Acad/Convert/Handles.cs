using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace DwgStreets.Acad.Convert;

/// <summary>Handle из модели (строка) → объект чертежа.</summary>
internal static class Handles
{
    /// <summary>Id живого объекта по handle; <see cref="ObjectId.Null"/> — нет такого или стёрт.</summary>
    public static ObjectId Find(Database db, string? handle)
    {
        if (string.IsNullOrEmpty(handle)
            || !long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            || !db.TryGetObjectId(new Handle(value), out var id)
            || id.IsNull || id.IsErased)
        {
            return ObjectId.Null;
        }

        return id;
    }
}
