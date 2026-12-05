using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Serialization;

/// <summary>
/// Библиотека шаблонов поперечника: по файлу *.json на шаблон.
/// Папки читаются по порядку, шаблон с тем же id из более поздней папки заменяет прежний
/// (поставляемые шаблоны → пользовательские в %APPDATA%\DwgStreets\templates).
/// </summary>
public sealed class TemplateLibrary
{
    private readonly Dictionary<string, (RoadTemplate Template, string Source)> _items = new(StringComparer.Ordinal);
    private readonly List<string> _errors = new();

    public IReadOnlyList<RoadTemplate> Templates =>
        _items.Values.Select(v => v.Template).OrderBy(t => t.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>Ошибки чтения файлов (файл пропускается, остальные загружаются).</summary>
    public IReadOnlyList<string> Errors => _errors;

    public static TemplateLibrary Load(params string[] directories)
    {
        var library = new TemplateLibrary();
        foreach (var dir in directories.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                library.Add(File.ReadAllText(file), file);
            }
        }

        return library;
    }

    public RoadTemplate? Find(string id) => _items.TryGetValue(id, out var v) ? v.Template : null;

    public string? SourceOf(string id) => _items.TryGetValue(id, out var v) ? v.Source : null;

    /// <summary>Добавить шаблон из текста JSON; ошибки собираются в <see cref="Errors"/>.</summary>
    public void Add(string json, string source)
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

            _items[template.Id] = (template, source);
        }
        catch (JsonException ex)
        {
            _errors.Add($"{source}: {ex.Message}");
        }
    }

    public static RoadTemplate Parse(string json) =>
        ModelJson.ReadTemplate(JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Шаблон: ожидается объект."));

    public static string ToJson(RoadTemplate template) => ModelJson.Write(template).ToJson() + "\n";
}
