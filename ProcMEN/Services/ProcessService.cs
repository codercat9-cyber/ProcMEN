using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ProcMEN.Models;

namespace ProcMEN.Services;

public static class ProcessService
{
    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtSuspendProcess(IntPtr hProcess);

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtResumeProcess(IntPtr hProcess);

    public static async Task<List<ProcessItem>> ScanAsync(bool onlyBackground)
    {
        return await Task.Run(() =>
        {
            var list = new List<ProcessItem>();
            var mySession = Environment.ProcessId;

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string name = p.ProcessName;
                    bool hasWindow = p.MainWindowHandle != IntPtr.Zero;
                    if (onlyBackground && hasWindow) { p.Dispose(); continue; }

                    string? exe = null;
                    string? description = null;
                    try { exe = p.MainModule?.FileName; } catch { /* нужен админ или защищённый процесс */ }
                    try { description = p.MainModule?.FileVersionInfo.FileDescription; } catch { }

                    long mem = 0;
                    try { mem = p.PrivateMemorySize64; } catch { }

                    list.Add(new ProcessItem
                    {
                        Pid = p.Id,
                        Name = name,
                        ExePath = exe,
                        Description = string.IsNullOrWhiteSpace(description) ? name : description,
                        HasWindow = hasWindow,
                        MemoryBytes = mem,
                        Icon = IconCache.Get(exe)
                    });
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            list.Sort((a, b) => b.MemoryBytes.CompareTo(a.MemoryBytes));
            return list;
        });
    }

    public static void Kill(ProcessItem item)
    {
        using var p = Process.GetProcessById(item.Pid);
        p.Kill(entireProcessTree: false);
    }

    public static void Suspend(ProcessItem item)
    {
        using var p = Process.GetProcessById(item.Pid);
        int rc = NtSuspendProcess(p.Handle);
        if (rc != 0) throw new InvalidOperationException($"NtSuspendProcess вернул 0x{rc:X8}");
        item.IsSuspended = true;
    }

    public static void Resume(ProcessItem item)
    {
        using var p = Process.GetProcessById(item.Pid);
        int rc = NtResumeProcess(p.Handle);
        if (rc != 0) throw new InvalidOperationException($"NtResumeProcess вернул 0x{rc:X8}");
        item.IsSuspended = false;
    }
}
