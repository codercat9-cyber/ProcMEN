using System;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace ProcMEN.Services;

public static class IconCache
{
    private static readonly ConcurrentDictionary<string, BitmapSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapSource? Get(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var normalized = NormalizePath(path);
        if (normalized is null) return null;

        return _cache.GetOrAdd(normalized, p =>
        {
            try
            {
                if (!File.Exists(p)) return null;
                using var icon = Drawing.Icon.ExtractAssociatedIcon(p);
                if (icon is null) return null;
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        });
    }

    private static string? NormalizePath(string raw)
    {
        raw = raw.Trim();
        if (raw.Length == 0) return null;

        // снимаем кавычки вокруг пути
        if (raw.StartsWith('"'))
        {
            int end = raw.IndexOf('"', 1);
            if (end > 0) raw = raw.Substring(1, end - 1);
        }
        else
        {
            // если без кавычек, берём до первого аргумента, но так, чтобы остался валидный путь
            int firstSpace = raw.IndexOf(' ');
            if (firstSpace > 0 && !File.Exists(raw))
            {
                var candidate = raw.Substring(0, firstSpace);
                if (File.Exists(candidate)) raw = candidate;
            }
        }

        try
        {
            raw = Environment.ExpandEnvironmentVariables(raw);
        }
        catch { }

        return raw;
    }
}
