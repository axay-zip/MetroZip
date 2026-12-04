using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using MetroZip.Core.Models;
using Microsoft.Win32;

namespace MetroZip.Core.Services;

public enum ShellAction
{
    None,
    OpenArchive,
    ExtractHere,
    ExtractSmart,
    ExtractDialog,
    TestArchive,
    CompressZip,
    Compress7z,
    CompressIso,
    CreateDialog,
    RegisterContextMenu,
    UnregisterContextMenu
}

public sealed class CommandLineOptions
{
    public ShellAction Action { get; set; } = ShellAction.None;
    public List<string> TargetPaths { get; set; } = [];

    public static CommandLineOptions Parse(string[] args)
    {
        var opts = new CommandLineOptions();
        if (args is null || args.Length == 0) return opts;

        foreach (string raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string arg = raw.Trim();

            switch (arg.ToLowerInvariant())
            {
                case "--open":
                    opts.Action = ShellAction.OpenArchive;
                    break;
                case "--extract-here":
                    opts.Action = ShellAction.ExtractHere;
                    break;
                case "--extract-smart":
                    opts.Action = ShellAction.ExtractSmart;
                    break;
                case "--extract-dialog":
                    opts.Action = ShellAction.ExtractDialog;
                    break;
                case "--test":
                    opts.Action = ShellAction.TestArchive;
                    break;
                case "--compress-zip":
                    opts.Action = ShellAction.CompressZip;
                    break;
                case "--compress-7z":
                    opts.Action = ShellAction.Compress7z;
                    break;
                case "--compress-iso":
                    opts.Action = ShellAction.CompressIso;
                    break;
                case "--create-dialog":
                    opts.Action = ShellAction.CreateDialog;
                    break;
                case "--register-context-menu":
                    opts.Action = ShellAction.RegisterContextMenu;
                    break;
                case "--unregister-context-menu":
                    opts.Action = ShellAction.UnregisterContextMenu;
                    break;
                default:
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        opts.TargetPaths.Add(arg.Trim('"'));
                    }
                    break;
            }
        }

        if (opts.Action == ShellAction.None && opts.TargetPaths.Count > 0)
        {
            if (opts.TargetPaths.Count == 1 &&
                File.Exists(opts.TargetPaths[0]) &&
                ArchiveFormatCatalog.IsArchiveFile(opts.TargetPaths[0]))
            {
                opts.Action = ShellAction.OpenArchive;
            }
            else
            {
                opts.Action = ShellAction.CreateDialog;
            }
        }

        return opts;
    }
}

public static class ContextMenuService
{
    private const string FileShellKey = @"Software\Classes\*\shell\MetroZip";
    private const string DirShellKey = @"Software\Classes\Directory\shell\MetroZip";
    private const string BgShellKey = @"Software\Classes\Directory\Background\shell\MetroZip";
    private const string ProgIdPrefix = "MetroZip.Archive";

    public static bool IsRegistered()
    {
        var (user, machine) = GetRegistrationScope();
        return user || machine;
    }

    public static (bool CurrentUser, bool AllUsers) GetRegistrationScope()
    {
        bool user = false;
        bool machine = false;

        using (var uFile = Registry.CurrentUser.OpenSubKey(FileShellKey))
        using (var uDir = Registry.CurrentUser.OpenSubKey(DirShellKey))
        {
            user = uFile is not null && uDir is not null;
        }

        try
        {
            using var mFile = Registry.LocalMachine.OpenSubKey(FileShellKey);
            using var mDir = Registry.LocalMachine.OpenSubKey(DirShellKey);
            machine = mFile is not null && mDir is not null;
        }
        catch
        {
            machine = false;
        }

        return (user, machine);
    }

    public static string? GetRegisteredExecutablePath()
    {
        using var cmdKey = Registry.CurrentUser.OpenSubKey($@"{FileShellKey}\shell\01_Open\command")
                           ?? Registry.LocalMachine.OpenSubKey($@"{FileShellKey}\shell\01_Open\command");
        return cmdKey?.GetValue(null) as string;
    }

    public static void Register(string executablePath, bool allUsers = false)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("Executable path cannot be empty.", nameof(executablePath));

        RegistryKey root = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        string exe = Path.GetFullPath(executablePath);
        string icon = $"\"{exe}\",0";

        // 1. All Files cascading menu: Software\Classes\*\shell\MetroZip
        RegisterCascadingMenu(root, FileShellKey, "MetroZip", icon,
        [
            ("01_Open", "Open in MetroZip", $"\"{exe}\" --open \"%1\""),
            ("02_ExtractHere", "Extract Here", $"\"{exe}\" --extract-here \"%1\""),
            ("03_ExtractSmart", "Extract to Folder (Smart)", $"\"{exe}\" --extract-smart \"%1\""),
            ("04_ExtractDialog", "Extract Files...", $"\"{exe}\" --extract-dialog \"%1\""),
            ("05_TestArchive", "Test Archive Integrity", $"\"{exe}\" --test \"%1\""),
            ("06_CompressZip", "Compress to .zip", $"\"{exe}\" --compress-zip \"%1\""),
            ("07_Compress7z", "Compress to .7z", $"\"{exe}\" --compress-7z \"%1\""),
            ("08_CompressIso", "Compress to .iso", $"\"{exe}\" --compress-iso \"%1\""),
            ("09_AddToArchive", "Add to Archive...", $"\"{exe}\" --create-dialog \"%1\"")
        ]);

        // 2. Directory cascading menu: Software\Classes\Directory\shell\MetroZip
        RegisterCascadingMenu(root, DirShellKey, "MetroZip", icon,
        [
            ("01_AddToArchive", "Add to Archive...", $"\"{exe}\" --create-dialog \"%1\""),
            ("02_CompressZip", "Compress Folder to .zip", $"\"{exe}\" --compress-zip \"%1\""),
            ("03_Compress7z", "Compress Folder to .7z", $"\"{exe}\" --compress-7z \"%1\""),
            ("04_CompressIso", "Compress Folder to .iso", $"\"{exe}\" --compress-iso \"%1\"")
        ]);

        // 3. Directory Background menu: Software\Classes\Directory\Background\shell\MetroZip
        using var bgKey = root.CreateSubKey(BgShellKey, writable: true);
        bgKey.SetValue("MUIVerb", "Open MetroZip Here", RegistryValueKind.String);
        bgKey.SetValue("Icon", icon, RegistryValueKind.String);
        using var cmdKey = bgKey.CreateSubKey("command", writable: true);
        cmdKey.SetValue(null, $"\"{exe}\" --create-dialog \"%V\"", RegistryValueKind.String);
    }

    public static void Unregister(bool allUsers = false)
    {
        RegistryKey root = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        root.DeleteSubKeyTree(FileShellKey, throwOnMissingSubKey: false);
        root.DeleteSubKeyTree(DirShellKey, throwOnMissingSubKey: false);
        root.DeleteSubKeyTree(BgShellKey, throwOnMissingSubKey: false);
    }

    public static void UnregisterAllPossible(bool canWriteLocalMachine)
    {
        Unregister(allUsers: false);
        if (canWriteLocalMachine)
        {
            try { Unregister(allUsers: true); } catch { /* ignore */ }
        }
    }

    public static bool IsSendToRegistered()
    {
        return File.Exists(GetSendToShortcutPath());
    }

    public static void RegisterSendTo(string executablePath)
    {
        string shortcutPath = GetSendToShortcutPath();
        string? dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        CreateShortcut(shortcutPath, Path.GetFullPath(executablePath), "Add to Archive or Open in MetroZip");
    }

    public static void UnregisterSendTo()
    {
        string shortcutPath = GetSendToShortcutPath();
        if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
    }

    public static void RegisterFileAssociations(string executablePath, IEnumerable<string> extensions, bool allUsers = false)
    {
        RegistryKey root = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        string exe = Path.GetFullPath(executablePath);

        using (var progIdKey = root.CreateSubKey($@"Software\Classes\{ProgIdPrefix}", writable: true))
        {
            progIdKey.SetValue(null, "MetroZip Archive", RegistryValueKind.String);
            using var iconKey = progIdKey.CreateSubKey("DefaultIcon", writable: true);
            iconKey.SetValue(null, $"\"{exe}\",0", RegistryValueKind.String);
            using var cmdKey = progIdKey.CreateSubKey(@"shell\open\command", writable: true);
            cmdKey.SetValue(null, $"\"{exe}\" --open \"%1\"", RegistryValueKind.String);
        }

        foreach (string rawExt in extensions)
        {
            string ext = rawExt.StartsWith('.') ? rawExt.ToLowerInvariant() : "." + rawExt.ToLowerInvariant();
            using var extKey = root.CreateSubKey($@"Software\Classes\{ext}", writable: true);
            extKey.SetValue(null, ProgIdPrefix, RegistryValueKind.String);
        }

        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    public static void UnregisterFileAssociations(IEnumerable<string> extensions, bool allUsers = false)
    {
        RegistryKey root = allUsers ? Registry.LocalMachine : Registry.CurrentUser;
        foreach (string rawExt in extensions)
        {
            string ext = rawExt.StartsWith('.') ? rawExt.ToLowerInvariant() : "." + rawExt.ToLowerInvariant();
            try
            {
                using var extKey = root.OpenSubKey($@"Software\Classes\{ext}", writable: true);
                if (extKey is not null && string.Equals(extKey.GetValue(null) as string, ProgIdPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    extKey.DeleteValue(string.Empty, throwOnMissingValue: false);
                }
            }
            catch { /* ignore */ }
        }
        root.DeleteSubKeyTree($@"Software\Classes\{ProgIdPrefix}", throwOnMissingSubKey: false);
        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    private static string GetSendToShortcutPath()
    {
        string sendToDir = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        return Path.Combine(sendToDir, "MetroZip.lnk");
    }

    private static void RegisterCascadingMenu(
        RegistryKey root,
        string rootKeyPath,
        string title,
        string icon,
        IEnumerable<(string Verb, string Label, string Command)> items)
    {
        root.DeleteSubKeyTree(rootKeyPath, throwOnMissingSubKey: false);

        using var rootKey = root.CreateSubKey(rootKeyPath, writable: true);
        rootKey.SetValue("MUIVerb", title, RegistryValueKind.String);
        rootKey.SetValue("Icon", icon, RegistryValueKind.String);
        rootKey.SetValue("SubCommands", string.Empty, RegistryValueKind.String);

        using var shellKey = rootKey.CreateSubKey("shell", writable: true);
        foreach (var (verb, label, command) in items)
        {
            using var itemKey = shellKey.CreateSubKey(verb, writable: true);
            itemKey.SetValue("MUIVerb", label, RegistryValueKind.String);
            itemKey.SetValue("Icon", icon, RegistryValueKind.String);
            using var cmdKey = itemKey.CreateSubKey("command", writable: true);
            cmdKey.SetValue(null, command, RegistryValueKind.String);
        }
    }

    public static void CreateShortcut(string shortcutPath, string targetExe, string description, string? arguments = null)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(targetExe);
        link.SetDescription(description);
        link.SetWorkingDirectory(Path.GetDirectoryName(targetExe) ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            link.SetArguments(arguments);
        }
        var file = (IPersistFile)link;
        file.Save(shortcutPath, false);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
