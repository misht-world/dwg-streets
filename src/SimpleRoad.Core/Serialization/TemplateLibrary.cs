using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Serialization;

/// <summary>
/// Раздел библиотеки шаблонов — папка первого уровня. <see cref="Folder"/> — имя папки (с номером для порядка,
/// например «2 Магистральные улицы районного значения»), <see cref="Name"/> — без номера.
/// </summary>
public sealed record TemplateSection(string Name, string Folder, IReadOnlyList<RoadTemplate> Templates);

/// <summary>
/// Библиотека шаблонов поперечника: по файлу *.json на шаблон, разделы — папки первого уровня (вложенные папки
/// относятся к своему разделу; файлы в корне — раздел «Прочие»). Порядок разделов — по имени папки, поэтому
/// номер в начале имени задаёт порядок и не показывается.
/// Корни читаются по порядку (поставляемые → пользовательские в %APPDATA%\SimpleRoad\templates): одноимённые
/// разделы сливаются, шаблон с тем же id из более позднего корня заменяет прежний.
/// </summary>
public sealed class TemplateLibrary
{
    /// <summary>Раздел для файлов в корне библиотеки.</summary>
    public const string OtherSection = "Прочие";

    /// <summary>Раздел проездов: улица с шаблоном отсюда — проезд, примыкает к другим улицам (<see cref="Model.Street.IsPassage"/>).</summary>
    public const string PassageSection = "Проезды";

    private static readonly Regex OrderPrefix = new(@"^\d+[\s._-]*", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _folders = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly List<string> _errors = new();

    /// <summary>Все шаблоны: по разделам, внутри раздела — по имени.</summary>
    public IReadOnlyList<RoadTemplate> Templates => Sections.SelectMany(s => s.Templates).ToList();

    /// <summary>Разделы, включая пустые папки; «Прочие» — последним и только если в нём есть шаблоны.</summary>
    public IReadOnlyList<TemplateSection> Sections
    {
        get
        {
            var result = _folders
                .OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
                .Select(p => new TemplateSection(p.Key, p.Value, Of(p.Key)))
                .ToList();
            var other = Of(OtherSection);
            if (other.Count > 0 && !_folders.ContainsKey(OtherSection))
            {
                result.Add(new TemplateSection(OtherSection, string.Empty, other));
            }

            return result;
        }
    }

    /// <summary>Ошибки чтения файлов (файл пропускается, остальные загружаются).</summary>
    public IReadOnlyList<string> Errors => _errors;

    public static TemplateLibrary Load(params string[] roots)
    {
        var library = new TemplateLibrary();
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(root, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                library.Add(File.ReadAllText(file), file, OtherSection);
            }

            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var section = library.AddSection(Path.GetFileName(dir));
                foreach (var file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    library.Add(File.ReadAllText(file), file, section);
                }
            }
        }

        return library;
    }

    /// <summary>Имя раздела по имени папки: без номера в начале.</summary>
    public static string SectionName(string folder)
    {
        var name = OrderPrefix.Replace(folder.Trim(), string.Empty).Trim();
        return name.Length == 0 ? folder.Trim() : name;
    }

    public RoadTemplate? Find(string id) => _items.TryGetValue(id, out var v) ? v.Template : null;

    public string? SourceOf(string id) => _items.TryGetValue(id, out var v) ? v.Source : null;

    /// <summary>Раздел шаблона (имя без номера).</summary>
    public string? SectionOf(string id) => _items.TryGetValue(id, out var v) ? v.Section : null;

    /// <summary>Шаблон из раздела «Проезды».</summary>
    public bool IsPassage(string id) => string.Equals(SectionOf(id), PassageSection, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Добавить раздел-папку (если его ещё нет); возвращает имя раздела.</summary>
    public string AddSection(string folder)
    {
        var name = SectionName(folder);
        if (!_folders.TryGetValue(name, out var existing) || string.CompareOrdinal(folder, existing) < 0)
        {
            _folders[name] = folder;
        }

        return name;
    }

    /// <summary>Добавить шаблон из текста JSON в раздел; ошибки собираются в <see cref="Errors"/>.</summary>
    public void Add(string json, string source, string section = OtherSection)
    {
        try
        {
            var template = Parse(json);
            var problems = template.Validate();
            if (problems.Count > 0)
            {
                _errors.Add($"{source}: {string.Join(" ", problems)}");
                return;
            }

            _items[template.Id] = new Item(template, source, section);
        }
        catch (JsonException ex)
        {
            _errors.Add($"{source}: {ex.Message}");
        }
    }

    public static RoadTemplate Parse(string json) =>
        ModelJson.ReadTemplate(JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Шаблон: ожидается объект."));

    public static string ToJson(RoadTemplate template) => ModelJson.Write(template).ToJson() + "\n";

    /// <summary>Id шаблона из имени: буквы и цифры, остальное — «_».</summary>
    public static string IdFromName(string name)
    {
        var chars = name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var id = Regex.Replace(new string(chars), "_+", "_").Trim('_');
        return id.Length == 0 ? "template" : id;
    }

    private IReadOnlyList<RoadTemplate> Of(string section) =>
        _items.Values.Where(i => i.Section == section).Select(i => i.Template).OrderBy(t => t.Name, StringComparer.CurrentCulture).ToList();

    private sealed record Item(RoadTemplate Template, string Source, string Section);
}
