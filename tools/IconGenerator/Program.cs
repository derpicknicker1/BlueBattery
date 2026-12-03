using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// App-Icon für BlueBattery: blaue Kachel, weiße stehende Batterie, Bluetooth-Zeichen in Blau.
// Alle Maße sind Anteile der Kantenlänge, damit jede Größe gleich aussieht.

string repoRoot = FindRepoRoot();
string icoPath = Path.Combine(repoRoot, "src", "BlueBattery", "Assets", "BlueBattery.ico");
string pngPath = Path.Combine(repoRoot, "assets", "icon-256.png");

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
var pngs = sizes.Select(s => (Size: s, Data: RenderPng(s))).ToList();

Directory.CreateDirectory(Path.GetDirectoryName(icoPath)!);
Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
WriteIco(icoPath, pngs);
File.WriteAllBytes(pngPath, pngs.Single(p => p.Size == 256).Data);

Console.WriteLine($"Geschrieben: {icoPath}");
Console.WriteLine($"Geschrieben: {pngPath}");

if (args.Contains("--preview"))
{
    // Vorschau aller Größen nebeneinander, auf hellem und dunklem Grund.
    string previewPath = Path.Combine(repoRoot, "assets", "icon-preview.png");
    int width = sizes.Sum(s => s + 16) + 16;
    using var sheet = new Bitmap(width, 2 * (256 + 32));
    using (var g = Graphics.FromImage(sheet))
    {
        g.Clear(Color.FromArgb(243, 243, 243));
        g.FillRectangle(new SolidBrush(Color.FromArgb(32, 32, 32)), 0, 256 + 32, width, 256 + 32);
        foreach (int row in new[] { 0, 1 })
        {
            int x = 16;
            foreach (var (size, data) in pngs)
            {
                using var bmp = new Bitmap(new MemoryStream(data));
                g.DrawImageUnscaled(bmp, x, row * (256 + 32) + 16 + (256 - size));
                x += size + 16;
            }
        }
    }
    sheet.Save(previewPath, ImageFormat.Png);
    Console.WriteLine($"Vorschau: {previewPath}");
}

static byte[] RenderPng(int size)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        Draw(g, size);
    }
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}

static void Draw(Graphics g, float s)
{
    var blueTop = Color.FromArgb(47, 140, 255);
    var blueBottom = Color.FromArgb(11, 94, 215);
    var runeBlue = Color.FromArgb(21, 110, 230);

    // Kachel
    float inset = s <= 24 ? 0 : s * 0.03f;
    var tile = new RectangleF(inset, inset, s - 2 * inset, s - 2 * inset);
    using (var path = Rounded(tile, s * 0.22f))
    using (var brush = new LinearGradientBrush(tile, blueTop, blueBottom, LinearGradientMode.Vertical))
    {
        g.FillPath(brush, path);
    }

    // Batterie (stehend, Pol oben)
    // In kleinen Größen die Batterie größer zeichnen, damit das Zeichen genug Pixel hat.
    bool small = s <= 24;
    float bodyW = s * (small ? 0.56f : 0.46f);
    float bodyH = s * (small ? 0.68f : 0.60f);
    float bodyX = (s - bodyW) / 2;
    float bodyY = s * (small ? 0.22f : 0.26f);
    var body = new RectangleF(bodyX, bodyY, bodyW, bodyH);

    float nubW = s * (small ? 0.26f : 0.20f);
    float nubH = s * (small ? 0.09f : 0.07f);
    var nub = new RectangleF((s - nubW) / 2, bodyY - nubH + s * 0.01f, nubW, nubH);

    using (var white = new SolidBrush(Color.White))
    {
        using (var nubPath = Rounded(nub, s * 0.025f))
            g.FillPath(white, nubPath);
        using (var bodyPath = Rounded(body, s * 0.08f))
            g.FillPath(white, bodyPath);
    }

    // Bluetooth-Zeichen in der Batterie
    float runeH = bodyH * (small ? 0.70f : 0.62f);
    float half = runeH / 2;
    float w = runeH * 0.26f;
    float cx = s / 2;
    float cy = bodyY + bodyH / 2;
    PointF P(float x, float y) => new(cx + x * w, cy + y * half);

    var points = new[]
    {
        P(-1, -0.5f), P(1, 0.5f), P(0, 1), P(0, -1), P(1, -0.5f), P(-1, 0.5f),
    };

    float stroke = Math.Max(1.2f, s * 0.055f);
    using var pen = new Pen(runeBlue, stroke)
    {
        StartCap = LineCap.Round,
        EndCap = LineCap.Round,
        LineJoin = LineJoin.Round,
    };
    g.DrawLines(pen, points);
}

static GraphicsPath Rounded(RectangleF r, float radius)
{
    float d = radius * 2;
    var path = new GraphicsPath();
    path.AddArc(r.X, r.Y, d, d, 180, 90);
    path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
    path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    path.CloseFigure();
    return path;
}

/// <summary>ICO-Datei mit PNG-Einträgen (von Windows ab Vista unterstützt).</summary>
static void WriteIco(string path, List<(int Size, byte[] Data)> images)
{
    using var fs = File.Create(path);
    using var w = new BinaryWriter(fs);
    w.Write((ushort)0);              // reserviert
    w.Write((ushort)1);              // Typ: Icon
    w.Write((ushort)images.Count);

    int offset = 6 + 16 * images.Count;
    foreach (var (size, data) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size));  // Breite (0 = 256)
        w.Write((byte)(size >= 256 ? 0 : size));  // Höhe
        w.Write((byte)0);                         // Palette
        w.Write((byte)0);                         // reserviert
        w.Write((ushort)1);                       // Farbebenen
        w.Write((ushort)32);                      // Bit pro Pixel
        w.Write(data.Length);
        w.Write(offset);
        offset += data.Length;
    }
    foreach (var (_, data) in images)
        w.Write(data);
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Repo-Stamm (.git) nicht gefunden.");
}
