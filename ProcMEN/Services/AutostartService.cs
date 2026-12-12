using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using ProcMEN.Models;

namespace ProcMEN.Services;

public static class AutostartService
{
    // ПУТИ В РЕЕСТРЕ
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunWow6432Key = @"Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Run";

    private const string ApprovedRunHkcu = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRunHklm = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRunHklm32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedStartupFolderHkcu = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
    private const string ApprovedStartupFolderHklm = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public static async Task<List<AutostartItem>> ScanAsync()
    {
        return await Task.Run(() =>
        {
            var list = new List<AutostartItem>();

            ReadRegistry(list, Registry.CurrentUser, RunKey, AutostartSource.RegistryHkcuRun,
                "Реестр · HKCU · Run", ApprovedRunHkcu, Registry.CurrentUser);
            ReadRegistry(list, Registry.CurrentUser, RunOnceKey, AutostartSource.RegistryHkcuRunOnce,
                "Реестр · HKCU · RunOnce", null, null);
            ReadRegistry(list, Registry.LocalMachine, RunKey, AutostartSource.RegistryHklmRun,
                "Реестр · HKLM · Run", ApprovedRunHklm, Registry.LocalMachine);
            ReadRegistry(list, Registry.LocalMachine, RunWow6432Key, AutostartSource.RegistryHklmRunWow6432,
                "Реестр · HKLM · Wow6432 · Run", ApprovedRunHklm32, Registry.LocalMachine);

            ReadStartupFolder(list, AutostartSource.StartupFolderUser,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                "Папка · Пользователь", Registry.CurrentUser);
            ReadStartupFolder(list, AutostartSource.StartupFolderCommon,
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                "Папка · Все пользователи", Registry.LocalMachine);

            ReadScheduledTasks(list);

            return list;
        });
    }

    private static void ReadRegistry(
        List<AutostartItem> list,
        RegistryKey root,
        string subKey,
        AutostartSource source,
        string description,
        string? approvedSubKey,
        RegistryKey? approvedRoot)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            if (key is null) return;

            Dictionary<string, bool>? approved = null;
            if (approvedSubKey is not null && approvedRoot is not null)
                approved = ReadApproved(approvedRoot, approvedSubKey);

            foreach (var name in key.GetValueNames())
            {
                var value = key.GetValue(name)?.ToString();
                if (string.IsNullOrWhiteSpace(value)) continue;

                var enabled = approved is null ? true : (approved.TryGetValue(name, out var en) ? en : true);
                var exe = TryExtractExe(value);

                list.Add(new AutostartItem
                {
                    Name = name,
                    Command = value,
                    ExePath = exe,
                    Source = source,
                    SourceDescription = description,
                    LocationKey = subKey,
                    IsEnabled = enabled,
                    Icon = IconCache.Get(exe)
                });
            }
        }
        catch { /* ветка реестра недоступна — тихо пропускаем */ }
    }

    private static Dictionary<string, bool> ReadApproved(RegistryKey root, string subKey)
    {
        var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = root.OpenSubKey(subKey);
            if (key is null) return dict;
            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name) is byte[] bytes && bytes.Length >= 1)
                    dict[name] = bytes[0] == 0x02; // 02 = включено, 03 = отключено
            }
        }
        catch { }
        return dict;
    }

    private static void ReadStartupFolder(
        List<AutostartItem> list,
        AutostartSource source,
        string folder,
        string description,
        RegistryKey approvedRoot)
    {
        try
        {
            if (!Directory.Exists(folder)) return;

            var approved = ReadApproved(approvedRoot, ApprovedStartupFolderHkcu);

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                var exe = ResolveShortcut(file) ?? file;
                var enabled = approved.TryGetValue(name, out var en) ? en : true;

                list.Add(new AutostartItem
                {
                    Name = Path.GetFileNameWithoutExtension(name),
                    Command = file,
                    ExePath = exe,
                    Source = source,
                    SourceDescription = description,
                    LocationKey = folder,
                    IsEnabled = enabled,
                    Icon = IconCache.Get(exe)
                });
            }
        }
        catch { }
    }

    private static void ReadScheduledTasks(List<AutostartItem> list)
    {
        dynamic? svc = null;
        try
        {
            Type? t = Type.GetTypeFromProgID("Schedule.Service");
            if (t is null) return;
            svc = Activator.CreateInstance(t);
            if (svc is null) return;
            svc.Connect();
            WalkFolder(svc.GetFolder("\\"), list);
        }
        catch { }
        finally
        {
            if (svc is not null)
            {
                try { Marshal.FinalReleaseComObject(svc); } catch { }
            }
        }
    }

    private static void WalkFolder(dynamic folder, List<AutostartItem> list)
    {
        try
        {
            dynamic tasks = folder.GetTasks(1); // TASK_ENUM_HIDDEN = 1
            foreach (dynamic task in tasks)
            {
                try
                {
                    dynamic def = task.Definition;
                    dynamic triggers = def.Triggers;
                    bool hasLogonOrBoot = false;
                    for (int i = 1; i <= triggers.Count; i++)
                    {
                        dynamic tr = triggers[i];
                        int type = (int)tr.Type;
                        // 9 = TASK_TRIGGER_LOGON, 8 = TASK_TRIGGER_BOOT
                        if (type == 9 || type == 8) { hasLogonOrBoot = true; break; }
                    }
                    if (!hasLogonOrBoot) continue;

                    string name = (string)task.Name;
                    string path = (string)task.Path;
                    bool enabled = (bool)task.Enabled;
                    string? exe = null;
                    try
                    {
                        dynamic actions = def.Actions;
                        if (actions.Count >= 1)
                        {
                            dynamic a = actions[1];
                            // IExecAction.Path (ActionType == 0)
                            try { exe = (string?)a.Path; } catch { }
                        }
                    }
                    catch { }

                    list.Add(new AutostartItem
                    {
                        Name = name,
                        Command = exe ?? path,
                        ExePath = exe,
                        Source = AutostartSource.ScheduledTask,
                        SourceDescription = "Планировщик задач",
                        TaskPath = path,
                        IsEnabled = enabled,
                        Icon = IconCache.Get(exe)
                    });
                }
                catch { }
            }

            dynamic subFolders = folder.GetFolders(0);
            foreach (dynamic sub in subFolders)
                WalkFolder(sub, list);
        }
        catch { }
    }

    private static string? TryExtractExe(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            if (end > 0) return Environment.ExpandEnvironmentVariables(command.Substring(1, end - 1));
        }
        int space = command.IndexOf(' ');
        var candidate = space > 0 ? command.Substring(0, space) : command;
        try { return Environment.ExpandEnvironmentVariables(candidate); } catch { return candidate; }
    }

    private static string? ResolveShortcut(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
        dynamic? shell = null;
        dynamic? shortcut = null;
        try
        {
            Type? t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return null;
            shell = Activator.CreateInstance(t);
            if (shell is null) return null;
            shortcut = shell.CreateShortcut(path);
            string? target = (string?)shortcut.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
        finally
        {
            if (shortcut is not null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
            if (shell is not null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
        }
    }

    /// <summary>
    /// Переключает запись автозагрузки (Run/RunOnce/StartupFolder/Task).
    /// Возвращает true при успехе, выбрасывает UnauthorizedAccessException если нет прав.
    /// </summary>
    public static void SetEnabled(AutostartItem item, bool enable)
    {
        switch (item.Source)
        {
            case AutostartSource.RegistryHkcuRun:
                SetApproved(Registry.CurrentUser, ApprovedRunHkcu, item.Name, enable);
                break;
            case AutostartSource.RegistryHklmRun:
                SetApproved(Registry.LocalMachine, ApprovedRunHklm, item.Name, enable);
                break;
            case AutostartSource.RegistryHklmRunWow6432:
                SetApproved(Registry.LocalMachine, ApprovedRunHklm32, item.Name, enable);
                break;
            case AutostartSource.RegistryHkcuRunOnce:
                // RunOnce запускается однократно и Windows его удаляет. Самый честный способ отключения —
                // удалить значение. Делаем, если enable == false; обратно вернуть уже нечем.
                if (!enable) DeleteValue(Registry.CurrentUser, RunOnceKey, item.Name);
                break;
            case AutostartSource.StartupFolderUser:
                SetApproved(Registry.CurrentUser, ApprovedStartupFolderHkcu, Path.GetFileName(item.Command), enable);
                break;
            case AutostartSource.StartupFolderCommon:
                SetApproved(Registry.LocalMachine, ApprovedStartupFolderHklm, Path.GetFileName(item.Command), enable);
                break;
            case AutostartSource.ScheduledTask:
                SetTaskEnabled(item.TaskPath, enable);
                break;
        }
        item.IsEnabled = enable;
    }

    private static void SetApproved(RegistryKey root, string subKey, string valueName, bool enable)
    {
        using var key = root.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Не удалось открыть ключ {subKey}");
        var bytes = new byte[12];
        bytes[0] = enable ? (byte)0x02 : (byte)0x03;
        // остальные байты — 0, валидная «пустая» отметка времени
        key.SetValue(valueName, bytes, RegistryValueKind.Binary);
    }

    private static void DeleteValue(RegistryKey root, string subKey, string valueName)
    {
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static void SetTaskEnabled(string? taskPath, bool enable)
    {
        if (string.IsNullOrWhiteSpace(taskPath)) return;
        dynamic? svc = null;
        try
        {
            Type? t = Type.GetTypeFromProgID("Schedule.Service");
            if (t is null) return;
            svc = Activator.CreateInstance(t);
            if (svc is null) return;
            svc.Connect();

            string folder = "\\";
            string name = taskPath;
            int slash = taskPath.LastIndexOf('\\');
            if (slash > 0)
            {
                folder = taskPath.Substring(0, slash);
                if (string.IsNullOrEmpty(folder)) folder = "\\";
                name = taskPath.Substring(slash + 1);
            }

            dynamic f = svc.GetFolder(folder);
            dynamic task = f.GetTask(name);
            task.Enabled = enable;
        }
        finally
        {
            if (svc is not null) { try { Marshal.FinalReleaseComObject(svc); } catch { } }
        }
    }
}
