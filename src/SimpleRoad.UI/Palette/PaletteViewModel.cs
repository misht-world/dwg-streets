using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.UI.Mvvm;

namespace SimpleRoad.UI.Palette;

/// <summary>Плитка шаблона: схема поперечника, имя, отметка «по умолчанию».</summary>
public sealed record TemplateTile(RoadTemplate Template, string Section, IReadOnlyList<PreviewItem> Preview, bool IsDefault)
{
    /// <summary>Ширина схемы на плитке, px.</summary>
    public const double PreviewWidth = 136;

    public string Name => Template.Name;

    public string Tip => string.Format(CultureInfo.InvariantCulture, "{0} — {1:0.##} м\nЩелчок — применить к линиям", Template.Name, Template.TotalWidth);

    public string DefaultTip => IsDefault ? "Шаблон по умолчанию для SR_STREET" : "Сделать шаблоном по умолчанию для SR_STREET";
}

/// <summary>Раздел библиотеки в палитре. Свёрнут, кроме раздела шаблона по умолчанию и разделов с найденным.</summary>
public sealed class SectionView : Observable
{
    private bool _isExpanded;

    public SectionView(string name, IReadOnlyList<TemplateTile> tiles, bool isExpanded)
    {
        Name = name;
        Tiles = tiles;
        _isExpanded = isExpanded;
    }

    public string Name { get; }

    public IReadOnlyList<TemplateTile> Tiles { get; }

    public bool IsEmpty => Tiles.Count == 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }
}

/// <summary>Что показывает палитра: то, что выбрано в чертеже.</summary>
public enum PaletteMode
{
    /// <summary>Ничего не выбрано — библиотека шаблонов.</summary>
    Library,

    /// <summary>Выбрана ось улицы — улица, «Добавить», свёрнутая библиотека.</summary>
    Street,

    /// <summary>Выбрана ось элемента — путь «улица › элемент» и свойства элемента.</summary>
    Element,
}

/// <summary>
/// Палитра (docs/palette-plan.md): показывает то, что выбрано в чертеже (<see cref="Mode"/>); сверху — строка
/// подсказки (<see cref="Hint"/>). Библиотека шаблонов: щелчок по плитке — шаблон к линиям; ☆ — шаблон по умолчанию
/// для SR_STREET; «⋯» — дублировать, изменить.
/// </summary>
public sealed class PaletteViewModel : Observable
{
    /// <summary>Ширина схемы поперечника улицы, px.</summary>
    public const double PreviewWidth = 300;

    private readonly IPaletteHost _host;
    private IReadOnlyList<TemplateSection> _library = Array.Empty<TemplateSection>();
    private string? _defaultId;
    private Street? _street;
    private string _axisInfo = "Улица не выбрана";
    private string _roadName = string.Empty;
    private string _status = string.Empty;
    private ElementPropertiesViewModel? _element;

    public PaletteViewModel(IPaletteHost host)
    {
        _host = host;
        PickRoadCommand = new RelayCommand(_ => _host.RequestPickRoad());
        ApplyTileCommand = new RelayCommand(p => ApplyTile(p as TemplateTile), p => p is TemplateTile);
        SetDefaultCommand = new RelayCommand(p => SetDefault(p as TemplateTile), p => p is TemplateTile { IsDefault: false });
        EditTileCommand = new RelayCommand(p => EditTile(p as TemplateTile), p => p is TemplateTile);
        DuplicateTileCommand = new RelayCommand(p => DuplicateTile(p as TemplateTile), p => p is TemplateTile);
        EditStreetCommand = new RelayCommand(_ => EditStreet(), _ => _street is not null);
        RefreshLibraryCommand = new RelayCommand(_ => RefreshLibrary());
        AddElementCommand = new RelayCommand(p => AddElement(p as ElementTile), p => p is ElementTile);
        BackToStreetCommand = new RelayCommand(_ => BackToStreet(), _ => _element is not null);
        DeleteElementCommand = new RelayCommand(_ => DeleteElement(), _ => _element is not null);

        _defaultId = _host.LoadDefaultTemplateId();
        RefreshLibrary();
    }

    /// <summary>Что показывает палитра.</summary>
    public PaletteMode Mode => _street is null ? PaletteMode.Library : _element is null ? PaletteMode.Street : PaletteMode.Element;

    public bool IsLibraryMode => Mode == PaletteMode.Library;

    public bool IsStreetMode => Mode == PaletteMode.Street;

    public bool IsElementMode => Mode == PaletteMode.Element;

    private bool _libraryExpanded = true;

    /// <summary>Библиотека раскрыта: без улицы — да; при выбранной улице свёрнута вниз (раскрыть можно щелчком).</summary>
    public bool LibraryExpanded
    {
        get => _libraryExpanded;
        set => Set(ref _libraryExpanded, value);
    }

    /// <summary>Строка подсказки сверху: сообщение о текущем действии, иначе — что можно сделать сейчас.</summary>
    public string Hint => !string.IsNullOrEmpty(_status) ? _status : Mode switch
    {
        PaletteMode.Library => "Выберите ось улицы в чертеже или нарисуйте полилинию и щёлкните шаблон ниже.",
        PaletteMode.Street => "Добавить — щёлкните плитку, затем точки в чертеже. Свойства элемента — выберите его ось.",
        _ => "Длина и место — ручками на оси в чертеже.",
    };

    /// <summary>Назад от элемента к его улице.</summary>
    public RelayCommand BackToStreetCommand { get; }

    /// <summary>Удалить выбранный элемент (как ERASE его оси; Undo — вернуть).</summary>
    public RelayCommand DeleteElementCommand { get; }

    private string _libraryFilter = string.Empty;

    /// <summary>Поиск по библиотеке: показываются шаблоны, в имени которых есть строка, их разделы раскрыты.</summary>
    public string LibraryFilter
    {
        get => _libraryFilter;
        set
        {
            if (Set(ref _libraryFilter, value ?? string.Empty))
            {
                FillSections();
            }
        }
    }

    public ObservableCollection<SectionView> Sections { get; } = new();

    public ObservableCollection<PreviewItem> StreetPreview { get; } = new();

    /// <summary>Шаблоны элементов: доп. полоса, карман.</summary>
    public ObservableCollection<ElementTile> ElementTiles { get; } = new();

    /// <summary>Плитки «Добавить» по группам.</summary>
    public ObservableCollection<ElementGroup> ElementGroups { get; } = new();

    private ElementAddOptions? _addOptions;

    private string? _actionPrompt;

    /// <summary>Параметры идущей вставки (доп. полоса — отгоны) для строки подсказки; <c>null</c> — нет.</summary>
    public ElementAddOptions? AddOptions
    {
        get => _addOptions;
        private set
        {
            Set(ref _addOptions, value);
            Raise(nameof(HasAddOptions));
        }
    }

    public bool HasAddOptions => _addOptions is not null;

    /// <summary>Вставка закончилась (или отменена): параметры из строки подсказки убираются, подсказка — по режиму.</summary>
    public void EndAction()
    {
        AddOptions = null;
        if (_actionPrompt is not null && Status == _actionPrompt)
        {
            Status = string.Empty;
        }

        _actionPrompt = null;
    }

    /// <summary>Элемент, ось которого выбрана; <c>null</c> — выбрана основная ось.</summary>
    public ElementPropertiesViewModel? Element
    {
        get => _element;
        private set
        {
            Set(ref _element, value);
            Raise(nameof(HasElement));
        }
    }

    /// <summary>Режим сменился: флаги режимов, подсказка, библиотека свёрнута при улице.</summary>
    private void RaiseMode()
    {
        Raise(nameof(Mode));
        Raise(nameof(IsLibraryMode));
        Raise(nameof(IsStreetMode));
        Raise(nameof(IsElementMode));
        Raise(nameof(Hint));
        LibraryExpanded = Mode == PaletteMode.Library;
    }

    public bool HasElement => _element is not null;

    public RelayCommand AddElementCommand { get; }

    public RelayCommand PickRoadCommand { get; }

    public RelayCommand ApplyTileCommand { get; }

    public RelayCommand SetDefaultCommand { get; }

    public RelayCommand EditTileCommand { get; }

    public RelayCommand DuplicateTileCommand { get; }

    public RelayCommand EditStreetCommand { get; }

    public RelayCommand RefreshLibraryCommand { get; }

    public bool HasStreet => _street is not null;

    public string AxisInfo
    {
        get => _axisInfo;
        private set => Set(ref _axisInfo, value);
    }

    /// <summary>Название улицы; изменение сразу записывается в чертёж.</summary>
    public string RoadName
    {
        get => _roadName;
        set
        {
            var name = value.Trim();
            if (_street is null || name.Length == 0 || name == _street.Name)
            {
                Raise(nameof(RoadName));
                return;
            }

            _roadName = name;
            _street = _street with { Name = name };
            _host.RequestApply(name, _street.Template);
            Raise(nameof(RoadName));
        }
    }

    public string StreetTemplateInfo => _street is null
        ? string.Empty
        : string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.##} м", _street.Template.Name, _street.Template.TotalWidth);

    /// <summary>Сообщение о текущем действии или его итоге; пусто — в подсказке то, что можно сделать сейчас.</summary>
    public string Status
    {
        get => _status;
        set
        {
            if (Set(ref _status, value ?? string.Empty))
            {
                Raise(nameof(Hint));
            }
        }
    }

    /// <summary>
    /// Улица выбрана в чертеже (или <c>null</c>, если на линии нет улицы). <paramref name="elementId"/> — выбрана ось
    /// этого элемента: в палитре показываются его свойства.
    /// </summary>
    public void LoadRoad(string axisInfo, Street? street, string? elementId = null, IReadOnlyList<LaneArrow>? lanes = null)
    {
        var before = Mode;
        _street = street;
        var element = street?.Elements.FirstOrDefault(e => e.Id == elementId);
        Element = element is null ? null : new ElementPropertiesViewModel(_host, element, m => Status = m, lanes);
        _roadName = street?.Name ?? string.Empty;
        AxisInfo = street is null ? axisInfo + " — не улица" : axisInfo;
        StreetPreview.Clear();
        if (street is not null)
        {
            foreach (var item in PreviewItem.Of(street.Template, PreviewWidth))
            {
                StreetPreview.Add(item);
            }
        }

        foreach (var tile in ElementTiles)
        {
            tile.Reason = street is null ? null : tile.Template.CannotAddReason(street);
        }

        Status = street is null ? "Эта линия — не улица. Щёлкните шаблон ниже и выберите её — она станет улицей." : string.Empty;
        Raise(nameof(HasStreet));
        Raise(nameof(RoadName));
        Raise(nameof(StreetTemplateInfo));
        if (Mode != before || street is null)
        {
            RaiseMode();
        }
    }

    /// <summary>В чертеже ничего не выбрано — палитра показывает библиотеку.</summary>
    public void ClearSelection()
    {
        _street = null;
        Element = null;
        _roadName = string.Empty;
        AxisInfo = "Улица не выбрана";
        StreetPreview.Clear();
        Status = string.Empty;
        Raise(nameof(HasStreet));
        Raise(nameof(RoadName));
        Raise(nameof(StreetTemplateInfo));
        RaiseMode();
    }

    private void DeleteElement()
    {
        if (_element is not { } element)
        {
            return;
        }

        _host.RequestDeleteElement(element.Id);
        Element = null;
        RaiseMode();
        Status = $"{element.Title} — удалено. Вернуть — Undo (Ctrl+Z).";
    }

    private void BackToStreet()
    {
        Element = null;
        RaiseMode();
        _host.ShowStreet();
    }

    public void RefreshLibrary()
    {
        var (elements, elementErrors) = _host.LoadElements();
        ElementTiles.Clear();
        foreach (var t in elements)
        {
            ElementTiles.Add(new ElementTile(t) { Reason = _street is null ? null : t.CannotAddReason(_street) });
        }

        ElementGroups.Clear();
        foreach (var name in ElementGroup.Order)
        {
            var tiles = ElementTiles.Where(t => ElementGroup.Of(t.Template.Kind) == name).ToList();
            if (tiles.Count > 0)
            {
                ElementGroups.Add(new ElementGroup(name, tiles));
            }
        }

        var (sections, libraryErrors) = _host.LoadLibrary();
        var errors = libraryErrors.Concat(elementErrors).ToList();
        _library = sections;
        FillSections();
        Status = errors.Count > 0 ? "Не прочитаны: " + string.Join("; ", errors) : Status;
    }

    /// <summary>
    /// Разделы по библиотеке и поиску: без поиска — все, раскрыт раздел шаблона по умолчанию; с поиском — только
    /// разделы с найденным, раскрытые.
    /// </summary>
    private void FillSections()
    {
        var defaultId = _defaultId ?? _library.SelectMany(s => s.Templates).FirstOrDefault()?.Id;
        var filter = _libraryFilter.Trim();
        Sections.Clear();
        foreach (var s in _library)
        {
            var tiles = s.Templates
                .Where(t => filter.Length == 0 || t.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .Select(t => new TemplateTile(t, s.Name, PreviewItem.Of(t, TemplateTile.PreviewWidth), t.Id == defaultId))
                .ToList();
            if (filter.Length > 0 && tiles.Count == 0)
            {
                continue;
            }

            Sections.Add(new SectionView(s.Name, tiles, filter.Length > 0 || tiles.Any(t => t.IsDefault)));
        }
    }

    private void ApplyTile(TemplateTile? tile)
    {
        if (tile is not null)
        {
            Status = $"«{tile.Name}»: выберите линии в чертеже.";
            _host.RequestApplyToLines(tile.Template, tile.Section);
        }
    }

    private void AddElement(ElementTile? tile)
    {
        if (tile is { Reason: { } reason })
        {
            Status = $"«{tile.Name}»: {reason}";
            return;
        }

        if (tile is not null)
        {
            Status = tile.Template.Kind switch
            {
                AttachKind.ExtraLane => $"«{tile.Name}»: щёлкните у кромки проезжей части начало, затем конец (на оси другой улицы или проезда — без отгона). Esc — отмена.",
                AttachKind.SideRoad => $"«{tile.Name}»: щёлкните у кромки проезжей части начало съезда, затем конец въезда.",
                AttachKind.Platform => $"«{tile.Name}»: щёлкните у кромки начало площадки (в кармане — в нём).",
                AttachKind.TramPlatform => $"«{tile.Name}»: щёлкните на трамвайном полотне со стороны платформы её начало — проезжая часть отогнётся.",
                AttachKind.Stop => $"«{tile.Name}»: щёлкните у кромки проезжей части начало заезда — карман и площадка встанут вместе.",
                AttachKind.Driveway => $"«{tile.Name}»: щёлкните у кромки место въезда, затем конец или «Граница».",
                AttachKind.CrossSidewalk or AttachKind.BikeCrossing => $"«{tile.Name}»: щёлкните начало и конец оси поперёк улицы.",
                AttachKind.Arrows => $"«{tile.Name}»: щёлкните начало и конец линии поперёк полос — на каждой встанет стрелка.",
                _ => $"«{tile.Name}»: щёлкните у кромки проезжей части начало заезда.",
            };
            _actionPrompt = Status;
            AddOptions = tile.Template.Kind == AttachKind.ExtraLane ? new ElementAddOptions() : null;
            _host.RequestAddElement(tile.Template, AddOptions);
        }
    }

    private void SetDefault(TemplateTile? tile)
    {
        if (tile is null)
        {
            return;
        }

        try
        {
            _host.SaveDefaultTemplate(tile.Template.Id);
            _defaultId = tile.Template.Id;
            RefreshLibrary();
            Status = $"«{tile.Name}» — шаблон по умолчанию для новых улиц (SR_STREET).";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить: " + ex.Message;
        }
    }

    private void EditTile(TemplateTile? tile)
    {
        if (tile is not null)
        {
            _host.ShowEditor(new TemplateEditorViewModel(_host, tile.Template, _library, tile.Section, onSaved: RefreshLibrary));
        }
    }

    /// <summary>
    /// Копия шаблона в том же разделе (сразу сохраняется в пользовательскую библиотеку) и окно её изменения.
    /// </summary>
    private void DuplicateTile(TemplateTile? tile)
    {
        var section = _library.FirstOrDefault(s => s.Name == tile?.Section && s.Folder.Length > 0);
        if (tile is null || section is null)
        {
            return;
        }

        var all = _library.SelectMany(s => s.Templates).ToList();
        var copy = Copy(tile.Template, all);
        try
        {
            _host.SaveToLibrary(copy, section.Folder);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось сохранить копию: " + ex.Message;
            return;
        }

        RefreshLibrary();
        Status = $"Создан «{copy.Name}» в разделе «{section.Name}».";
        _host.ShowEditor(new TemplateEditorViewModel(_host, copy, _library, section.Name, onSaved: RefreshLibrary));
    }

    /// <summary>Копия шаблона с незанятыми именем («… (копия)», «… (копия 2)») и id.</summary>
    public static RoadTemplate Copy(RoadTemplate template, IReadOnlyCollection<RoadTemplate> existing)
    {
        var names = new HashSet<string>(existing.Select(t => t.Name), StringComparer.CurrentCultureIgnoreCase);
        var ids = new HashSet<string>(existing.Select(t => t.Id), StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? $"{template.Name} (копия)" : $"{template.Name} (копия {n})";
            var id = TemplateLibrary.IdFromName(name);
            if (!names.Contains(name) && !ids.Contains(id))
            {
                return template with { Id = id, Name = name };
            }
        }
    }

    private void EditStreet()
    {
        if (_street is not null)
        {
            _host.ShowEditor(new TemplateEditorViewModel(_host, _street.Template, _library, _street.CategoryId, _street.Name, RefreshLibrary));
        }
    }
}
