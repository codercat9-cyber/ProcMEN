using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ProcMEN.Models;

namespace ProcMEN.Services;

public sealed record ProcessSample(
    int Pid,
    string Name,
    string? ExePath,
    string? Description,
    bool HasWindow,
    long MemoryBytes,
    TimeSpan CpuTime);

public static class ProcessService
{
    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtSuspendProcess(IntPtr hProcess);

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtResumeProcess(IntPtr hProcess);

    public static int ProcessorCount { get; } = Environment.ProcessorCount;

    public static async Task<List<ProcessSample>> SnapshotAsync(bool onlyBackground)
    {
        return await Task.Run(() =>
        {
            var list = new List<ProcessSample>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string name = p.ProcessName;
                    bool hasWindow = p.MainWindowHandle != IntPtr.Zero;
                    if (onlyBackground && hasWindow) { p.Dispose(); continue; }

                    string? exe = null;
                    string? description = null;
                    try { exe = p.MainModule?.FileName; } catch { }
                    try { description = p.MainModule?.FileVersionInfo.FileDescription; } catch { }

                    long mem = 0;
                    try { mem = p.PrivateMemorySize64; } catch { }

                    TimeSpan cpu = TimeSpan.Zero;
                    try { cpu = p.TotalProcessorTime; } catch { }

                    list.Add(new ProcessSample(
                        p.Id, name, exe,
                        string.IsNullOrWhiteSpace(description) ? name : description,
                        hasWindow, mem, cpu));
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            return list;
        });
    }

    /// <summary>Полный скан с нулевым CPU% — используется для первого прохода.</summary>
    public static async Task<List<ProcessItem>> ScanAsync(bool onlyBackground)
    {
        var samples = await SnapshotAsync(onlyBackground);
        var now = DateTime.UtcNow;
        var list = new List<ProcessItem>(samples.Count);
        foreach (var s in samples)
        {
            list.Add(new ProcessItem
            {
                Pid = s.Pid,
                Name = s.Name,
                ExePath = s.ExePath,
                Description = s.Description,
                HasWindow = s.HasWindow,
                MemoryBytes = s.MemoryBytes,
                Icon = IconCache.Get(s.ExePath),
                PrevCpuTime = s.CpuTime,
                PrevSampleTime = now
            });
        }
        list.Sort((a, b) => b.MemoryBytes.CompareTo(a.MemoryBytes));
        return list;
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
