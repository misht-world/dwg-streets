using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.UI.Mvvm;

namespace DwgStreets.UI.Palette;

/// <summary>
/// Окно «Поперечник»: редактор шаблона. Для улицы (<see cref="StreetName"/> задан) — «Применить к улице»;
/// всегда — «Сохранить в библиотеку» в выбранный раздел. Правки копятся локально до нажатия кнопки.
/// </summary>
public sealed class TemplateEditorViewModel : Observable
{
    /// <summary>Ширина схемы поперечника, px.</summary>
    public const double PreviewWidth = 300;

    private readonly IPaletteHost _host;
    private readonly Action? _onSaved;
    private string _originalId = "custom";
    private string _originalName = string.Empty;
    private string _templateName = string.Empty;
    private bool _symmetric = true;
    private string _minAxisRadius = string.Empty;
    private int _sideIndex;
    private ElementViewModel? _selected;
    private bool _isDirty;
    private string _status = string.Empty;
    private TemplateSection? _section;

    /// <param name="host">Связь с AutoCAD.</param>
    /// <param name="template">Шаблон, который правится.</param>
    /// <param name="sections">Разделы библиотеки для сохранения.</param>
    /// <param name="section">Раздел, предлагаемый для сохранения (имя).</param>
    /// <param name="streetName">Улица, поперечник которой правится; <c>null</c> — шаблон библиотеки.</param>
    /// <param name="onSaved">Вызывается после сохранения в библиотеку (палитра перечитывает её).</param>
    public TemplateEditorViewModel(
        IPaletteHost host,
        RoadTemplate template,
        IReadOnlyList<TemplateSection> sections,
        string? section = null,
        string? streetName = null,
        Action? onSaved = null)
    {
        _host = host;
        _onSaved = onSaved;
        StreetName = streetName;
        Sections = sections.Where(s => s.Folder.Length > 0).ToList();
        _section = Sections.FirstOrDefault(s => s.Name == section) ?? Sections.FirstOrDefault();
        Left.CollectionChanged += (_, e) => OnCollectionChanged(e);
        Right.CollectionChanged += (_, e) => OnCollectionChanged(e);

        ApplyCommand = new RelayCommand(_ => Apply(), _ => IsStreet && Errors.Count == 0);
        AddElementCommand = new RelayCommand(p => AddElement(p is ElementType t ? t : ElementType.Carriageway));
        RemoveElementCommand = new RelayCommand(_ => RemoveSelected(), _ => Selected is not null);
        MoveUpCommand = new RelayCommand(_ => Move(-1), _ => CanMove(-1));
        MoveDownCommand = new RelayCommand(_ => Move(1), _ => CanMove(1));
        AddLaneCommand = new RelayCommand(_ => Selected?.AddLane(), _ => Selected?.IsCarriageway == true);
        RemoveLaneCommand = new RelayCommand(p => RemoveLane(p as LaneViewModel), _ => Selected?.Lanes.Count > 1);
        SaveTemplateCommand = new RelayCommand(_ => SaveTemplate(), _ => Errors.Count == 0 && Section is not null);

        LoadTemplate(template);
        IsDirty = false;
    }

    /// <summary>Улица, поперечник которой правится; <c>null</c> — шаблон библиотеки.</summary>
    public string? StreetName { get; }

    public bool IsStreet => StreetName is not null;

    public string Title => IsStreet ? $"Поперечник — {StreetName}" : $"Шаблон — {_originalName}";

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

    public ObservableCollection<PreviewItem> Preview { get; } = new();

    public RelayCommand ApplyCommand { get; }

    public RelayCommand AddElementCommand { get; }

    public RelayCommand RemoveElementCommand { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand AddLaneCommand { get; }

    public RelayCommand RemoveLaneCommand { get; }

    public RelayCommand SaveTemplateCommand { get; }

    /// <summary>Id: прежний, пока имя не изменено; новое имя — новый шаблон с id из имени.</summary>
    public string TemplateId => TemplateName.Trim() == _originalName ? _originalId : TemplateLibrary.IdFromName(TemplateName);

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
        TemplateId,
        TemplateName.Trim(),
        Left.Select(e => e.ToModel()).ToArray(),
        Symmetric ? null : Right.Select(e => e.ToModel()).ToArray(),
        Symmetric)
    {
        // Нечисло — 0: шаблон не пройдёт проверку («радиус должен быть больше 0»), кнопки заблокируются.
        MinAxisRadius = string.IsNullOrWhiteSpace(MinAxisRadius) ? null
            : double.TryParse(MinAxisRadius.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0,
    };

    public void LoadTemplate(RoadTemplate template)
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
        Raise(nameof(TemplateName));
        Raise(nameof(Title));
        Raise(nameof(Symmetric));
        Raise(nameof(MinAxisRadius));
        Raise(nameof(SideIndex));
        Raise(nameof(Current));
        Selected = Left.FirstOrDefault();
        OnTemplateChanged();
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

    private void RemoveLane(LaneViewModel? lane)
    {
        if (lane is not null && Selected is { IsCarriageway: true } e && e.Lanes.Count > 1)
        {
            e.Lanes.Remove(lane);
        }
    }

    private void Apply()
    {
        _host.RequestApply(StreetName!, ToTemplate());
        IsDirty = false;
        Status = "Применено к улице.";
    }

    private void SaveTemplate()
    {
        try
        {
            var template = ToTemplate();
            var file = _host.SaveToLibrary(template, Section!.Folder);
            _originalId = template.Id;
            _originalName = template.Name;
            Raise(nameof(Title));
            Status = $"Сохранено в «{Section.Name}»: {file}";
            _onSaved?.Invoke();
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
        Preview.Clear();
        foreach (var item in PreviewItem.Of(ToTemplate(), PreviewWidth))
        {
            Preview.Add(item);
        }

        Raise(nameof(Errors));
        Raise(nameof(ErrorText));
        Raise(nameof(WidthInfo));
    }
}
