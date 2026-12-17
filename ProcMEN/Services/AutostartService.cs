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
    private const string SavedOnceKey = @"Software\ProcMEN\DisabledRunOnce";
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
            ReadRegistry(list, Registry.CurrentUser, SavedOnceKey, AutostartSource.RegistryHkcuRunOnce,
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
            AppServices.AppendTo(list);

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

                var enabled = subKey != SavedOnceKey && (approved is null || !approved.TryGetValue(name, out var en) || en);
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
                    Icon = IconCache.Get(exe),
                    Status = name.Equals("LogMeIn Hamachi Ui", StringComparison.OrdinalIgnoreCase)
                        ? "Только окно · VPN отдельно" : ""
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
                    dict[name] = (bytes[0] & 1) == 0;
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
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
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
                        for (int i = 1; i <= actions.Count; i++)
                        {
                            dynamic a = actions[i];
                            if ((int)a.Type != 0) continue;
                            exe = TryExtractExe((string)a.Path);
                            if (exe is not null) break;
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
                        Icon = IconCache.Get(exe) ?? IconCache.Get(Path.Combine(Environment.SystemDirectory, "taskschd.dll"))
                            ?? IconCache.Get(Environment.ProcessPath)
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

    internal static string? TryExtractExe(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            if (end > 0) return Environment.ExpandEnvironmentVariables(command.Substring(1, end - 1));
        }
        command = Environment.ExpandEnvironmentVariables(command);
        int endExe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        string candidate = endExe >= 0 ? command[..(endExe + 4)] : command.Split(' ', 2)[0];
        if (Path.GetFileName(candidate) == candidate)
        {
            var systemPath = Path.Combine(Environment.SystemDirectory, candidate);
            if (File.Exists(systemPath)) return systemPath;
            if (File.Exists(systemPath + ".exe")) return systemPath + ".exe";
        }
        return candidate;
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
    /// Выполняется в рабочем потоке. Модель обновляет UI после проверки записи.
    /// </summary>
    public static void SetEnabled(AutostartItem item, bool enable)
    {
        switch (item.Source)
        {
            case AutostartSource.AppService:
                AppServices.SetEnabled(item, enable);
                break;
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
                MoveOnce(item, enable);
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
            default: throw new InvalidOperationException("Неизвестный источник автозапуска");
        }
    }

    private static void SetApproved(RegistryKey root, string subKey, string valueName, bool enable)
    {
        using var key = root.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Не удалось открыть ключ {subKey}");
        var bytes = new byte[12];
        bytes[0] = enable ? (byte)0x02 : (byte)0x03;
        if (!enable) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        key.SetValue(valueName, bytes, RegistryValueKind.Binary);
        if (key.GetValue(valueName) is not byte[] saved || !saved.SequenceEqual(bytes))
            throw new IOException("Запись автозагрузки не подтверждена");
    }

    private static void MoveOnce(AutostartItem item, bool enable)
    {
        using var source = Registry.CurrentUser.OpenSubKey(enable ? SavedOnceKey : RunOnceKey, writable: true)
            ?? throw new IOException("RunOnce изменился. Обнови список.");
        using var destination = Registry.CurrentUser.CreateSubKey(enable ? RunOnceKey : SavedOnceKey, writable: true);
        string name = item.Name;
        const RegistryValueOptions raw = RegistryValueOptions.DoNotExpandEnvironmentNames;
        if (source.GetValue(name, null, raw) is not string command || !Equals(source.GetValue(name), item.Command))
            throw new IOException("Команда RunOnce изменилась. Обнови список.");
        if (destination.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new IOException("Уже есть одноимённая запись RunOnce. Перезапись отменена.");
        var kind = source.GetValueKind(name);
        destination.SetValue(name, command, kind);
        if (!Equals(destination.GetValue(name, null, raw), command) || destination.GetValueKind(name) != kind ||
            !Equals(source.GetValue(name, null, raw), command))
            throw new IOException("Не удалось проверить перенос RunOnce. Исходная запись сохранена.");
        source.DeleteValue(name, throwOnMissingValue: true);
    }

    private static void SetTaskEnabled(string? taskPath, bool enable)
    {
        if (string.IsNullOrWhiteSpace(taskPath)) throw new InvalidOperationException("Нет пути к задаче");
        dynamic? svc = null;
        try
        {
            Type? t = Type.GetTypeFromProgID("Schedule.Service");
            if (t is null) throw new InvalidOperationException("Планировщик недоступен");
            svc = Activator.CreateInstance(t);
            if (svc is null) throw new InvalidOperationException("Не удалось подключиться к планировщику");
            svc.Connect();

            string folder = "\\";
            string name = taskPath.TrimStart('\\');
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
            if ((bool)f.GetTask(name).Enabled != enable)
                throw new IOException("Планировщик не подтвердил изменение");
        }
        finally
        {
            if (svc is not null) { try { Marshal.FinalReleaseComObject(svc); } catch { } }
        }
    }
}
