using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace ProcMEN.Services;

/// <summary>
/// Запрет запуска exe через Image File Execution Options (IFEO).
///
/// Как это работает:
///   HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\<exeName.exe>
///       Debugger (REG_SZ) = <путь к stub.exe>
///   При попытке запустить exe с таким именем Windows вместо него запустит Debugger
///   с теми же аргументами. Если Debugger — пустая заглушка, процесс просто не стартует.
///
/// Чтобы отличать НАШИ блокировки от админских настроек Microsoft (они тоже бывают в IFEO
/// для отладки драйверов и системных процессов), мы пишем доп. значение ProcMENBlocked = 1.
/// Удаляем ключ только если этот маркер есть.
///
/// В качестве заглушки используем системный systray.exe (ничего не делает, не показывает окно).
/// Если его нет — fallback на rundll32.exe без аргументов (отвалится с кодом ошибки, но тихо).
/// </summary>
public static class ProcessBlockService
{
    private const string IfeoKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string MarkerName = "ProcMENBlocked";

    public static string StubExe => File.Exists(Path.Combine(Environment.SystemDirectory, "systray.exe"))
        ? Path.Combine(Environment.SystemDirectory, "systray.exe")
        : Path.Combine(Environment.SystemDirectory, "rundll32.exe");

    public static List<string> GetBlocked()
    {
        var list = new List<string>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(IfeoKey);
            if (root is null) return list;
            foreach (var name in root.GetSubKeyNames())
            {
                try
                {
                    using var sub = root.OpenSubKey(name);
                    if (sub is null) continue;
                    var marker = sub.GetValue(MarkerName);
                    if (marker is int m && m == 1) list.Add(name);
                }
                catch { }
            }
        }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    public static bool IsBlocked(string exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return false;
        exeName = Path.GetFileName(exeName);
        try
        {
            using var sub = Registry.LocalMachine.OpenSubKey($"{IfeoKey}\\{exeName}");
            return sub?.GetValue(MarkerName) is int m && m == 1;
        }
        catch { return false; }
    }

    public static void Block(string exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName))
            throw new ArgumentException("Пустое имя exe", nameof(exeName));
        exeName = Path.GetFileName(exeName);
        if (!exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Блокировать можно только .exe", nameof(exeName));

        using var sub = Registry.LocalMachine.CreateSubKey($"{IfeoKey}\\{exeName}", writable: true)
            ?? throw new InvalidOperationException("Не удалось создать ключ IFEO");
        sub.SetValue("Debugger", StubExe, RegistryValueKind.String);
        sub.SetValue(MarkerName, 1, RegistryValueKind.DWord);
    }

    public static void Unblock(string exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return;
        exeName = Path.GetFileName(exeName);
        using var parent = Registry.LocalMachine.OpenSubKey(IfeoKey, writable: true);
        if (parent is null) return;
        using var sub = parent.OpenSubKey(exeName, writable: false);
        if (sub is null) return;
        // снимаем блокировку только если это НАША запись
        if (sub.GetValue(MarkerName) is not int m || m != 1)
            throw new InvalidOperationException(
                $"{exeName} заблокирован не нами (нет маркера ProcMENBlocked). " +
                "Не трогаем — возможно, это настройка Windows или другого софта.");
        parent.DeleteSubKey(exeName, throwOnMissingSubKey: false);
    }
}
