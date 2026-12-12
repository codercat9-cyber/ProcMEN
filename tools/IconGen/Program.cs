// IconGen — одноразовая утилита, генерирующая app.ico для ProcMEN.
// Запуск:  dotnet run --project tools/IconGen -- ProcMEN/app.ico
//
// Рисует квадрат с закруглёнными углами (акцент #4FC3F7) и треугольник
// «play» (#101216) в шести размерах 16/32/48/64/128/256, упаковывает
// как PNG внутри ICO формата (Windows Vista+ ICO с PNG-payload).

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

if (args.Length == 0)
{
    Console.Error.WriteLine("usage: IconGen <output.ico>");
    return 1;
}

string outPath = args[0];
var dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

int[] sizes = { 16, 32, 48, 64, 128, 256 };
var pngs = sizes.Select(RenderPng).ToArray();

using (var ico = File.Open(outPath, FileMode.Create, FileAccess.Write))
using (var bw = new BinaryWriter(ico))
{
    // ICONDIR
    bw.Write((ushort)0);              // reserved
    bw.Write((ushort)1);              // type: 1 = icon
    bw.Write((ushort)pngs.Length);    // count

    int offset = 6 + 16 * pngs.Length;
    for (int i = 0; i < pngs.Length; i++)
    {
        int sz = sizes[i];
        bw.Write((byte)(sz == 256 ? 0 : sz)); // width (0 = 256)
        bw.Write((byte)(sz == 256 ? 0 : sz)); // height
        bw.Write((byte)0);                     // color count (0 = no palette)
        bw.Write((byte)0);                     // reserved
        bw.Write((ushort)1);                   // color planes
        bw.Write((ushort)32);                  // bits per pixel
        bw.Write((uint)pngs[i].Length);        // bytes in resource
        bw.Write((uint)offset);                // offset to image data
        offset += pngs[i].Length;
    }
    foreach (var png in pngs) bw.Write(png);
}

Console.WriteLine($"Wrote {outPath} ({pngs.Sum(p => p.Length) / 1024.0:0.0} KB, {pngs.Length} sizes)");
return 0;

static byte[] RenderPng(int size)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // Фон: закруглённый квадрат акцентного цвета
        int r = Math.Max(1, size / 5);
        using (var path = RoundedRect(0, 0, size - 1, size - 1, r))
        using (var brush = new SolidBrush(Color.FromArgb(0xFF, 0x4F, 0xC3, 0xF7)))
            g.FillPath(brush, path);

        // Треугольник «play»
        float cx = size / 2f;
        float cy = size / 2f;
        float tri = size * 0.28f;
        var pts = new[]
        {
            new PointF(cx - tri * 0.55f, cy - tri),
            new PointF(cx + tri,         cy),
            new PointF(cx - tri * 0.55f, cy + tri)
        };
        using (var brush = new SolidBrush(Color.FromArgb(0xFF, 0x10, 0x12, 0x16)))
            g.FillPolygon(brush, pts);
    }

    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}

static GraphicsPath RoundedRect(int x, int y, int w, int h, int r)
{
    r = Math.Min(r, Math.Min(w, h) / 2);
    int d = r * 2;
    var path = new GraphicsPath();
    path.AddArc(x,             y,             d, d, 180, 90);
    path.AddArc(x + w - d,     y,             d, d, 270, 90);
    path.AddArc(x + w - d,     y + h - d,     d, d,   0, 90);
    path.AddArc(x,             y + h - d,     d, d,  90, 90);
    path.CloseFigure();
    return path;
}
