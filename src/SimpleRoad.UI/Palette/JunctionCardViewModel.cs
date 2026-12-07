using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Карточка перекрёстка (docs/palette-plan.md, П5): улицы узла, общий радиус, углы со своими радиусами, повороты
/// трамвая, «Удалить узел». Каждая правка — сразу в чертёж (через <see cref="IPaletteHost.RequestJunctionEdit"/>).
/// </summary>
public sealed class JunctionCardViewModel : Observable
{
    private readonly IPaletteHost _host;
    private readonly Junction _junction;
    private readonly Action<string> _report;

    /// <param name="junction">Узел из чертежа.</param>
    /// <param name="geometry">Его геометрия (углы, пути трамвая, предупреждения).</param>
    /// <param name="streetNames">Названия улиц по id.</param>
    public JunctionCardViewModel(IPaletteHost host, Junction junction, JunctionGeometry geometry, IReadOnlyDictionary<string, string> streetNames, Action<string>? report = null)
    {
        _host = host;
        _junction = junction;
        _report = report ?? (_ => { });
        string Name(int road) =>
            road >= 0 && road < junction.RoadIds.Count && streetNames.TryGetValue(junction.RoadIds[road], out var n) ? n : "улица";

        Title = string.Join(" × ", junction.RoadIds.Select((_, i) => Name(i)).Distinct());

        // Угол — между ветвью ключа и следующей против часовой; у прямого продолжения (радиус 0) сопряжения нет.
        Corners = geometry.Corners
            .Where(c => c.Radius > 0)
            .Select(c =>
            {
                var next = geometry.Corners.FirstOrDefault(o => Math.Abs(Angles.Normalize(o.StartAngle - c.StartAngle - c.Angle)) < 1e-6
                    || Math.Abs(Angles.Normalize(o.StartAngle - c.StartAngle - c.Angle) - (2 * Math.PI)) < 1e-6);
                var a = Name(RoadOf(c.Key));
                var b = next is null ? a : Name(RoadOf(next.Key));
                var name = Compass(c.StartAngle + (c.Angle / 2)) + " · " + (a == b ? a : a + " — " + b);
                return new JunctionCornerRow(this, c.Key, name, junction.RadiusAt(c.Key), junction.CornerRadii.ContainsKey(c.Key));
            })
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();

        var directions = geometry.Tracks.GroupBy(t => (t.Ref.Road, t.Ref.Direction)).ToDictionary(g => g.Key, g => g.First().Direction);
        string Arm(TrackRef t) =>
            Name(t.Road) + (directions.TryGetValue((t.Road, t.Direction), out var d) ? " (" + Compass(d.Angle) + ")" : string.Empty);
        TramTurns = junction.TramTurns
            .Select((t, i) => new TramTurnRow(this, i, Arm(t.From) + " → " + Arm(t.To), t.Radius, geometry.TramTurnArcs.Any(a => a.Index == i)))
            .ToList();
        HasTracks = geometry.Tracks.Count > 0;
        Warnings = string.Join("\n", geometry.Warnings);
        _cornerRadius = Number(junction.CornerRadius);

        AddTramTurnCommand = new RelayCommand(_ => AddTramTurn(), _ => HasTracks);
        DeleteCommand = new RelayCommand(_ => Delete());
    }

    public string Id => _junction.Id;

    /// <summary>«ул. Ленина × пр. Мира».</summary>
    public string Title { get; }

    public IReadOnlyList<JunctionCornerRow> Corners { get; }

    public bool HasCorners => Corners.Count > 0;

    public IReadOnlyList<TramTurnRow> TramTurns { get; }

    public bool HasTramTurns => TramTurns.Count > 0;

    /// <summary>В узел входят трамвайные пути — можно добавить поворот.</summary>
    public bool HasTracks { get; }

    public string Warnings { get; }

    public RelayCommand AddTramTurnCommand { get; }

    public RelayCommand DeleteCommand { get; }

    private string _cornerRadius;

    /// <summary>Радиус на всех углах, м (углы со своим радиусом — не меняются).</summary>
    public string CornerRadius
    {
        get => _cornerRadius;
        set
        {
            if (Parse(value) is not { } r)
            {
                _report("Радиус — число больше 0, м.");
                Raise(nameof(CornerRadius));
                return;
            }

            if (Set(ref _cornerRadius, Number(r)) && !Tolerance.AreEqual(r, _junction.CornerRadius))
            {
                Edit(j => j with { CornerRadius = r });
            }
        }
    }

    internal void Edit(Func<Junction, Junction> change) => _host.RequestJunctionEdit(_junction.Id, change);

    internal void Highlight(string cornerKey) => _host.HighlightCorner(_junction.Id, cornerKey);

    internal void Report(string message) => _report(message);

    private void AddTramTurn()
    {
        _report("Поворот трамвая: щёлкните путь у узла, откуда, затем путь, куда. Те же пути ещё раз — снять. Enter — готово.");
        _host.RequestTramTurn(_junction.Id);
    }

    private void Delete()
    {
        _host.RequestDeleteJunction(_junction.Id);
        _report($"Узел «{Title}» удалён, улицы перестроены без него. Вернуть — Undo (Ctrl+Z).");
    }

    private static int RoadOf(string cornerKey) =>
        int.TryParse(cornerKey.TrimEnd('+', '-'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : -1;

    /// <summary>Сторона света направления (верх чертежа — север): «С», «СВ», «В»…</summary>
    public static string Compass(double angle)
    {
        var names = new[] { "В", "СВ", "С", "СЗ", "З", "ЮЗ", "Ю", "ЮВ" };
        var sector = (int)Math.Round(Angles.Normalize(angle) / (Math.PI / 4)) % 8;
        return names[sector];
    }

    internal static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Число больше 0 (точка или запятая); иначе <c>null</c>.</summary>
    internal static double? Parse(string? text) =>
        double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && r > 0 && r < 1000
            ? r
            : null;
}

/// <summary>Угол узла: название, свой радиус или общий, «показать в чертеже».</summary>
public sealed class JunctionCornerRow : Observable
{
    private readonly JunctionCardViewModel _card;
    private string _radius;

    internal JunctionCornerRow(JunctionCardViewModel card, string key, string name, double radius, bool isOwn)
    {
        _card = card;
        Key = key;
        Name = name;
        _radius = JunctionCardViewModel.Number(radius);
        IsOwn = isOwn;
        ResetCommand = new RelayCommand(_ => _card.Edit(j => j.WithCornerRadius(Key, j.CornerRadius)), _ => IsOwn);
        ShowCommand = new RelayCommand(_ => _card.Highlight(Key));
    }

    public string Key { get; }

    /// <summary>«СВ · ул. Ленина — пр. Мира».</summary>
    public string Name { get; }

    /// <summary>Радиус угла свой (не общий).</summary>
    public bool IsOwn { get; }

    public string Radius
    {
        get => _radius;
        set
        {
            if (JunctionCardViewModel.Parse(value) is not { } r)
            {
                _card.Report("Радиус — число больше 0, м.");
                Raise(nameof(Radius));
                return;
            }

            if (Set(ref _radius, JunctionCardViewModel.Number(r)))
            {
                _card.Edit(j => j.WithCornerRadius(Key, r));
            }
        }
    }

    /// <summary>Вернуть общий радиус узла.</summary>
    public RelayCommand ResetCommand { get; }

    /// <summary>Показать угол в чертеже.</summary>
    public RelayCommand ShowCommand { get; }
}

/// <summary>Поворот трамвая: откуда → куда, радиус (у внутреннего), «×» — снять.</summary>
public sealed class TramTurnRow : Observable
{
    private readonly JunctionCardViewModel _card;
    private string _radius;

    internal TramTurnRow(JunctionCardViewModel card, int index, string name, double radius, bool isInner)
    {
        _card = card;
        Index = index;
        Name = name;
        _radius = JunctionCardViewModel.Number(radius);
        IsInner = isInner;
        RemoveCommand = new RelayCommand(_ => _card.Edit(j => j.WithoutTramTurn(Index)));
    }

    public int Index { get; }

    public string Name { get; }

    /// <summary>
    /// Внутренний поворот (ближе к углу): его радиус задаётся; остальные между теми же ветвями — концентричны ему.
    /// </summary>
    public bool IsInner { get; }

    public string Radius
    {
        get => _radius;
        set
        {
            if (JunctionCardViewModel.Parse(value) is not { } r)
            {
                _card.Report("Радиус — число больше 0, м.");
                Raise(nameof(Radius));
                return;
            }

            if (r < TramTurn.MinRadius)
            {
                _card.Report(string.Format(CultureInfo.InvariantCulture, "Радиус поворота трамвая — не меньше {0:0} м.", TramTurn.MinRadius));
                r = TramTurn.MinRadius;
            }

            if (Set(ref _radius, JunctionCardViewModel.Number(r)))
            {
                _card.Edit(j => j.WithTramTurnRadius(Index, r));
            }
            else
            {
                Raise(nameof(Radius));
            }
        }
    }

    public RelayCommand RemoveCommand { get; }
}
