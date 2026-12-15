using SelectionAssistant.Core;

namespace SelectionAssistant.Windows;

/// <summary>This build's version, from &lt;Version&gt; in the project file.</summary>
internal static class AppVersion
{
    internal static Version Current { get; } = UpdateCheck.Normalize(typeof(AppVersion).Assembly.GetName().Version ?? new Version(0, 0));
    internal static string Label => $"v{Current.Major}.{Current.Minor}.{Current.Build}";
}
