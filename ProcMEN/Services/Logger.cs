using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace ProcMEN.Services;

/// <summary>
/// Простой файловый логгер.
///
/// Пишет в %LocalAppData%\ProcMEN\procmen.log.
/// Ротация: при размере >5 МБ файл переименовывается в procmen.log.old
/// (одна копия, старая удаляется).
///
/// Thread-safe: один lock на запись.
///
/// У каждого вызова логируются имя файла и номер строки вызывающего кода
/// (через CallerFilePath/CallerLineNumber). Исключения пишутся с полным
/// стектрейсом (ex.ToString() включает InnerException и номера строк из
/// portable PDB, если он рядом с .dll).
/// </summary>
public static class Logger
{
    private static readonly object _lock = new();
    private const long MaxBytes = 5 * 1024 * 1024;

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProcMEN",
        "procmen.log");

    public static string LogDir => Path.GetDirectoryName(LogPath)!;

    public static void Info(string msg,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "")
        => Write("INFO ", msg, null, file, line, member);

    public static void Warn(string msg,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "")
        => Write("WARN ", msg, null, file, line, member);

    public static void Error(string msg, Exception? ex = null,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "")
        => Write("ERROR", msg, ex, file, line, member);

    public static void Fatal(string msg, Exception? ex = null,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "")
        => Write("FATAL", msg, ex, file, line, member);

    private static void Write(string level, string msg, Exception? ex, string file, int line, string member)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(LogDir);
                Rotate();

                var sb = new StringBuilder(256);
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] ");
                sb.Append('[').Append(level).Append("] ");
                sb.Append('[').Append("T#").Append(Thread.CurrentThread.ManagedThreadId.ToString("00")).Append("] ");
                if (!string.IsNullOrEmpty(file))
                {
                    sb.Append(Path.GetFileName(file)).Append(':').Append(line);
                    if (!string.IsNullOrEmpty(member)) sb.Append(" (").Append(member).Append(')');
                    sb.Append("  ");
                }
                sb.Append(msg);
                sb.AppendLine();
                if (ex is not null)
                {
                    sb.Append("    ├─ ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).AppendLine();
                    // ex.ToString() включает полный стектрейс, inner exceptions, имена файлов и номера строк
                    foreach (var l in ex.ToString().Split('\n'))
                        sb.Append("    │  ").Append(l.TrimEnd('\r')).AppendLine();
                    sb.AppendLine("    └─ конец трейса");
                }
                File.AppendAllText(LogPath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch { /* логгер не должен ронять приложение */ }
    }

    private static void Rotate()
    {
        try
        {
            var fi = new FileInfo(LogPath);
            if (!fi.Exists || fi.Length < MaxBytes) return;
            var old = LogPath + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(LogPath, old);
        }
        catch { }
    }

    public static void MarkSessionStart(string version)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var banner =
                "====================================================================\r\n" +
                $"  ProcMEN запущен  {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n" +
                $"  Версия: {version}   PID: {Environment.ProcessId}\r\n" +
                $"  OS: {Environment.OSVersion.VersionString}   ядер: {Environment.ProcessorCount}\r\n" +
                $"  Admin: {IsAdmin()}\r\n" +
                "====================================================================\r\n";
            File.AppendAllText(LogPath, banner, Encoding.UTF8);
        }
        catch { }
    }

    private static bool IsAdmin()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}
