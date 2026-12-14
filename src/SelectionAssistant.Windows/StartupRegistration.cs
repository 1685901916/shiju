using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SelectionAssistant.Windows;

// Start with Windows, per user and without admin rights, through two independent paths Explorer processes at
// sign-in: a shortcut in the Startup folder and a Run-key entry. On this machine Explorer was seen silently
// skipping the Run entry at every sign-in while running all others, so the shortcut is the primary path; when
// both fire, the second copy exits quietly. Both pass --startup so the app comes up in the tray only.
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Shiju";
    private static string Executable => Environment.ProcessPath!;
    private static string Command => $"\"{Executable}\" --startup";
    internal static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "拾句.lnk");

    internal static bool IsEnabled() => File.Exists(Shortcut);

    internal static void Set(bool enabled)
    {
        if (enabled) WriteShortcut(Shortcut, Executable);
        else if (File.Exists(Shortcut)) File.Delete(Shortcut);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, false);
    }

    // The portable exe may be moved; keep enabled entries pointing at the copy that is actually running.
    internal static void Refresh()
    {
        if (!IsEnabled()) return;
        if (!string.Equals(ReadTarget(Shortcut), Executable, StringComparison.OrdinalIgnoreCase)) WriteShortcut(Shortcut, Executable);
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (key?.GetValue(Name) is string current && current != Command) key.SetValue(Name, Command);
    }

    internal static void WriteShortcut(string path, string target)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(target);
            link.SetArguments("--startup");
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetIconLocation(target, 0);
            link.SetDescription("拾句 · 开机后在托盘运行");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
        if (!File.Exists(path)) throw new IOException("启动快捷方式没有写入。");
    }

    internal static string? ReadTarget(string path)
    {
        if (!File.Exists(path)) return null;
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString();
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, int flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, int mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }
}
