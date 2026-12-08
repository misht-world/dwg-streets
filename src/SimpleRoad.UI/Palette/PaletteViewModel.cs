using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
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

    /// <summary>Шаблон библиотеки открыт для изменения («Изменить», «Дублировать») — его разрез и «Сохранить».</summary>
    Template,

    /// <summary>Выбран перекрёсток (его блок в чертеже) — карточка узла.</summary>
    Junction,
}

/// <summary>
/// Палитра (docs/palette-plan.md): показывает то, что выбрано в чертеже (<see cref="Mode"/>); сверху — строка
/// подсказки (<see cref="Hint"/>). Улица — крупный разрез (<see cref="CrossSection"/>), правки сразу в чертеже.
/// Библиотека шаблонов: щелчок по плитке — шаблон к линиям; ☆ — шаблон по умолчанию для SR_STREET; «⋯» —
/// дублировать, изменить (разрез шаблона в палитре).
/// </summary>
public sealed class PaletteViewModel : Observable
{
    private readonly IPaletteHost _host;
    private readonly Action<Action>? _defer;
    private CrossSectionViewModel? _streetSection;
    private CrossSectionViewModel? _templateSection;
    private JunctionCardViewModel? _junction;
    private IReadOnlyList<TemplateSection> _library = Array.Empty<TemplateSection>();
    private string? _defaultId;
    private Street? _street;
    private string _axisInfo = "Улица не выбрана";
    private string _roadName = string.Empty;
    private IReadOnlyList<string> _joinedNames = Array.Empty<string>();
    private IReadOnlyList<IssueRow>? _issues;
    private string _status = string.Empty;
    private ElementPropertiesViewModel? _element;

    /// <param name="host">Связь с AutoCAD.</param>
    /// <param name="defer">
    /// Отложить действие до конца текущего события UI (в AutoCAD — диспетчер WPF): правки разреза одного действия
    /// уходят в чертёж одной командой. <c>null</c> — сразу.
    /// </param>
    public PaletteViewModel(IPaletteHost host, Action<Action>? defer = null)
    {
        _host = host;
        _defer = defer;
        PickRoadCommand = new RelayCommand(_ => _host.RequestPickRoad());
        ApplyTileCommand = new RelayCommand(p => ApplyTile(p as TemplateTile), p => p is TemplateTile);
        SetDefaultCommand = new RelayCommand(p => SetDefault(p as TemplateTile), p => p is TemplateTile { IsDefault: false });
        EditTileCommand = new RelayCommand(p => EditTile(p as TemplateTile), p => p is TemplateTile);
        DuplicateTileCommand = new RelayCommand(p => DuplicateTile(p as TemplateTile), p => p is TemplateTile);
        SaveStreetAsTemplateCommand = new RelayCommand(_ => SaveStreetAsTemplate(), _ => _streetSection is not null);
        CloseTemplateCommand = new RelayCommand(_ => CloseTemplate(), _ => _templateSection is not null);
        RefreshLibraryCommand = new RelayCommand(_ => RefreshLibrary());
        AddElementCommand = new RelayCommand(p => AddElement(p as ElementTile), p => p is ElementTile);
        BackToStreetCommand = new RelayCommand(_ => BackToStreet(), _ => _element is not null);
        DeleteElementCommand = new RelayCommand(_ => DeleteElement(), _ => _element is not null);
        ShowIssueCommand = new RelayCommand(p => _host.ShowPlace(((IssueRow)p!).At!.Value), p => p is IssueRow { At: not null });

        _defaultId = _host.LoadDefaultTemplateId();
        RefreshLibrary();
    }

    /// <summary>Что показывает палитра.</summary>
    public PaletteMode Mode => _templateSection is not null ? PaletteMode.Template
        : _junction is not null ? PaletteMode.Junction
        : _street is null ? PaletteMode.Library
        : _element is null ? PaletteMode.Street
        : PaletteMode.Element;

    public bool IsLibraryMode => Mode == PaletteMode.Library;

    public bool IsStreetMode => Mode == PaletteMode.Street;

    public bool IsElementMode => Mode == PaletteMode.Element;

    public bool IsTemplateMode => Mode == PaletteMode.Template;

    public bool IsJunctionMode => Mode == PaletteMode.Junction;

    /// <summary>Карточка выбранного перекрёстка; <c>null</c> — не выбран.</summary>
    public JunctionCardViewModel? Junction => _junction;

    /// <summary>
    /// Крупный разрез: шаблона библиотеки (режим <see cref="PaletteMode.Template"/>) или выбранной улицы
    /// (<see cref="PaletteMode.Street"/>); в остальных режимах не показывается.
    /// </summary>
    public CrossSectionViewModel? CrossSection => Mode switch
    {
        PaletteMode.Template => _templateSection,
        PaletteMode.Street => _streetSection,
        _ => null,
    };

    public bool HasCrossSection => CrossSection is not null;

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
        PaletteMode.Street => "Щёлкните полосу в разрезе — её свойства ниже, правки сразу на улице (Undo — назад). Добавить — плитка, затем точки в чертеже.",
        PaletteMode.Junction => "Радиусы — числом здесь или ручками на углах в чертеже. ⌖ у угла — показать его.",
        PaletteMode.Template => _templateSection!.IsDirty
            ? "Шаблон изменён — «Сохранить» запишет его в библиотеку. Улицы в чертеже не меняются."
            : "Шаблон библиотеки: щёлкните полосу в разрезе — её свойства ниже. Улицы в чертеже не меняются.",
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

    /// <summary>Режим сменился: флаги режимов, разрез, подсказка, библиотека свёрнута при улице.</summary>
    private void RaiseMode()
    {
        Raise(nameof(Mode));
        Raise(nameof(IsLibraryMode));
        Raise(nameof(IsStreetMode));
        Raise(nameof(IsElementMode));
        Raise(nameof(IsTemplateMode));
        Raise(nameof(IsJunctionMode));
        Raise(nameof(Junction));
        Raise(nameof(CrossSection));
        Raise(nameof(HasCrossSection));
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

    /// <summary>Поперечник улицы — в библиотеку: разрез нового шаблона (имя, раздел, «Сохранить»).</summary>
    public RelayCommand SaveStreetAsTemplateCommand { get; }

    /// <summary>«‹ Шаблоны»: закрыть шаблон библиотеки, палитра снова показывает выбранное в чертеже.</summary>
    public RelayCommand CloseTemplateCommand { get; }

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
            if (_streetSection is not null)
            {
                _streetSection.StreetName = name;
            }

            // Разрез — источник поперечника (в нём могут быть ещё не применённые правки).
            var template = _streetSection?.ToTemplate() is { } t && t.Validate().Count == 0 ? t : _street.Template;
            _host.RequestApply(name, template);
            Raise(nameof(RoadName));
        }
    }

    /// <summary>Улица — проезд (шаблон из раздела «Проезды»): строка о примыкании и радиус.</summary>
    public bool IsPassage => _street?.IsPassage == true;

    /// <summary>Проблемы выбранной улицы при последнем перестроении; <c>null</c> — ещё не перестраивалась в этом сеансе.</summary>
    public IReadOnlyList<IssueRow> Issues => _issues ?? Array.Empty<IssueRow>();

    public bool HasIssues => Issues.Count > 0;

    /// <summary>Заголовок раздела «Проверки»: число предупреждений и сведений или «не проверялась».</summary>
    public string IssuesInfo
    {
        get
        {
            if (_issues is null)
            {
                return "Проверки — по команде SR_CHECK.";
            }

            var warnings = _issues.Count(i => !i.IsInfo);
            var infos = _issues.Count - warnings;
            return _issues.Count == 0
                ? "Проверки (SR_CHECK) — замечаний нет."
                : $"Проверки (SR_CHECK) — предупреждений: {warnings}, сведений: {infos}. Щелчок — показать на чертеже.";
        }
    }

    /// <summary>Показать место проблемы на чертеже.</summary>
    public RelayCommand ShowIssueCommand { get; }

    /// <summary>«Проезд — примыкает к «…»» или подсказка, как примкнуть.</summary>
    public string PassageInfo => _joinedNames.Count == 0
        ? "Проезд — ни к чему не примыкает. Дотяните конец оси внутрь улицы."
        : "Проезд — примыкает к " + string.Join(", ", _joinedNames.Select(n => $"«{n}»"));

    /// <summary>Радиус закруглений примыкания, м (один на всё примыкание); применяется по Enter (<see cref="FieldCommit"/>).</summary>
    public string JoinRadius
    {
        get => _street is null ? string.Empty : _street.JoinRadius.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (_street is null)
            {
                return;
            }

            if (!double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) || r <= 0 || r > 100)
            {
                Status = "Радиус — положительное число, м.";
                Raise(nameof(JoinRadius));
                return;
            }

            if (Math.Abs(r - _street.JoinRadius) <= Tolerance.Eps)
            {
                return;
            }

            _street = _street with { JoinRadius = r };
            _host.RequestEditElement(string.Empty, s => s with { JoinRadius = r });
            Raise(nameof(JoinRadius));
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
    public void LoadRoad(
        string axisInfo, Street? street, string? elementId = null, IReadOnlyList<LaneArrow>? lanes = null, IReadOnlyList<string>? joinedNames = null,
        IReadOnlyList<Issue>? issues = null)
    {
        _joinedNames = joinedNames ?? Array.Empty<string>();
        _issues = issues?.OrderBy(i => i.Level).Select(i => new IssueRow(i.Message, i.Level == IssueLevel.Info, i.At)).ToList();
        var before = Mode;
        CloseCleanTemplate();
        _junction = null;
        var sameStreet = street is not null && _street?.Id == street.Id && _streetSection is not null;
        _street = street;
        if (street is null)
        {
            _streetSection = null;
        }
        else if (sameStreet)
        {
            _streetSection!.StreetName = street.Name;
            _streetSection.Update(street.Template);
        }
        else
        {
            _streetSection = new CrossSectionViewModel(_host, street.Template, _library, street.CategoryId, street.Name, RefreshLibrary, m => Status = m, _defer);
        }

        var element = street?.Elements.FirstOrDefault(e => e.Id == elementId);
        Element = element is null ? null : new ElementPropertiesViewModel(_host, element, m => Status = m, lanes);
        _roadName = street?.Name ?? string.Empty;
        AxisInfo = street is null ? axisInfo + " — не улица" : axisInfo;
        foreach (var tile in ElementTiles)
        {
            tile.Reason = street is null ? null : tile.Template.CannotAddReason(street);
        }

        Status = street is null ? "Эта линия — не улица. Щёлкните шаблон ниже и выберите её — она станет улицей." : string.Empty;
        Raise(nameof(HasStreet));
        Raise(nameof(RoadName));
        Raise(nameof(StreetTemplateInfo));
        Raise(nameof(IsPassage));
        Raise(nameof(PassageInfo));
        Raise(nameof(JoinRadius));
        Raise(nameof(Issues));
        Raise(nameof(HasIssues));
        Raise(nameof(IssuesInfo));
        if (Mode != before || street is null || !sameStreet)
        {
            RaiseMode();
        }
    }

    /// <summary>
    /// Выбран перекрёсток (блок узла в чертеже): карточка — улицы, радиусы углов, повороты трамвая.
    /// <paramref name="streetNames"/> — названия улиц по id.
    /// </summary>
    public void LoadJunction(Junction junction, JunctionGeometry geometry, IReadOnlyDictionary<string, string> streetNames)
    {
        var same = _junction?.Id == junction.Id;
        CloseCleanTemplate();
        _street = null;
        _streetSection = null;
        Element = null;
        _roadName = string.Empty;
        AxisInfo = "Перекрёсток";
        _junction = new JunctionCardViewModel(_host, junction, geometry, streetNames, m => Status = m);
        if (!same)
        {
            Status = string.Empty;
        }

        Raise(nameof(HasStreet));
        Raise(nameof(RoadName));
        Raise(nameof(StreetTemplateInfo));
        RaiseMode();
    }

    /// <summary>Выбор в чертеже сменился: несохранённый шаблон остаётся открытым, сохранённый — закрывается.</summary>
    private void CloseCleanTemplate()
    {
        if (_templateSection is { IsDirty: false })
        {
            _templateSection = null;
        }
    }

    private void OpenTemplate(CrossSectionViewModel section)
    {
        section.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CrossSectionViewModel.IsDirty) && section == _templateSection)
            {
                Raise(nameof(Hint));
            }
        };
        _templateSection = section;
        Element = null;
        RaiseMode();
    }

    private void CloseTemplate()
    {
        _templateSection = null;
        Status = string.Empty;
        RaiseMode();
    }

    /// <summary>В чертеже ничего не выбрано — палитра показывает библиотеку.</summary>
    public void ClearSelection()
    {
        CloseCleanTemplate();
        _junction = null;
        _streetSection = null;
        _street = null;
        Element = null;
        _roadName = string.Empty;
        AxisInfo = "Улица не выбрана";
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
            Status = string.Empty;
            OpenTemplate(LibrarySection(tile.Template, tile.Section));
        }
    }

    /// <summary>
    /// Копия шаблона в том же разделе (сразу сохраняется в пользовательскую библиотеку) и её разрез в палитре.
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
        OpenTemplate(LibrarySection(copy, section.Name));
        Status = $"Создан «{copy.Name}» в разделе «{section.Name}».";
    }

    /// <summary>Разрез шаблона библиотеки (не улицы): правки копятся до «Сохранить».</summary>
    private CrossSectionViewModel LibrarySection(RoadTemplate template, string? section) =>
        new(_host, template, _library, section, onSaved: RefreshLibrary, report: m => Status = m);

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

    /// <summary>Поперечник улицы — новым шаблоном библиотеки: имя «… (копия)», раздел улицы; ещё не сохранён.</summary>
    private void SaveStreetAsTemplate()
    {
        if (_streetSection is null)
        {
            return;
        }

        var copy = Copy(_streetSection.ToTemplate(), _library.SelectMany(s => s.Templates).ToList());
        var section = LibrarySection(copy, _street?.CategoryId);
        section.MarkUnsaved();
        Status = string.Empty;
        OpenTemplate(section);
    }
}
