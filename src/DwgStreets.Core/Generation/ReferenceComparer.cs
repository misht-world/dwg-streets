using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DwgStreets.Core.Generation;

/// <summary>Сравнение по ссылке: у record-событий равенство по значению, а нужен конкретный экземпляр.</summary>
internal sealed class ReferenceComparer<T> : IEqualityComparer<T>
    where T : class
{
    public static readonly ReferenceComparer<T> Instance = new();

    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);

    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
}
