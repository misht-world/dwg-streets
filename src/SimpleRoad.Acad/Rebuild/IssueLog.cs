using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Core.Generation;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Проблемы последнего перестроения по улицам и узлам чертежа (в памяти, на время сеанса): палитра показывает
/// проблемы выбранной улицы, SR_CHECK — все. Места уже в координатах чертежа.
/// </summary>
internal static class IssueLog
{
    /// <summary>
    /// Идёт SR_CHECK: улицы и узлы строятся со сверкой, маркерами и записью в журнал. Иначе (обычное перестроение)
    /// проверок и маркеров нет, сообщения — только о том, что не построено.
    /// </summary>
    public static bool Checking { get; private set; }

    /// <summary>Режим проверки на время <c>using</c>.</summary>
    public static System.IDisposable Check()
    {
        Checking = true;
        return new Scope();
    }

    /// <summary>Что показать и сказать после построения: при проверке — всё, иначе — только «не построено».</summary>
    public static IReadOnlyList<Issue> Visible(IReadOnlyList<Issue> issues) => Checking ? issues : issues.Where(i => i.IsFailure).ToList();

    private sealed class Scope : System.IDisposable
    {
        public void Dispose() => Checking = false;
    }

    internal sealed record Entry(string Title, IReadOnlyList<Issue> Issues);

    private static readonly ConditionalWeakTable<Database, Dictionary<string, Entry>> Logs = new();
    private static readonly ConditionalWeakTable<Database, HashSet<string>> Built = new();

    /// <summary>Запомнить проблемы улицы или узла (<paramref name="key"/> — id); пустой список — забыть.</summary>
    public static void Remember(Database db, string key, string title, IReadOnlyList<Issue> issues)
    {
        Built.GetOrCreateValue(db).Add(key);
        var log = Logs.GetOrCreateValue(db);
        if (issues.Count == 0)
        {
            log.Remove(key);
        }
        else
        {
            log[key] = new Entry(title, issues);
        }
    }

    /// <summary>Проблемы улицы или узла; <c>null</c> — после открытия чертежа ещё не перестраивались или проблем нет.</summary>
    public static IReadOnlyList<Issue>? Of(Database db, string key) =>
        Logs.TryGetValue(db, out var log) && log.TryGetValue(key, out var e) ? e.Issues : null;

    /// <summary>Улица или узел перестраивались в этом сеансе.</summary>
    public static bool WasBuilt(Database db, string key) => Built.TryGetValue(db, out var set) && set.Contains(key);

    /// <summary>Все записи чертежа по названию.</summary>
    public static List<Entry> All(Database db) =>
        Logs.TryGetValue(db, out var log) ? log.Values.OrderBy(e => e.Title, System.StringComparer.CurrentCulture).ToList() : new List<Entry>();

    /// <summary>Забыть всё по чертежу (перед полной проверкой).</summary>
    public static void Clear(Database db)
    {
        if (Logs.TryGetValue(db, out var log))
        {
            log.Clear();
        }
    }
}
