// Painel que abre ao clicar no icone, e o visual do menu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Theme
{
    public Color Back, Footer, Line, Text, Sub, Faint, Shell, Pill;

    public static Theme Get(bool light)
    {
        return light
            ? new Theme
            {
                Back = Color.FromArgb(249, 249, 249), Footer = Color.FromArgb(238, 238, 238), Line = Color.FromArgb(222, 222, 222),
                Text = Color.FromArgb(26, 26, 26), Sub = Color.FromArgb(93, 93, 93), Faint = Color.FromArgb(112, 112, 112),
                Shell = Color.FromArgb(224, 224, 226), Pill = Color.White
            }
            : new Theme
            {
                Back = Color.FromArgb(36, 36, 38), Footer = Color.FromArgb(28, 28, 30), Line = Color.FromArgb(52, 52, 55),
                Text = Color.White, Sub = Color.FromArgb(200, 200, 204), Faint = Color.FromArgb(148, 148, 153),
                Shell = Color.FromArgb(62, 62, 66), Pill = Color.FromArgb(54, 54, 58)
            };
    }

    public static Color Level(Reading r, bool light)
    {
        if (r == null || r.Stale) return light ? Color.FromArgb(150, 150, 154) : Color.FromArgb(120, 120, 126);
        if (!r.Charging && r.Percent <= 15) return Cores.Or(Cores.Low, light ? Color.FromArgb(209, 52, 56) : Color.FromArgb(255, 99, 97));
        if (!r.Charging && r.Percent <= 30) return Cores.Or(Cores.Half, light ? Color.FromArgb(224, 145, 0) : Color.FromArgb(255, 190, 60));
        return Cores.Or(Cores.Good, light ? Color.FromArgb(32, 160, 84) : Color.FromArgb(62, 207, 120));
    }
}

class Flyout : Form
{
    const int W = 340, H = 216, FooterH = 52, RowH = 46;
    static readonly string[] Links = { "Bluetooth", "2.4 GHz", "Cabo" };
    static readonly string[] LinkIcons = { "", "", "" };

    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint p, out bool value, uint ini);

    readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
    readonly Stopwatch clock = new Stopwatch();
    readonly float k;
    readonly string textFont, boldFont, iconFont;
    Reading reading;
    List<Device> audio = new List<Device>();

    public DateTime HiddenAt = DateTime.MinValue;

    public Flyout()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Text = "Bateria do mouse";
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        ClientSize = new Size((int)(W * k), (int)((H + RowH) * k));
        textFont = Pick("Segoe UI Variable Text", "Segoe UI");
        boldFont = Pick("Segoe UI Variable Display Semib", "Segoe UI Semibold");
        iconFont = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
        int round = 2;
        try { Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }
        anim.Interval = 16;
        anim.Tick += delegate
        {
            // A subida dura 0,7 s; depois so continua mexendo se estiver carregando.
            if (clock.ElapsedMilliseconds > 700 && (reading == null || !reading.Charging)) anim.Stop();
            Invalidate();
        };
    }

    public static string Pick(string wanted, string fallback)
    {
        using (Font f = new Font(wanted, 10)) return f.Name == wanted ? wanted : fallback;
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; return p; } // fora do Alt+Tab
    }

    // Sem mouse, a parte grande vira uma linha so.
    int TopH { get { return reading == null ? RowH : H; } }

    public void SetData(Reading r, List<Device> devices)
    {
        reading = r;
        audio = devices;
        int h = (int)((TopH + RowH * Math.Max(1, audio.Count)) * k), old = ClientSize.Height;
        if (h != old) SetBounds(Left, Top + old - h, Width, h); // cresce para cima, preso a barra de tarefas
        if (Visible && r != null && r.Charging && Animations()) anim.Start();
        Invalidate();
    }

    static bool Animations()
    {
        bool on;
        return SystemParametersInfoW(0x1042, 0, out on, 0) && on; // "Efeitos de animacao" do Windows
    }

    public void ShowNearTray()
    {
        Rectangle a = Screen.FromPoint(Cursor.Position).WorkingArea;
        int gap = (int)(12 * k);
        Location = new Point(a.Right - Width - gap, a.Bottom - Height - gap);
        if (Animations()) { clock.Restart(); anim.Start(); } else clock.Reset();
        Show();
        Native.SetForegroundWindow(Handle);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HiddenAt = DateTime.Now;
        Conceal();
    }

    public void Conceal() { anim.Stop(); Hide(); }

    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (key == Keys.Escape) { Conceal(); return true; }
        return base.ProcessCmdKey(ref m, key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        bool light = Look.Light("AppsUseLightTheme");
        Theme t = Theme.Get(light);
        Color level = Theme.Level(reading, light);
        Graphics g = e.Graphics;
        g.Clear(t.Back);
        g.ScaleTransform(k, k); // daqui pra baixo, medidas em 340 x 216
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        if (reading != null)
        {
            DrawMouse(g, new RectangleF(30, 20, 78, 124), t, level);
            DrawText(g, t, level);
            DrawFooter(g, t, level);
        }
        DrawDevices(g, t, light);
    }

    float Rise()
    {
        if (!clock.IsRunning) return 1;
        float x = Math.Min(1f, clock.ElapsedMilliseconds / 700f);
        return 1 - (float)Math.Pow(1 - x, 3);
    }

    // O corpo do mouse e o medidor: enche de baixo pra cima.
    void DrawMouse(Graphics g, RectangleF r, Theme t, Color level)
    {
        using (GraphicsPath body = Body(r))
        using (SolidBrush shell = new SolidBrush(t.Shell))
        {
            g.FillPath(shell, body);
            if (reading != null && reading.Percent > 0)
            {
                float top = r.Bottom - r.Height * reading.Percent / 100f * Rise();
                bool full = reading.Percent >= 98;
                double phase = clock.ElapsedMilliseconds / 450.0;
                using (GraphicsPath liquid = new GraphicsPath())
                {
                    PointF[] wave = new PointF[14];
                    for (int i = 0; i < wave.Length; i++)
                        wave[i] = new PointF(r.X + r.Width * i / (wave.Length - 1), top + (full ? 0 : (float)Math.Sin(phase + i * 0.5) * 2.2f));
                    liquid.AddCurve(wave);
                    liquid.AddLine(r.Right, r.Bottom + 2, r.X, r.Bottom + 2);
                    liquid.CloseFigure();
                    // SetClip serrilha a borda; por isso o liquido vira textura e preenche a forma do mouse.
                    using (Bitmap layer = new Bitmap((int)Math.Ceiling((r.Right + 2) * k), (int)Math.Ceiling((r.Bottom + 4) * k)))
                    {
                        using (Graphics lg = Graphics.FromImage(layer))
                        using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 4, r.Width, r.Height + 8),
                            ControlPaint.Light(level, 0.35f), level, 90f))
                        {
                            lg.ScaleTransform(k, k);
                            lg.SmoothingMode = SmoothingMode.AntiAlias;
                            lg.FillPath(b, liquid);
                        }
                        using (TextureBrush tb = new TextureBrush(layer, WrapMode.Clamp))
                        {
                            tb.ScaleTransform(1 / k, 1 / k);
                            g.FillPath(tb, body);
                        }
                    }
                }
            }
        }

        // Botoes e roda, recortados na cor do fundo.
        float cx = r.X + r.Width / 2, split = r.Y + r.Height * 0.43f;
        using (Pen cut = new Pen(t.Back, 2.5f))
        {
            g.DrawLine(cut, cx, r.Y - 1, cx, split);
            g.DrawBezier(cut, r.X - 1, split - 7, r.X + 22, split + 2, r.Right - 22, split + 2, r.Right + 1, split - 7);
        }
        using (GraphicsPath hole = Round(new RectangleF(cx - 8, r.Y + 15, 16, 30), 8))
        using (GraphicsPath wheel = Round(new RectangleF(cx - 4.5f, r.Y + 18.5f, 9, 23), 4.5f))
        using (SolidBrush bg = new SolidBrush(t.Back))
        using (SolidBrush wb = new SolidBrush(reading == null || reading.Stale ? t.Faint : level))
        {
            g.FillPath(bg, hole);
            g.FillPath(wb, wheel);
        }
        if (reading != null && reading.Charging)
            using (Font f = new Font(iconFont, 26, GraphicsUnit.Pixel))
            using (SolidBrush b = new SolidBrush(reading.Percent >= 40 ? Color.White : t.Text))
                Center(g, "", f, b, new RectangleF(r.X, r.Y + 66, r.Width, 36));
    }

    public static GraphicsPath Body(RectangleF r)
    {
        GraphicsPath p = new GraphicsPath();
        float x = r.X, y = r.Y, w = r.Width, h = r.Height, cx = x + w / 2;
        // Frente mais reta, cintura leve e traseira arredondada.
        p.AddBezier(cx, y, x + w * .80f, y, x + w * .95f, y + h * .06f, x + w * .96f, y + h * .24f);
        p.AddBezier(x + w * .96f, y + h * .24f, x + w * .96f, y + h * .38f, x + w * .93f, y + h * .42f, x + w * .96f, y + h * .54f);
        p.AddBezier(x + w * .96f, y + h * .54f, x + w * 1.06f, y + h * .82f, x + w * .84f, y + h, cx, y + h);
        p.AddBezier(cx, y + h, x + w * .16f, y + h, x - w * .06f, y + h * .82f, x + w * .04f, y + h * .54f);
        p.AddBezier(x + w * .04f, y + h * .54f, x + w * .07f, y + h * .42f, x + w * .04f, y + h * .38f, x + w * .04f, y + h * .24f);
        p.AddBezier(x + w * .04f, y + h * .24f, x + w * .05f, y + h * .06f, x + w * .20f, y, cx, y);
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Center(Graphics g, string s, Font f, Brush b, RectangleF box)
    {
        using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
        {
            sf.Alignment = sf.LineAlignment = StringAlignment.Center;
            g.DrawString(s, f, b, box, sf);
        }
    }

    void DrawText(Graphics g, Theme t, Color level)
    {
        const float x = 138;
        StringFormat sf = StringFormat.GenericTypographic;
        using (Font small = new Font(textFont, 12.5f, GraphicsUnit.Pixel))
        using (Font big = new Font(boldFont, 62, GraphicsUnit.Pixel))
        using (Font unit = new Font(boldFont, 26, GraphicsUnit.Pixel))
        using (SolidBrush text = new SolidBrush(t.Text))
        using (SolidBrush sub = new SolidBrush(t.Sub))
        using (SolidBrush dot = new SolidBrush(level))
        {
            g.DrawString(reading.Name, small, sub, x, 26, sf);
            string n = reading.Percent.ToString();
            float w = g.MeasureString(n, big, PointF.Empty, sf).Width;
            g.DrawString(n, big, text, x - 3, 36, sf);
            g.DrawString("%", unit, sub, x + w + 1, 71, sf);

            string state = reading.Stale ? "Dormindo" : reading.Charging ? "Carregando"
                : reading.Percent <= 15 ? "Bateria baixa" : reading.Percent <= 30 ? "Carregue em breve" : "Bateria boa";
            g.FillEllipse(dot, x, 120, 8, 8);
            g.DrawString(state + " · " + reading.When.ToString(reading.When.Date == DateTime.Today ? "HH:mm" : "dd/MM HH:mm"), small, text, x + 15, 115, sf);
        }
    }

    void DrawDevices(Graphics g, Theme t, bool light)
    {
        using (Font icon = new Font(iconFont, 16, GraphicsUnit.Pixel))
        using (Font small = new Font(textFont, 12.5f, GraphicsUnit.Pixel))
        using (Font bold = new Font(textFont, 13, FontStyle.Bold, GraphicsUnit.Pixel))
        using (SolidBrush back = new SolidBrush(t.Back))
        using (SolidBrush text = new SolidBrush(t.Text))
        using (SolidBrush faint = new SolidBrush(t.Faint))
        using (SolidBrush shell = new SolidBrush(t.Shell))
        using (Pen line = new Pen(t.Line, 1))
        using (StringFormat name = new StringFormat(StringFormat.GenericTypographic))
        using (StringFormat right = new StringFormat(StringFormat.GenericTypographic))
        {
            name.LineAlignment = right.LineAlignment = StringAlignment.Center;
            name.Trimming = StringTrimming.EllipsisCharacter;
            name.FormatFlags |= StringFormatFlags.NoWrap;
            right.Alignment = StringAlignment.Far;
            g.FillRectangle(back, -1, TopH, W + 2, RowH * Math.Max(1, audio.Count) + 2);
            if (reading == null)
            {
                Center(g, "\uE962", icon, faint, new RectangleF(20, 0, 24, RowH));
                g.DrawString(Mouse.DonglePresent ? "Mouse dormindo: mexa nele" : "Mouse não encontrado", small, faint, new RectangleF(54, 0, 250, RowH), name);
            }
            for (int i = 0; i < Math.Max(1, audio.Count); i++)
            {
                float y = TopH + i * RowH;
                Device a = i < audio.Count ? audio[i] : null;
                bool known = a != null && a.Percent >= 0;
                g.DrawLine(line, i == 0 && reading != null ? 0 : 54, y, W, y);
                Center(g, a != null ? a.Glyph : "\uE7F6", icon, a == null ? faint : text, new RectangleF(20, y, 24, RowH));
                g.DrawString(a == null ? "Nenhum outro aparelho" : a.Name, small, a == null ? faint : text,
                    new RectangleF(54, y, known ? 140 : a == null ? 250 : 150, RowH), name);
                if (known)
                {
                    using (SolidBrush fill = new SolidBrush(Theme.Level(new Reading { Percent = a.Percent }, light)))
                    using (GraphicsPath track = Round(new RectangleF(206, y + RowH / 2f - 3, 62, 6), 3))
                    using (GraphicsPath bar = Round(new RectangleF(206, y + RowH / 2f - 3, Math.Max(6, 62 * a.Percent / 100f), 6), 3))
                    {
                        g.FillPath(shell, track);
                        g.FillPath(fill, bar);
                    }
                    g.DrawString(a.Percent + "%", bold, a.Stale ? faint : text, new RectangleF(270, y, W - 270 - 20, RowH), right);
                }
                else if (a != null)
                    g.DrawString(a.Stale ? "Dormindo" : "Não informa", small, faint, new RectangleF(210, y, W - 210 - 20, RowH), right);
            }
        }
    }

    void DrawFooter(Graphics g, Theme t, Color level)
    {
        float top = H - FooterH, cell = (W - 24) / 3f;
        using (SolidBrush b = new SolidBrush(t.Footer)) g.FillRectangle(b, -1, top, W + 2, FooterH + 2);
        using (Pen p = new Pen(t.Line, 1)) g.DrawLine(p, 0, top, W, top);
        using (Font icon = new Font(iconFont, 15, GraphicsUnit.Pixel))
        using (Font small = new Font(textFont, 12.5f, GraphicsUnit.Pixel))
            for (int i = 0; i < 3; i++)
            {
                bool on = reading != null && reading.Link == Links[i];
                RectangleF box = new RectangleF(12 + i * cell + 2, top + 9, cell - 4, FooterH - 18);
                if (on)
                    using (GraphicsPath pill = Round(box, 8))
                    using (SolidBrush pb = new SolidBrush(t.Pill)) g.FillPath(pb, pill);
                float tw = g.MeasureString(Links[i], small, PointF.Empty, StringFormat.GenericTypographic).Width;
                float left = box.X + (box.Width - (15 + 7 + tw)) / 2;
                using (SolidBrush ib = new SolidBrush(on ? level : t.Faint))
                using (SolidBrush lb = new SolidBrush(on ? t.Text : t.Faint))
                {
                    Center(g, LinkIcons[i], icon, ib, new RectangleF(left - 3, box.Y, 21, box.Height));
                    using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                    {
                        sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags |= StringFormatFlags.NoWrap;
                        g.DrawString(Links[i], small, lb, new RectangleF(left + 22, box.Y, tw + 8, box.Height), sf);
                    }
                }
            }
    }
}

// Menu do botao direito nas mesmas cores do painel.
class MenuLook : ToolStripProfessionalRenderer
{
    Theme theme = Theme.Get(false);

    public static void Apply(ContextMenuStrip menu)
    {
        MenuLook look = new MenuLook();
        look.RoundedEdges = false;
        menu.Renderer = look;
        menu.Font = new Font("Segoe UI", 9.5f);
        foreach (ToolStripItem i in menu.Items) if (!(i is ToolStripSeparator)) i.Padding = new Padding(0, 5, 0, 5);
        int round = 2;
        try { Native.DwmSetWindowAttribute(menu.Handle, 33, ref round, 4); } catch { }
        menu.Opening += delegate { look.theme = Theme.Get(Look.Light("AppsUseLightTheme")); menu.BackColor = look.theme.Back; };
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(theme.Back); }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        using (SolidBrush b = new SolidBrush(theme.Line)) e.Graphics.FillRectangle(b, 4, 1, e.Item.Width - 8, e.Item.Height - 2);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) 
    {
        e.TextColor = theme.Text;
        e.TextRectangle = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);
        e.TextFormat |= TextFormatFlags.VerticalCenter;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, new Rectangle(e.ImageRectangle.X, 0, e.ImageRectangle.Width, e.Item.Height), theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (Pen p = new Pen(theme.Line)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
    }
}
