using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>
/// Крупный разрез в палитре (docs/palette-plan.md, П4): поперечник в масштабе, щелчок по полосе — выбор, свойства
/// выбранного ниже. Улица (<see cref="StreetName"/> задан) — каждая правка сразу уходит в чертёж (один шаг Undo;
/// правки одного действия собираются в одну). Шаблон библиотеки — «Сохранить» в выбранный раздел.
/// </summary>
public sealed class CrossSectionViewModel : Observable
{
    /// <summary>Ширина разреза, px.</summary>
    public const double BandsWidth = 300;

    /// <summary>Самая узкая полоса разреза, px: в неё ещё можно попасть щелчком.</summary>
    public const double MinBandWidth = 6;

    private readonly IPaletteHost _host;
    private readonly Action? _onSaved;
    private readonly Action<string> _report;
    private readonly Action<Action> _defer;
    private string _originalId = "custom";
    private string _originalName = string.Empty;
    private string _templateName = string.Empty;
    private bool _symmetric = true;
    private string _minAxisRadius = string.Empty;
    private int _sideIndex;
    private ElementViewModel? _selected;
    private TemplateSection? _section;
    private string? _streetName;

    /// <summary>Шаблон, который сейчас на улице (применён или прочитан из чертежа) / сохранён в библиотеке.</summary>
    private RoadTemplate _baseline;

    private int _loading;
    private bool _applyScheduled;
    private bool _unsaved;

    /// <param name="host">Связь с AutoCAD.</param>
    /// <param name="template">Шаблон, который правится.</param>
    /// <param name="sections">Разделы библиотеки для сохранения.</param>
    /// <param name="section">Раздел, предлагаемый для сохранения (имя).</param>
    /// <param name="streetName">Улица, поперечник которой правится; <c>null</c> — шаблон библиотеки.</param>
    /// <param name="onSaved">Вызывается после сохранения в библиотеку (палитра перечитывает её).</param>
    /// <param name="report">Сообщение в строку подсказки палитры.</param>
    /// <param name="defer">
    /// Отложить применение к улице до конца текущего действия (в палитре — в очередь диспетчера WPF), чтобы правки
    /// одного действия ушли в чертёж одной командой; <c>null</c> — сразу.
    /// </param>
    public CrossSectionViewModel(
        IPaletteHost host,
        RoadTemplate template,
        IReadOnlyList<TemplateSection> sections,
        string? section = null,
        string? streetName = null,
        Action? onSaved = null,
        Action<string>? report = null,
        Action<Action>? defer = null)
    {
        _host = host;
        _onSaved = onSaved;
        _report = report ?? (_ => { });
        _defer = defer ?? (a => a());
        _streetName = streetName;
        _baseline = template;
        Sections = sections.Where(s => s.Folder.Length > 0).ToList();
        _section = Sections.FirstOrDefault(s => s.Name == section) ?? Sections.FirstOrDefault();
        Left.CollectionChanged += (_, e) => OnCollectionChanged(e);
        Right.CollectionChanged += (_, e) => OnCollectionChanged(e);

        SelectBandCommand = new RelayCommand(p => SelectBand(p as SectionBand), p => p is SectionBand { IsAxis: false });
        AddElementCommand = new RelayCommand(p => AddElement(p is ElementType t ? t : ElementType.Carriageway));
        RemoveElementCommand = new RelayCommand(_ => RemoveSelected(), _ => Selected is not null);
        MoveInCommand = new RelayCommand(_ => Move(-1), _ => CanMove(-1));
        MoveOutCommand = new RelayCommand(_ => Move(1), _ => CanMove(1));
        AddLaneCommand = new RelayCommand(_ => Selected?.AddLane(), _ => Selected?.IsCarriageway == true);
        RemoveLaneCommand = new RelayCommand(p => RemoveLane(p as LaneViewModel), _ => Selected?.Lanes.Count > 1);
        SaveTemplateCommand = new RelayCommand(_ => SaveTemplate(), _ => !IsStreet && Errors.Count == 0 && Section is not null);
        SaveAsNewCommand = new RelayCommand(_ => SaveTemplate(asNew: true), _ => !IsStreet && Errors.Count == 0 && Section is not null);

        LoadTemplate(template);
    }

    /// <summary>Улица, поперечник которой правится; <c>null</c> — шаблон библиотеки.</summary>
    public string? StreetName
    {
        get => _streetName;
        set
        {
            if (IsStreet && value is { Length: > 0 })
            {
                Set(ref _streetName, value);
            }
        }
    }

    public bool IsStreet => _streetName is not null;

    /// <summary>Шаблон библиотеки (не улица): имя, раздел, «Сохранить».</summary>
    public bool IsTemplate => !IsStreet;

    /// <summary>Имя шаблона для пути «‹ Шаблоны › имя».</summary>
    public string Title => _originalName;

    /// <summary>Разделы библиотеки, куда можно сохранить шаблон.</summary>
    public IReadOnlyList<TemplateSection> Sections { get; }

    public TemplateSection? Section
    {
        get => _section;
        set => Set(ref _section, value);
    }

    public IReadOnlyList<Choice<ElementType>> ElementTypes => Labels.ElementTypes;

    public IReadOnlyList<Choice<LaneUsage>> LaneUsages => Labels.LaneUsages;

    public ObservableCollection<ElementViewModel> Left { get; } = new();

    public ObservableCollection<ElementViewModel> Right { get; } = new();

    /// <summary>Полосы разреза: левая сторона (снаружи → ось), ось, правая (ось → наружу).</summary>
    public ObservableCollection<SectionBand> Bands { get; } = new();

    /// <summary>Щелчок по полосе разреза — выбрать её элемент.</summary>
    public RelayCommand SelectBandCommand { get; }

    public RelayCommand AddElementCommand { get; }

    public RelayCommand RemoveElementCommand { get; }

    /// <summary>Выбранный элемент — на место ближе к оси.</summary>
    public RelayCommand MoveInCommand { get; }

    /// <summary>Выбранный элемент — на место дальше от оси.</summary>
    public RelayCommand MoveOutCommand { get; }

    public RelayCommand AddLaneCommand { get; }

    public RelayCommand RemoveLaneCommand { get; }

    public RelayCommand SaveTemplateCommand { get; }

    /// <summary>Сохранить новым шаблоном (на основе этого); исходный остаётся как был.</summary>
    public RelayCommand SaveAsNewCommand { get; }

    /// <summary>Id шаблона: «Сохранить» перезаписывает его и при новом имени; новый id — «Сохранить как новый».</summary>
    public string TemplateId => _originalId;

    public string TemplateName
    {
        get => _templateName;
        set
        {
            if (Set(ref _templateName, value ?? string.Empty))
            {
                OnTemplateChanged();
            }
        }
    }

    /// <summary>Минимальный радиус оси, м; пусто — не задан.</summary>
    public string MinAxisRadius
    {
        get => _minAxisRadius;
        set
        {
            if (Set(ref _minAxisRadius, value ?? string.Empty))
            {
                OnTemplateChanged();
            }
        }
    }

    public bool Symmetric
    {
        get => _symmetric;
        set
        {
            if (_symmetric == value)
            {
                return;
            }

            _loading++;
            try
            {
                _symmetric = value;

                // Снятие симметрии: правая сторона начинается копией левой.
                if (!value && Right.Count == 0)
                {
                    foreach (var e in Left)
                    {
                        Right.Add(new ElementViewModel(e.ToModel()));
                    }
                }

                if (value)
                {
                    var index = Selected is not null && Right.Contains(Selected) ? Right.IndexOf(Selected) : -1;
                    _sideIndex = 0;
                    if (index >= 0)
                    {
                        _selected = Left.Count == 0 ? null : Left[Math.Min(index, Left.Count - 1)];
                    }
                }
            }
            finally
            {
                _loading--;
            }

            Raise(nameof(Symmetric));
            Raise(nameof(SideIndex));
            Raise(nameof(Selected));
            OnTemplateChanged();
        }
    }

    /// <summary>Сторона выбранного элемента: 0 — левая (при симметрии — обе), 1 — правая.</summary>
    public int SideIndex
    {
        get => _sideIndex;
        private set
        {
            if (Set(ref _sideIndex, Symmetric ? 0 : value))
            {
                Raise(nameof(Current));
            }
        }
    }

    public ObservableCollection<ElementViewModel> Current => SideIndex == 0 ? Left : Right;

    public ElementViewModel? Selected
    {
        get => _selected;
        set
        {
            if (value is not null && Right.Contains(value) && !Left.Contains(value))
            {
                SideIndex = 1;
            }
            else if (value is not null)
            {
                SideIndex = 0;
            }

            if (Set(ref _selected, value))
            {
                Raise(nameof(HasSelected));
                Raise(nameof(SelectedSide));
                MarkSelectedBands();
            }
        }
    }

    public bool HasSelected => _selected is not null;

    /// <summary>Где выбранный элемент: «Обе стороны» / «Слева» / «Справа».</summary>
    public string SelectedSide => Symmetric ? "Обе стороны" : SideIndex == 0 ? "Слева" : "Справа";

    /// <summary>Шаблон изменён и не сохранён в библиотеку (для улицы — всегда нет: правки применяются сразу).</summary>
    public bool IsDirty => IsTemplate && (_unsaved || !ToTemplate().SameAs(_baseline));

    public IReadOnlyList<string> Errors => ToTemplate().Validate();

    public string ErrorText => Errors.Count == 0 ? string.Empty : (IsStreet ? "Не применено: " : string.Empty) + string.Join("\n", Errors);

    public string WidthInfo
    {
        get
        {
            var t = ToTemplate();
            return string.Format(CultureInfo.InvariantCulture, "Слева {0:0.##} м · справа {1:0.##} м · всего {2:0.##} м", t.WidthOf(Side.Left), t.WidthOf(Side.Right), t.TotalWidth);
        }
    }

    public RoadTemplate ToTemplate() => new(
        TemplateId,
        TemplateName.Trim(),
        Left.Select(e => e.ToModel()).ToArray(),
        Symmetric ? null : Right.Select(e => e.ToModel()).ToArray(),
        Symmetric)
    {
        // Нечисло — 0: шаблон не пройдёт проверку («радиус должен быть больше 0»), применение и сохранение не идут.
        MinAxisRadius = string.IsNullOrWhiteSpace(MinAxisRadius) ? null
            : double.TryParse(MinAxisRadius.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0,
    };

    /// <summary>Загрузить шаблон; первый элемент выбран. Улица в чертеже не меняется.</summary>
    public void LoadTemplate(RoadTemplate template)
    {
        _loading++;
        try
        {
            _originalId = template.Id;
            _originalName = template.Name;
            _templateName = template.Name;
            _symmetric = template.Symmetric;
            _minAxisRadius = template.MinAxisRadius is { } r ? r.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
            Left.Clear();
            Right.Clear();
            foreach (var e in template.Left)
            {
                Left.Add(new ElementViewModel(e));
            }

            foreach (var e in template.Symmetric ? Array.Empty<TemplateElement>() : template.Right.ToArray())
            {
                Right.Add(new ElementViewModel(e));
            }

            _sideIndex = 0;
            _selected = Left.FirstOrDefault();
        }
        finally
        {
            _loading--;
        }

        Raise(nameof(TemplateName));
        Raise(nameof(Title));
        Raise(nameof(Symmetric));
        Raise(nameof(MinAxisRadius));
        Raise(nameof(SideIndex));
        Raise(nameof(Current));
        Raise(nameof(Selected));
        Raise(nameof(HasSelected));
        Raise(nameof(SelectedSide));

        // Точка отсчёта — шаблон в том виде, в каком его отдаёт разрез: загрузка сама ничего не меняет.
        _baseline = ToTemplate();
        _unsaved = false;
        OnTemplateChanged(apply: false);
    }

    /// <summary>
    /// Поперечник улицы перечитан из чертежа (после применения, Undo, Redo). Тот же, что в разрезе, — ничего;
    /// другой — разрез перезагружается, выбор остаётся на той же стороне и месте.
    /// </summary>
    public void Update(RoadTemplate template)
    {
        // Правка ещё не ушла в чертёж — после неё улица перечитается снова.
        if (_applyScheduled || template.SameAs(_baseline))
        {
            return;
        }

        var side = SideIndex;
        var index = Selected is null ? -1 : Current.IndexOf(Selected);
        LoadTemplate(template);
        var list = side == 1 && !Symmetric ? Right : Left;
        if (index >= 0 && list.Count > 0)
        {
            Selected = list[Math.Min(index, list.Count - 1)];
        }
    }

    /// <summary>Отметить шаблон как ещё не сохранённый (новый шаблон из поперечника улицы).</summary>
    public void MarkUnsaved()
    {
        _unsaved = true;
        Raise(nameof(IsDirty));
    }

    public void AddElement(ElementType type)
    {
        var list = Current;
        var index = Selected is not null && list.Contains(Selected) ? list.IndexOf(Selected) + 1 : list.Count;

        // Трамвай: у оси — половина полотна на сторону (пути по обе стороны оси), сбоку — полотно целиком.
        var element = new ElementViewModel(type switch
        {
            ElementType.Carriageway => TemplateElement.Carriageway(new Lane(3.5)),
            ElementType.TramBed => TemplateElement.TramBed(atAxis: index == 0),
            _ => TemplateElement.Of(type, type == ElementType.Gap ? 0.5 : 2),
        });
        _loading++;
        try
        {
            list.Insert(index, element);
        }
        finally
        {
            _loading--;
        }

        Selected = element;
        OnTemplateChanged();
    }

    public void RemoveSelected()
    {
        if (Selected is null)
        {
            return;
        }

        var list = Current;
        var index = list.IndexOf(Selected);
        _loading++;
        try
        {
            list.Remove(Selected);
        }
        finally
        {
            _loading--;
        }

        Selected = list.Count == 0 ? null : list[Math.Min(index, list.Count - 1)];
        OnTemplateChanged();
    }

    /// <summary>Сдвиг выбранного элемента: −1 — к оси, +1 — наружу.</summary>
    public void Move(int delta)
    {
        if (!CanMove(delta))
        {
            return;
        }

        var list = Current;
        var index = list.IndexOf(Selected!);
        list.Move(index, index + delta);
    }

    public bool CanMove(int delta)
    {
        if (Selected is null || !Current.Contains(Selected))
        {
            return false;
        }

        var target = Current.IndexOf(Selected) + delta;
        return target >= 0 && target < Current.Count;
    }

    /// <summary>Выбрать элемент полосы разреза. При симметрии правая сторона — та же, что левая.</summary>
    public void SelectBand(SectionBand? band)
    {
        if (band is not { IsAxis: false })
        {
            return;
        }

        var list = band.Side == Side.Right && !Symmetric ? Right : Left;
        if (band.Index < list.Count)
        {
            Selected = list[band.Index];
        }
    }

    private void RemoveLane(LaneViewModel? lane)
    {
        if (lane is not null && Selected is { IsCarriageway: true } e && e.Lanes.Count > 1)
        {
            e.Lanes.Remove(lane);
        }
    }

    /// <param name="asNew">
    /// <c>true</c> — «Сохранить как новый»: новый шаблон рядом с исходным (имя занято — «… (копия)»), дальше правится
    /// он; <c>false</c> — исходный шаблон перезаписывается (тот же id, и при новом имени).
    /// </param>
    private void SaveTemplate(bool asNew = false)
    {
        try
        {
            var template = ToTemplate();
            if (asNew)
            {
                template = Unique(template, _host.LoadLibrary().Sections.SelectMany(s => s.Templates).ToList());
                _templateName = template.Name;
                Raise(nameof(TemplateName));
            }

            var file = _host.SaveToLibrary(template, Section!.Folder);
            _originalId = template.Id;
            _originalName = template.Name;
            _baseline = ToTemplate();
            _unsaved = false;
            Raise(nameof(Title));
            Raise(nameof(IsDirty));
            _report((asNew ? $"Новый шаблон «{template.Name}» сохранён" : $"«{template.Name}» сохранён") + $" в раздел «{Section.Name}»: {file}");
            _onSaved?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _report("Не удалось сохранить: " + ex.Message);
        }
    }

    /// <summary>Шаблон под своим именем, если имя и id свободны; иначе — «… (копия)», «… (копия 2)».</summary>
    private static RoadTemplate Unique(RoadTemplate template, IReadOnlyCollection<RoadTemplate> existing)
    {
        var id = TemplateLibrary.IdFromName(template.Name);
        var taken = existing.Any(t => string.Equals(t.Name, template.Name, StringComparison.CurrentCultureIgnoreCase) || t.Id == id);
        return taken ? PaletteViewModel.Copy(template, existing) : template with { Id = id };
    }

    private void OnCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        foreach (ElementViewModel item in e.NewItems ?? Array.Empty<ElementViewModel>())
        {
            item.Changed += (_, _) => OnTemplateChanged();
        }

        if (_loading == 0)
        {
            OnTemplateChanged();
        }
    }

    private void OnTemplateChanged(bool apply = true)
    {
        if (_loading > 0)
        {
            return;
        }

        FillBands();
        Raise(nameof(Errors));
        Raise(nameof(ErrorText));
        Raise(nameof(WidthInfo));
        Raise(nameof(IsDirty));
        Raise(nameof(SelectedSide));
        if (apply)
        {
            ScheduleApply();
        }
    }

    /// <summary>Улица: применить в чертёж, когда действие закончится (несколько правок одного действия — одна команда).</summary>
    private void ScheduleApply()
    {
        if (!IsStreet || _applyScheduled)
        {
            return;
        }

        _applyScheduled = true;
        _defer(ApplyNow);
    }

    private void ApplyNow()
    {
        _applyScheduled = false;
        var template = ToTemplate();
        if (template.SameAs(_baseline) || template.Validate().Count > 0)
        {
            return;
        }

        _baseline = template;
        _host.RequestApply(_streetName!, template);
    }

    private void FillBands()
    {
        Bands.Clear();
        var t = ToTemplate();
        var left = t.On(Side.Left).Select((e, i) => (Element: e, Side: Side.Left, Index: i)).Reverse();
        var right = t.On(Side.Right).Select((e, i) => (Element: e, Side: Side.Right, Index: i));
        var items = left.Concat(right).ToList();
        var widths = Scale(items.Select(i => i.Element.TotalWidth).ToList(), BandsWidth - 2, MinBandWidth);
        for (var k = 0; k < items.Count; k++)
        {
            if (k == t.On(Side.Left).Count)
            {
                Bands.Add(SectionBand.Axis());
            }

            Bands.Add(SectionBand.Of(items[k].Element, items[k].Side, items[k].Index, widths[k]));
        }

        if (t.On(Side.Right).Count == 0)
        {
            Bands.Add(SectionBand.Axis());
        }

        MarkSelectedBands();
    }

    private void MarkSelectedBands()
    {
        var index = Selected is null ? -1 : Current.IndexOf(Selected);
        foreach (var band in Bands)
        {
            band.IsSelected = !band.IsAxis && band.Index == index && (Symmetric || band.Side == (SideIndex == 0 ? Side.Left : Side.Right));
        }
    }

    /// <summary>
    /// Ширины полос в px: в масштабе, сумма — <paramref name="total"/>; узкие (отступ) — не уже <paramref name="min"/>,
    /// остальные ужимаются.
    /// </summary>
    public static IReadOnlyList<double> Scale(IReadOnlyList<double> meters, double total, double min)
    {
        var sum = meters.Sum();
        if (meters.Count == 0 || !(sum > 0))
        {
            return meters.Select(_ => 0.0).ToList();
        }

        var small = new bool[meters.Count];
        for (var pass = 0; pass < meters.Count; pass++)
        {
            var fixedCount = small.Count(s => s);
            var rest = meters.Where((_, i) => !small[i]).Sum();
            var scale = rest > 0 ? (total - fixedCount * min) / rest : 0;
            var changed = false;
            for (var i = 0; i < meters.Count; i++)
            {
                if (!small[i] && meters[i] * scale < min)
                {
                    small[i] = true;
                    changed = true;
                }
            }

            if (!changed)
            {
                return meters.Select((m, i) => small[i] ? min : m * scale).ToList();
            }
        }

        return meters.Select(_ => total / meters.Count).ToList();
    }
}

/// <summary>Полоса крупного разреза: элемент шаблона в масштабе; щелчок — выбор.</summary>
public sealed class SectionBand : Observable
{
    /// <summary>Подпись ширины помещается в полосу от этой ширины, px.</summary>
    private const double TextWidth = 20;

    private bool _isSelected;

    private SectionBand(Side side, int index, double width, string color, string tip, string text, IReadOnlyList<BandLane> lanes)
    {
        Side = side;
        Index = index;
        Width = width;
        Color = color;
        Tip = tip;
        Text = text;
        Lanes = lanes;
    }

    public Side Side { get; }

    /// <summary>Место элемента на своей стороне от оси; −1 — ось.</summary>
    public int Index { get; }

    public double Width { get; }

    public string Color { get; }

    public string Tip { get; }

    /// <summary>Ширина, м — если помещается.</summary>
    public string Text { get; }

    /// <summary>Полосы проезжей части слева направо на разрезе; пусто — не проезжая часть.</summary>
    public IReadOnlyList<BandLane> Lanes { get; }

    public bool HasLanes => Lanes.Count > 0;

    public bool IsAxis => Index < 0;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    internal static SectionBand Axis() => new(Side.Left, -1, 2, "#C0392B", "Ось улицы", string.Empty, Array.Empty<BandLane>());

    internal static SectionBand Of(TemplateElement e, Side side, int index, double width)
    {
        var lanes = Array.Empty<BandLane>();
        if (e.Type == ElementType.Carriageway && e.Lanes.Count > 0 && e.TotalWidth > 0)
        {
            // Слева от оси полосы идут справа налево (от оси наружу).
            var ordered = side == Side.Left ? e.Lanes.Reverse().ToList() : e.Lanes.ToList();
            lanes = ordered.Select((l, i) =>
            {
                var w = width * l.Width / e.TotalWidth;
                return new BandLane(w, w >= TextWidth ? Number(l.Width) : string.Empty, i == ordered.Count - 1, l.Usage != LaneUsage.General);
            }).ToArray();
        }

        var tip = e.Type == ElementType.Carriageway
            ? string.Format(CultureInfo.InvariantCulture, "{0} · {1} пол. · {2:0.##} м", Labels.Of(e.Type), e.Lanes.Count, e.TotalWidth)
            : string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.##} м", Labels.Of(e.Type), e.TotalWidth);
        return new SectionBand(side, index, width, Labels.ColorOf(e.Type), tip + "\nЩелчок — свойства", width >= TextWidth ? Number(e.TotalWidth) : string.Empty, lanes);
    }

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Полоса движения на разрезе: ширина в px, подпись, последняя ли (без разделителя), особое назначение.</summary>
public sealed record BandLane(double Width, string Text, bool IsLast, bool IsSpecial);
