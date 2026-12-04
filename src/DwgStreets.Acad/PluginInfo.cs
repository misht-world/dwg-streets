using System.Reflection;

namespace DwgStreets.Acad;

/// <summary>Сведения о сборке плагина для сообщений пользователю.</summary>
internal static class PluginInfo
{
    public static string Version { get; } =
        typeof(PluginInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(PluginInfo).Assembly.GetName().Version?.ToString()
        ?? "?";

#if NET8_0_OR_GREATER
    public const string Runtime = "net8";
#else
    public const string Runtime = "net48";
#endif
}
