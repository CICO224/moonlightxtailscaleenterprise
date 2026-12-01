using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MoonlightTailscaleEnterprise;

/// <summary>
/// Per-user install / uninstall built into the exe (<c>--install</c>, <c>--uninstall</c>), so no
/// script or execution-policy bypass is needed. Installs to %LOCALAPPDATA%\Programs; no admin rights.
/// </summary>
public static class Installer
{
    public const string DisplayName = "Moonlight x Tailscale Enterprise";
    private const string ExeName = "MoonlightTailscaleEnterprise.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MoonlightTailscaleEnterprise";

    public static string InstallDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MoonlightTailscaleEnterprise");

    private static string[] ShortcutPaths => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), DisplayName + ".lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), DisplayName + ".lnk"),
    };

    /// <summary>Copies the app next to this exe into the install folder, adds shortcuts and an Apps entry, then starts it.</summary>
    public static int Install()
    {
        var source = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var target = InstallDir;
        var exe = Path.Combine(target, ExeName);

        StopRunningCopies();
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".exe" or ".dll" or ".json" or ".pdb")
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            }
        }

        foreach (var lnk in ShortcutPaths) CreateShortcut(lnk, exe, target);
        RegisterUninstall(exe);
        if (AutoStart.IsEnabled) SetRunValue(exe);

        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = target });
        return 0;
    }

    /// <summary>Removes shortcuts, the startup entry, the Apps entry and the program folder. Settings are kept.</summary>
    public static int Uninstall()
    {
        StopRunningCopies();
        foreach (var lnk in ShortcutPaths) { try { File.Delete(lnk); } catch { } }
        try { AutoStart.Set(false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }

        // The running exe can't delete its own folder: let a short-lived cmd do it after we exit.
        if (Directory.Exists(InstallDir))
        {
            // cmd.exe has its own quoting rules, so this one line is built by hand. InstallDir is a fixed
            // known-folder path (no user input).
            Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"{InstallDir}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        return 0;
    }

    private static void StopRunningCopies()
    {
        var me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)).Where(p => p.Id != me))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
            p.Dispose();
        }
        Thread.Sleep(300);
    }

    private static void SetRunValue(string exe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        k.SetValue("MoonlightTailscaleEnterprise", $"\"{exe}\" --tray");
    }

    private static void RegisterUninstall(string exe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", DisplayName);
        k.SetValue("DisplayIcon", exe + ",0");
        k.SetValue("Publisher", "MoonlightxTailscaleEnterprise");
        k.SetValue("DisplayVersion", typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        k.SetValue("InstallLocation", InstallDir);
        k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    // ---- .lnk creation through the shell's IShellLink COM object (no scripting host needed)

    private static void CreateShortcut(string lnkPath, string target, string workDir)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(workDir);
        link.SetIconLocation(target, 0);
        link.SetDescription("Wake your PC and stream with Moonlight over Tailscale");
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
        ((IPersistFile)link).Save(lnkPath, true);
        Marshal.FinalReleaseComObject(link);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
