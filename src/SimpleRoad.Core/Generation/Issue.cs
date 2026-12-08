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
/// основной оси улицы (<see cref="S"/>) и смещение от неё влево (<see cref="Offset"/>) — переводятся в точку при
/// построении улицы; нет ни того ни другого — место не известно. Строка приводится к проблеме без места, поэтому
/// старые сообщения пишутся как раньше.
/// </summary>
public sealed record Issue(string Message, Vec2? At = null, double? S = null, double Offset = 0, IssueLevel Level = IssueLevel.Warning)
{
    /// <summary>Проблема в точке <paramref name="s"/> основной оси, со смещением <paramref name="offset"/> влево.</summary>
    public static Issue OnAxis(string message, double s, double offset = 0, IssueLevel level = IssueLevel.Warning) => new(message, null, s, offset, level);

    /// <summary>Проблема в точке чертежа.</summary>
    public static Issue Near(string message, Vec2 at, IssueLevel level = IssueLevel.Warning) => new(message, at, null, 0, level);

    /// <summary>Точка проблемы на улице с основной осью <paramref name="axis"/>; места нет — <c>null</c>.</summary>
    public Vec2? Place(Path2? axis)
    {
        if (At is { } at)
        {
            return at;
        }

        if (S is not { } s || axis is null)
        {
            return null;
        }

        var t = Math.Max(0, Math.Min(axis.Length, s));
        return axis.PointAt(t) + (axis.TangentAt(t).PerpLeft * Offset);
    }

    public static implicit operator Issue(string message) => new(message);

    public bool Contains(string text) => Message.IndexOf(text, StringComparison.Ordinal) >= 0;

    public bool StartsWith(string text) => Message.StartsWith(text, StringComparison.Ordinal);

    /// <summary>
    /// Что-то не построено (элемент, угол, заливка): по соглашению такие сообщения содержат «не построен…» или
    /// «пропущен…». Их видно и при обычном перестроении; остальные проблемы — только по SR_CHECK.
    /// </summary>
    public bool IsFailure => Level == IssueLevel.Warning
        && (Message.IndexOf("не построен", StringComparison.Ordinal) >= 0 || Message.IndexOf("пропущен", StringComparison.Ordinal) >= 0);

    public override string ToString() => Message;
}
