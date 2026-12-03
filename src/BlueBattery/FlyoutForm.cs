using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BlueBattery;

/// <summary>
/// Übersicht, die beim Linksklick auf das Tray-Icon aufklappt: je Gerät Symbol, Name,
/// Akkubalken und Status. Komplett selbst gezeichnet; folgt dem hellen/dunklen Windows-Design.
/// </summary>
internal sealed class FlyoutForm : Form
{
    // Layout in logischen Pixeln (96 dpi), wird mit S() auf die Bildschirm-DPI skaliert.
    private const int LWidth = 340;
    private const int LPad = 14;
    private const int LHeader = 44;
    private const int LRow = 76;
    private const int LIconColumn = 54;
    private const int LBarHeight = 20;
    private const int LButton = 32;
    private const int LSmallButton = 24;

    private const string GlyphSettings = "";
    private const string GlyphRefresh = "";
    private const string GlyphView = "";
    private const string GlyphHide = "";
    private const string GlyphClose = "";

    public event Action? RefreshRequested;
    public event Action? SettingsRequested;
    public event Action? ToggleDisconnectedRequested;
    public event Action<Guid>? ForgetRequested;

    private readonly ToolTip _toolTip = new() { InitialDelay = 400, ReshowDelay = 100 };
    private readonly List<HitTarget> _targets = [];
    private readonly string _iconFont;

    private IReadOnlyList<DeviceBattery> _devices = [];
    private AppSettings _settings = new();
    private Theme _theme = Theme.Current();
    private HitTarget? _hover;
    private int _scroll;

    /// <summary>Zeitpunkt, zu dem das Fenster zuletzt durch Fokusverlust geschlossen wurde.</summary>
    public DateTime HiddenAt { get; private set; }

    private sealed record HitTarget(string Id, Rectangle Bounds, string Tooltip, Action Action);

    public FlyoutForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "BlueBattery";

        _iconFont = new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons")
            ? "Segoe Fluent Icons"
            : "Segoe MDL2 Assets";
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x20000;
            const int WS_EX_TOOLWINDOW = 0x80; // nicht in Alt+Tab
            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Abgerundete Ecken unter Windows 11 (unter Windows 10 ohne Wirkung).
        int round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));
    }

    // ---- Öffentliche Schnittstelle ---------------------------------------------

    public void SetData(IReadOnlyList<DeviceBattery> devices, AppSettings settings)
    {
        _devices = devices;
        _settings = settings;
        if (Visible)
        {
            UpdateBounds(keepBottom: true);
            Invalidate();
        }
    }

    /// <summary>Zeigt die Übersicht in der Nähe des Mauszeigers bzw. über dem Tray-Bereich.</summary>
    public void ShowNear(Point cursor)
    {
        _theme = Theme.Current();
        BackColor = _theme.Background;
        int border = ColorToBgr(_theme.Border);
        DwmSetWindowAttribute(Handle, 34 /* DWMWA_BORDER_COLOR */, ref border, sizeof(int));

        _scroll = 0;
        _hover = null;
        Size = new Size(S(LWidth), DesiredHeight(Screen.FromPoint(cursor).WorkingArea));

        // Am Mauszeiger ausrichten und in den Arbeitsbereich schieben. Liegt die Taskleiste
        // unten (oder oben/seitlich), landet das Fenster dadurch direkt darüber (daneben).
        var wa = Screen.FromPoint(cursor).WorkingArea;
        int margin = S(12);
        int x = Math.Clamp(cursor.X - Width / 2, wa.Left + margin, wa.Right - Width - margin);
        int y = Math.Clamp(cursor.Y - Height / 2, wa.Top + margin, wa.Bottom - Height - margin);
        Location = new Point(x, y);

        Show();
        Activate();
    }

    // ---- Größe ----------------------------------------------------------------

    private List<DeviceBattery> VisibleDevices =>
        _settings.DisconnectedDisplay == DisconnectedDisplay.Hidden
            ? _devices.Where(d => d.IsConnected).ToList()
            : _devices.ToList();

    private int ContentHeight => Math.Max(1, VisibleDevices.Count) * S(LRow);

    private int DesiredHeight(Rectangle workArea)
    {
        int full = S(LHeader) + ContentHeight + S(LPad);
        return Math.Min(full, (int)(workArea.Height * 0.75));
    }

    private void UpdateBounds(bool keepBottom)
    {
        int bottom = Bottom;
        int height = DesiredHeight(Screen.FromControl(this).WorkingArea);
        if (height == Height)
            return;
        Height = height;
        if (keepBottom)
            Top = bottom - height;
        ClampScroll();
    }

    private Rectangle ListArea => new(0, S(LHeader), Width, Height - S(LHeader) - S(LPad) / 2);

    private void ClampScroll() =>
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, ContentHeight - ListArea.Height));

    // ---- Zeichnen ---------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(_theme.Background);
        _targets.Clear();

        DrawHeader(g);

        var list = ListArea;
        var devices = VisibleDevices;
        var oldClip = g.Clip;
        g.SetClip(list);

        if (devices.Count == 0)
        {
            using var font = UiFont(13);
            TextRenderer.DrawText(g, "Keine Bluetooth-Geräte mit Akkuanzeige", font,
                new Rectangle(list.X, list.Y, list.Width, S(LRow)), _theme.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
        }
        else
        {
            for (int i = 0; i < devices.Count; i++)
            {
                int top = list.Top + i * S(LRow) - _scroll;
                if (top + S(LRow) < list.Top || top > list.Bottom)
                    continue;
                DrawDevice(g, devices[i], top, list);
            }
        }

        g.Clip = oldClip;
        oldClip.Dispose();
    }

    private void DrawHeader(Graphics g)
    {
        int iconSize = S(20);
        using (var icon = AppIcon.Load(iconSize))
        {
            g.DrawIcon(icon, new Rectangle(S(LPad), (S(LHeader) - iconSize) / 2 + S(2), iconSize, iconSize));
        }

        using (var title = UiFont(14, semibold: true))
        {
            TextRenderer.DrawText(g, "BlueBattery", title,
                new Rectangle(S(LPad) + iconSize + S(8), S(2), S(150), S(LHeader)), _theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        bool showingDisconnected = _settings.DisconnectedDisplay == DisconnectedDisplay.Grayed;
        int size = S(LButton);
        int y = (S(LHeader) - size) / 2 + S(2);
        int x = Width - S(LPad) + S(6) - size;

        DrawIconButton(g, "settings", new Rectangle(x, y, size, size), GlyphSettings, 16,
            "Einstellungen", () => SettingsRequested?.Invoke());
        x -= size + S(2);
        DrawIconButton(g, "toggle", new Rectangle(x, y, size, size), showingDisconnected ? GlyphView : GlyphHide, 16,
            showingDisconnected ? "Getrennte Geräte ausblenden" : "Getrennte Geräte anzeigen",
            () => ToggleDisconnectedRequested?.Invoke());
        x -= size + S(2);
        DrawIconButton(g, "refresh", new Rectangle(x, y, size, size), GlyphRefresh, 16,
            "Jetzt aktualisieren", () => RefreshRequested?.Invoke());
    }

    private void DrawDevice(Graphics g, DeviceBattery d, int top, Rectangle list)
    {
        bool on = d.IsConnected;
        int pad = S(LPad);
        int textLeft = pad + S(LIconColumn);
        int right = Width - pad;

        // Gerätesymbol
        using (var glyphFont = new Font(_iconFont, S(30), GraphicsUnit.Pixel))
        {
            TextRenderer.DrawText(g, GlyphFor(d.Kind), glyphFont,
                new Rectangle(pad - S(4), top, S(LIconColumn), S(LRow) - S(8)),
                on ? _theme.Icon : _theme.IconDisabled,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }

        // Name (+ "Vergessen"-Knopf bei getrennten Geräten)
        int nameRight = right;
        if (!on)
        {
            int s = S(LSmallButton);
            var btn = new Rectangle(right - s + S(4), top + S(2), s, s);
            if (list.Contains(btn))
            {
                DrawIconButton(g, $"forget:{d.ContainerId}", btn, GlyphClose, 10,
                    "Gerät aus der Liste entfernen", () => ForgetRequested?.Invoke(d.ContainerId));
            }
            nameRight = btn.Left - S(4);
        }

        using (var nameFont = UiFont(15, semibold: true))
        {
            TextRenderer.DrawText(g, d.Name, nameFont,
                new Rectangle(textLeft, top + S(2), nameRight - textLeft, S(26)),
                on ? _theme.Text : _theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }

        // Akkubalken mit zentrierter Prozentangabe
        var bar = new Rectangle(textLeft, top + S(30), right - textLeft, S(LBarHeight));
        Color fillColor = on ? TrayIconRenderer.ColorFor(d.Level, _settings) : _theme.BarDisabled;
        int fillWidth = d.Level <= 0 ? 0 : Math.Max(S(4), bar.Width * d.Level / 100);
        var fill = new Rectangle(bar.X, bar.Y, fillWidth, bar.Height);

        using (var trackPath = Rounded(bar, S(4)))
        using (var trackBrush = new SolidBrush(_theme.Track))
        {
            g.FillPath(trackBrush, trackPath);
            if (fillWidth > 0)
            {
                var clip = g.Clip;
                g.SetClip(fill, CombineMode.Intersect);
                using var fillBrush = new SolidBrush(fillColor);
                g.FillPath(fillBrush, trackPath);
                g.Clip = clip;
                clip.Dispose();
            }
        }

        string percent = $"{d.Level}%";
        using (var percentFont = UiFont(12, semibold: true))
        {
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                          TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
            // Zweimal zeichnen: auf dem Füllstand in Kontrastfarbe, auf der leeren Spur in Textfarbe.
            var clip = g.Clip;
            g.SetClip(fill, CombineMode.Intersect);
            TextRenderer.DrawText(g, percent, percentFont, bar, TrayIconRenderer.ContrastTextColor(fillColor), fillColor, flags);
            g.Clip = clip.Clone();
            g.SetClip(fill, CombineMode.Exclude);
            TextRenderer.DrawText(g, percent, percentFont, bar, _theme.Text, _theme.Track, flags);
            g.Clip = clip;
            clip.Dispose();
        }

        // Statuszeile
        string status = on
            ? "Verbunden"
            : d.LastSeen is DateTime seen ? $"Getrennt · zuletzt verbunden {RelativeTime.Format(seen)}" : "Getrennt";
        using (var subFont = UiFont(12))
        {
            TextRenderer.DrawText(g, status, subFont,
                new Rectangle(textLeft, bar.Bottom + S(3), right - textLeft, S(18)), _theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }
    }

    private void DrawIconButton(Graphics g, string id, Rectangle bounds, string glyph, int glyphPx, string tooltip, Action action)
    {
        bool hover = _hover?.Id == id;
        if (hover)
        {
            using var path = Rounded(bounds, S(4));
            using var brush = new SolidBrush(_theme.Hover);
            g.FillPath(brush, path);
        }

        using var font = new Font(_iconFont, S(glyphPx), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, glyph, font, bounds, hover ? _theme.Text : _theme.Icon,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);

        _targets.Add(new HitTarget(id, bounds, tooltip, action));
    }

    private static string GlyphFor(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => "",
        DeviceKind.Mouse => "",
        DeviceKind.Keyboard => "",
        DeviceKind.Speaker => "",
        DeviceKind.Phone => "",
        DeviceKind.Gamepad => "",
        _ => "", // Bluetooth
    };

    // ---- Eingabe ----------------------------------------------------------------

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var target = _targets.LastOrDefault(t => t.Bounds.Contains(e.Location));
        if (target?.Id == _hover?.Id)
            return;

        _hover = target;
        Cursor = target is null ? Cursors.Default : Cursors.Hand;
        _toolTip.SetToolTip(this, target?.Tooltip);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null)
            return;
        _hover = null;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left)
            _targets.LastOrDefault(t => t.Bounds.Contains(e.Location))?.Action();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int old = _scroll;
        _scroll -= e.Delta / 120 * S(LRow) / 2;
        ClampScroll();
        if (_scroll != old)
            Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
            HideFlyout();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HideFlyout();
    }

    public void HideFlyout()
    {
        if (!Visible)
            return;
        HiddenAt = DateTime.UtcNow;
        _toolTip.Hide(this);
        Hide();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Width = S(LWidth);
        UpdateBounds(keepBottom: true);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _toolTip.Dispose();
        base.Dispose(disposing);
    }

    // ---- Hilfen -----------------------------------------------------------------

    private int S(int logical) => (int)Math.Round(logical * DeviceDpi / 96.0);

    private Font UiFont(int px, bool semibold = false) =>
        new(semibold ? "Segoe UI Semibold" : "Segoe UI", S(px), GraphicsUnit.Pixel);

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int ColorToBgr(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Farben für helles bzw. dunkles Windows-Design.</summary>
    private sealed record Theme(
        Color Background, Color Border, Color Text, Color SubText, Color Icon, Color IconDisabled,
        Color Track, Color BarDisabled, Color Hover)
    {
        public static readonly Theme Dark = new(
            Background: Color.FromArgb(32, 32, 32),
            Border: Color.FromArgb(58, 58, 58),
            Text: Color.FromArgb(240, 240, 240),
            SubText: Color.FromArgb(160, 160, 160),
            Icon: Color.FromArgb(205, 205, 205),
            IconDisabled: Color.FromArgb(100, 100, 100),
            Track: Color.FromArgb(52, 52, 52),
            BarDisabled: Color.FromArgb(95, 95, 95),
            Hover: Color.FromArgb(55, 55, 55));

        public static readonly Theme Light = new(
            Background: Color.FromArgb(249, 249, 249),
            Border: Color.FromArgb(210, 210, 210),
            Text: Color.FromArgb(26, 26, 26),
            SubText: Color.FromArgb(100, 100, 100),
            Icon: Color.FromArgb(70, 70, 70),
            IconDisabled: Color.FromArgb(170, 170, 170),
            Track: Color.FromArgb(225, 225, 225),
            BarDisabled: Color.FromArgb(175, 175, 175),
            Hover: Color.FromArgb(230, 230, 230));

        /// <summary>Für ein Testbild das Design erzwingen; sonst null (Windows-Einstellung).</summary>
        public static bool? Override { get; set; }

        public static Theme Current()
        {
            if (Override is bool light)
                return light ? Light : Dark;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int v && v == 0 ? Dark : Light;
            }
            catch
            {
                return Light;
            }
        }
    }

    /// <summary>Nur für Tests: Design erzwingen (true = hell, false = dunkel, null = Windows).</summary>
    internal static void ForceTheme(bool? light) => Theme.Override = light;
}

/// <summary>"vor 5 Minuten", "vor 3 Stunden", "vor 2 Tagen" …</summary>
internal static class RelativeTime
{
    public static string Format(DateTime time)
    {
        var span = DateTime.Now - time;
        if (span < TimeSpan.FromMinutes(1)) return "gerade eben";
        if (span < TimeSpan.FromHours(1)) return Plural((int)span.TotalMinutes, "Minute", "Minuten");
        if (span < TimeSpan.FromDays(1)) return Plural((int)span.TotalHours, "Stunde", "Stunden");
        return Plural((int)span.TotalDays, "Tag", "Tagen");

        static string Plural(int n, string one, string many) => n == 1 ? $"vor 1 {one}" : $"vor {n} {many}";
    }
}
