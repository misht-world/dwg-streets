using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Mvvm;

namespace DwgStreets.UI.Palette;

/// <summary>Прямоугольник схемы поперечника.</summary>
public sealed record PreviewItem(double Width, string Color, string Label, bool IsAxis)
{
    /// <summary>
    /// Схема шаблона шириной <paramref name="width"/> px: левая сторона слева (снаружи → ось), ось 2 px,
    /// правая сторона (ось → наружу). Ширины — из элементов шаблона в масштабе.
    /// </summary>
    public static IReadOnlyList<PreviewItem> Of(RoadTemplate t, double width)
    {
        var result = new List<PreviewItem>();
        var total = t.TotalWidth;
        if (!(total > 0))
        {
            return result;
        }

        var scale = (width - 2) / total;
        foreach (var e in t.On(Side.Left).Reverse())
        {
            result.Add(new PreviewItem(e.TotalWidth * scale, Labels.ColorOf(e.Type), Labels.Of(e.Type), false));
        }

        result.Add(new PreviewItem(2, "#C0392B", "Ось", true));
        foreach (var e in t.On(Side.Right))
        {
            result.Add(new PreviewItem(e.TotalWidth * scale, Labels.ColorOf(e.Type), Labels.Of(e.Type), false));
        }

        return result;
    }
}

/// <summary>Плитка шаблона улицы: схема поперечника, имя, отметка «по умолчанию».</summary>
public sealed record TemplateTile(RoadTemplate Template, IReadOnlyList<PreviewItem> Preview, bool IsDefault)
{
    /// <summary>Ширина схемы на плитке, px.</summary>
    public const double PreviewWidth = 136;

    public string Name => Template.Name;

    public string Tip => string.Format(CultureInfo.InvariantCulture, "{0} — {1:0.##} м", Template.Name, Template.TotalWidth)
        + (IsDefault ? "\nПо умолчанию для DS_STREET" : string.Empty);
}

/// <summary>
/// Палитра улицы: плитки шаблонов (щелчок — шаблон к выбранной улице), кнопка «По умолчанию» (шаблон для
/// DS_STREET) и редактор поперечника. Правки поперечника копятся локально и уходят в чертёж по «Применить».
/// </summary>
public sealed class TemplateEditorViewModel : Observable
{
    /// <summary>Ширина схемы поперечника, px.</summary>
    public const double PreviewWidth = 300;

    private readonly IPaletteHost _host;
    private string _roadName = string.Empty;
    private string _axisInfo = "Ось не выбрана";
    private bool _hasAxis;
    private string _templateId = "custom";
    private string _templateName = "Новый шаблон";
    private bool _symmetric = true;
    private string _minAxisRadius = string.Empty;
    private int _sideIndex;
    private ElementViewModel? _selected;
    private bool _isDirty;
    private string _status = string.Empty;
    private RoadTemplate? _selectedLibraryTemplate;
    private string? _defaultId;

    public TemplateEditorViewModel(IPaletteHost host)
    {
        _host = host;
        Left.CollectionChanged += (_, e) => OnCollectionChanged(e);
        Right.CollectionChanged += (_, e) => OnCollectionChanged(e);

        PickRoadCommand = new RelayCommand(_ => _host.RequestPickRoad());
        ApplyCommand = new RelayCommand(_ => Apply(), _ => HasAxis && Errors.Count == 0);
        AddElementCommand = new RelayCommand(p => AddElement(p is ElementType t ? t : ElementType.Carriageway));
        RemoveElementCommand = new RelayCommand(_ => RemoveSelected(), _ => Selected is not null);
        MoveUpCommand = new RelayCommand(_ => Move(-1), _ => CanMove(-1));
        MoveDownCommand = new RelayCommand(_ => Move(1), _ => CanMove(1));
        AddLaneCommand = new RelayCommand(_ => Selected?.AddLane(), _ => Selected?.IsCarriageway == true);
        RemoveLaneCommand = new RelayCommand(p => RemoveLane(p as LaneViewModel), _ => Selected?.Lanes.Count > 1);
        LoadTemplateCommand = new RelayCommand(_ => LoadTemplate(SelectedLibraryTemplate!), _ => SelectedLibraryTemplate is not null);
        SaveTemplateCommand = new RelayCommand(_ => SaveTemplate(), _ => Errors.Count == 0);
        RefreshLibraryCommand = new RelayCommand(_ => RefreshLibrary());
        SetDefaultCommand = new RelayCommand(_ => SetDefault(), _ => SelectedLibraryTemplate is { } t && t.Id != _defaultId);

        _defaultId = _host.LoadDefaultTemplateId();
        RefreshLibrary();
        if ((Library.FirstOrDefault(t => t.Id == _defaultId) ?? Library.FirstOrDefault()) is { } first)
        {
            LoadTemplate(first);
            IsDirty = false;
        }
    }

    /// <summary>Плитки шаблонов библиотеки.</summary>
    public ObservableCollection<TemplateTile> Tiles { get; } = new();

    public RelayCommand SetDefaultCommand { get; }

    /// <summary>
    /// Плитка текущего шаблона. Выбор плитки пользователем загружает шаблон и, если выбрана ось, сразу применяет его.
    /// </summary>
    public TemplateTile? SelectedTile
    {
        get => Tiles.FirstOrDefault(t => ReferenceEquals(t.Template, SelectedLibraryTemplate));
        set
        {
            if (value is null || ReferenceEquals(value.Template, SelectedLibraryTemplate) && !IsDirty)
            {
                return;
            }

            LoadTemplate(value.Template);
            if (HasAxis && Errors.Count == 0)
            {
                Apply();
            }
        }
    }

    public IReadOnlyList<Choice<ElementType>> ElementTypes => Labels.ElementTypes;

    public IReadOnlyList<Choice<LaneUsage>> LaneUsages => Labels.LaneUsages;

    public ObservableCollection<ElementViewModel> Left { get; } = new();

    public ObservableCollection<ElementViewModel> Right { get; } = new();

    public ObservableCollection<RoadTemplate> Library { get; } = new();

    public ObservableCollection<PreviewItem> Preview { get; } = new();

    public RelayCommand PickRoadCommand { get; }

    public RelayCommand ApplyCommand { get; }

    public RelayCommand AddElementCommand { get; }

    public RelayCommand RemoveElementCommand { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand AddLaneCommand { get; }

    public RelayCommand RemoveLaneCommand { get; }

    public RelayCommand LoadTemplateCommand { get; }

    public RelayCommand SaveTemplateCommand { get; }

    public RelayCommand RefreshLibraryCommand { get; }

    public string RoadName
    {
        get => _roadName;
        set
        {
            if (Set(ref _roadName, value))
            {
                IsDirty = true;
            }
        }
    }

    public string AxisInfo
    {
        get => _axisInfo;
        private set => Set(ref _axisInfo, value);
    }

    public bool HasAxis
    {
        get => _hasAxis;
        private set => Set(ref _hasAxis, value);
    }

    public string TemplateId
    {
        get => _templateId;
        set
        {
            if (Set(ref _templateId, value))
            {
                OnTemplateChanged();
            }
        }
    }

    public string TemplateName
    {
        get => _templateName;
        set
        {
            if (Set(ref _templateName, value))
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
            if (Set(ref _minAxisRadius, value))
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
            if (!Set(ref _symmetric, value))
            {
                return;
            }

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
                SideIndex = 0;
            }

            OnTemplateChanged();
        }
    }

    /// <summary>0 — левая сторона, 1 — правая.</summary>
    public int SideIndex
    {
        get => _sideIndex;
        set
        {
            if (Set(ref _sideIndex, Symmetric ? 0 : value))
            {
                Selected = Current.FirstOrDefault();
                Raise(nameof(Current));
            }
        }
    }

    public ObservableCollection<ElementViewModel> Current => SideIndex == 0 ? Left : Right;

    public ElementViewModel? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public RoadTemplate? SelectedLibraryTemplate
    {
        get => _selectedLibraryTemplate;
        set
        {
            if (Set(ref _selectedLibraryTemplate, value))
            {
                Raise(nameof(SelectedTile));
            }
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => Set(ref _isDirty, value);
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public IReadOnlyList<string> Errors => ToTemplate().Validate();

    public string ErrorText => string.Join("\n", Errors);

    public string WidthInfo
    {
        get
        {
            var t = ToTemplate();
            return string.Format(CultureInfo.InvariantCulture, "Слева {0:0.##} м · справа {1:0.##} м · всего {2:0.##} м", t.WidthOf(Side.Left), t.WidthOf(Side.Right), t.TotalWidth);
        }
    }

    public RoadTemplate ToTemplate() => new(
        TemplateId.Trim(),
        TemplateName.Trim(),
        Left.Select(e => e.ToModel()).ToArray(),
        Symmetric ? null : Right.Select(e => e.ToModel()).ToArray(),
        Symmetric)
    {
        // Нечисло — 0: шаблон не пройдёт проверку («радиус должен быть больше 0»), применение заблокируется.
        MinAxisRadius = string.IsNullOrWhiteSpace(MinAxisRadius) ? null
            : double.TryParse(MinAxisRadius.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0,
    };

    /// <summary>Ось выбрана в чертеже: дорога (или <c>null</c>, если на оси ещё нет модели).</summary>
    public void LoadRoad(string axisInfo, Street? road)
    {
        HasAxis = true;
        AxisInfo = axisInfo;
        if (road is not null)
        {
            _roadName = road.Name;
            Raise(nameof(RoadName));
            LoadTemplate(road.Template);
            Status = "Загружен поперечник улицы.";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(_roadName))
            {
                _roadName = "Улица";
                Raise(nameof(RoadName));
            }

            Status = "На оси ещё нет улицы — щелчок по плитке или «Применить» создаст её.";
        }

        IsDirty = false;
    }

    /// <summary>Шаблон применён в чертеже.</summary>
    public void MarkApplied(string message)
    {
        IsDirty = false;
        Status = message;
    }

    public void LoadTemplate(RoadTemplate template)
    {
        _templateId = template.Id;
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
        Raise(nameof(TemplateId));
        Raise(nameof(TemplateName));
        Raise(nameof(Symmetric));
        Raise(nameof(MinAxisRadius));
        Raise(nameof(SideIndex));
        Raise(nameof(Current));
        Selected = Left.FirstOrDefault();
        SelectedLibraryTemplate = Library.FirstOrDefault(t => t.Id == template.Id);
        OnTemplateChanged();
    }

    public void AddElement(ElementType type)
    {
        var element = new ElementViewModel(type == ElementType.Carriageway
            ? TemplateElement.Carriageway(new Lane(3.5))
            : TemplateElement.Of(type, type == ElementType.Gap ? 0.5 : 2));
        var list = Current;
        var index = Selected is not null && list.Contains(Selected) ? list.IndexOf(Selected) + 1 : list.Count;
        list.Insert(index, element);
        Selected = element;
    }

    public void RemoveSelected()
    {
        if (Selected is null)
        {
            return;
        }

        var list = Current;
        var index = list.IndexOf(Selected);
        list.Remove(Selected);
        Selected = list.Count == 0 ? null : list[Math.Min(index, list.Count - 1)];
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

    public void RefreshLibrary()
    {
        var (templates, errors) = _host.LoadLibrary();
        Library.Clear();
        foreach (var t in templates)
        {
            Library.Add(t);
        }

        SelectedLibraryTemplate = Library.FirstOrDefault(t => t.Id == TemplateId) ?? Library.FirstOrDefault();
        RebuildTiles();
        if (errors.Count > 0)
        {
            Status = "Не прочитаны: " + string.Join("; ", errors);
        }
    }

    private void SetDefault()
    {
        if (SelectedLibraryTemplate is not { } template)
        {
            return;
        }

        try
        {
            _host.SaveDefaultTemplate(template.Id);
            _defaultId = template.Id;
            RebuildTiles();
            Status = $"«{template.Name}» — шаблон по умолчанию для новых улиц (DS_STREET).";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить: " + ex.Message;
        }
    }

    private void RebuildTiles()
    {
        Tiles.Clear();
        foreach (var t in Library)
        {
            Tiles.Add(new TemplateTile(t, PreviewItem.Of(t, TemplateTile.PreviewWidth), t.Id == (_defaultId ?? Library.FirstOrDefault()?.Id)));
        }

        Raise(nameof(SelectedTile));
    }

    private void RemoveLane(LaneViewModel? lane)
    {
        if (lane is not null && Selected is { IsCarriageway: true } e && e.Lanes.Count > 1)
        {
            e.Lanes.Remove(lane);
        }
    }

    private void Apply()
    {
        var name = string.IsNullOrWhiteSpace(RoadName) ? "Улица" : RoadName.Trim();
        _host.RequestApply(name, ToTemplate());
    }

    private void SaveTemplate()
    {
        try
        {
            var file = _host.SaveToLibrary(ToTemplate());
            Status = "Шаблон сохранён: " + file;
            RefreshLibrary();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить: " + ex.Message;
        }
    }

    private void OnCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        foreach (ElementViewModel item in e.NewItems ?? Array.Empty<ElementViewModel>())
        {
            item.Changed += (_, _) => OnTemplateChanged();
        }

        OnTemplateChanged();
    }

    private void OnTemplateChanged()
    {
        IsDirty = true;
        RebuildPreview();
        Raise(nameof(Errors));
        Raise(nameof(ErrorText));
        Raise(nameof(WidthInfo));
    }

    private void RebuildPreview()
    {
        Preview.Clear();
        foreach (var item in PreviewItem.Of(ToTemplate(), PreviewWidth))
        {
            Preview.Add(item);
        }
    }
}
