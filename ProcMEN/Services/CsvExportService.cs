using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text;
using ProcMEN.Models;

namespace ProcMEN.Services;

/// <summary>
/// Экспорт списков в CSV для Excel.
///
/// Разделитель: ; (точка с запятой). В русской локали Excel десятичный
/// разделитель — запятая, поэтому запятая не годится как разделитель
/// полей — Excel склеит числа обратно в одну колонку.
///
/// Кодировка: UTF-8 с BOM. Без BOM Excel на Windows угадывает кодировку
/// неверно и показывает кракозябры вместо кириллицы.
///
/// Экранирование: поле с ;, ", \r или \n — в двойные кавычки, " внутри
/// поля удваивается ("). Как в RFC 4180.
/// </summary>
public static class CsvExportService
{
    public static void ExportAutostartJson(string path, IEnumerable<AutostartItem> items)
    {
        var rows = items.Select(a => new
        {
            a.Name, a.SourceDescription, a.Command, a.ExePath, a.IsEnabled, a.LocationKey, a.TaskPath, a.Status
        });
        File.WriteAllText(path, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void ExportAutostart(string path, IEnumerable<AutostartItem> items)
    {
        var sb = new StringBuilder();
        WriteRow(sb, "Имя", "Источник", "Команда / путь", "Путь к exe", "Включено", "Ключ реестра", "Задача");
        foreach (var a in items)
            WriteRow(sb,
                a.Name,
                a.SourceDescription,
                a.Command,
                a.ExePath ?? "",
                a.IsEnabled ? "да" : "нет",
                a.LocationKey ?? "",
                a.TaskPath ?? "");
        Save(path, sb.ToString());
    }

    public static void ExportProcesses(string path, IEnumerable<ProcessItem> items)
    {
        var sb = new StringBuilder();
        WriteRow(sb, "PID", "Имя", "Описание", "Путь к exe", "Память, байт", "CPU, %", "Окно", "Состояние");
        foreach (var p in items)
            WriteRow(sb,
                p.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                p.Name,
                p.Description ?? "",
                p.ExePath ?? "",
                p.MemoryBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                p.CpuPercent.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                p.HasWindow ? "да" : "нет",
                p.IsSuspended ? "пауза" : "активен");
        Save(path, sb.ToString());
    }

    public static void ExportBlocked(string path, IEnumerable<BlockedItem> items)
    {
        var sb = new StringBuilder();
        WriteRow(sb, "Имя exe", "Известный путь");
        foreach (var b in items)
            WriteRow(sb, b.ExeName, b.KnownPath ?? "");
        Save(path, sb.ToString());
    }

    private static void WriteRow(StringBuilder sb, params string[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0) sb.Append(';');
            sb.Append(Escape(fields[i]));
        }
        sb.Append("\r\n"); // RFC 4180 использует CRLF
    }

    private static string Escape(string? field)
    {
        if (string.IsNullOrEmpty(field)) return "";
        bool needQuote = field.IndexOfAny(new[] { ';', '"', '\r', '\n' }) >= 0;
        if (!needQuote) return field;
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    private static void Save(string path, string content)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // UTF-8 с BOM для Excel
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}
