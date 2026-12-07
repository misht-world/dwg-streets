using System.Reflection;

namespace SimpleRoad.Acad;

/// <summary>Сведения о сборке плагина для сообщений пользователю.</summary>
internal static class PluginInfo
{
    /// <summary>Версия из Directory.Build.props (например, 0.2.0-beta.1), без хеша коммита.</summary>
    public static string Version { get; } =
        (typeof(PluginInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? typeof(PluginInfo).Assembly.GetName().Version?.ToString()
         ?? "?").Split('+')[0];

    /// <summary>Предварительная версия (бета).</summary>
    public static bool IsPreview => Version.Contains("-");

#if NET8_0_OR_GREATER
    public const string Runtime = "net8";
#else
    public const string Runtime = "net48";
#endif
}
