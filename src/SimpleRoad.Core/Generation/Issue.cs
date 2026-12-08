using System;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Generation;

/// <summary>Уровень проблемы: предупреждение (что-то не построено или не по правилам) или сведение (обрыв оси).</summary>
public enum IssueLevel
{
    Warning,
    Info,
}

/// <summary>
/// Проблема построения (этап 6, SPEC §7): текст и место. Место — точка чертежа (<see cref="At"/>) или расстояние по
/// основной оси улицы (<see cref="S"/>, переводится в точку при построении улицы); нет ни того ни другого — место не
/// известно. Строка приводится к проблеме без места, поэтому старые сообщения пишутся как раньше.
/// </summary>
public sealed record Issue(string Message, Vec2? At = null, double? S = null, IssueLevel Level = IssueLevel.Warning)
{
    public static implicit operator Issue(string message) => new(message);

    public bool Contains(string text) => Message.IndexOf(text, StringComparison.Ordinal) >= 0;

    public bool StartsWith(string text) => Message.StartsWith(text, StringComparison.Ordinal);

    public override string ToString() => Message;
}
