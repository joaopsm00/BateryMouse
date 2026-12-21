// Cores personalizadas: cada uma pode ser "automatica" (a do tema do Windows) ou escolhida.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

static class Cores
{
    public const int Good = 0, Half = 1, Low = 2, Text = 3, GameBack = 4;
    static readonly string[] keys = { "Boa", "Metade", "Baixa", "Texto", "FundoJogo" };
    public static readonly string[] Labels =
    {
        "Bateria boa", "Bateria pela metade (até 30%)", "Bateria baixa (até 15%)", "Texto da faixa e dos jogos", "Fundo da sobreposição nos jogos"
    };
    const string Key = @"HKEY_CURRENT_USER\Software\BateriaMouse\Cores";
    static Color?[] cache;

    public static int Stamp { get; private set; } // muda a cada troca, para a faixa saber que precisa redesenhar
    public static event Action Changed;

    public static Color? Get(int i)
    {
        if (cache == null)
        {
            cache = new Color?[keys.Length];
            for (int k = 0; k < keys.Length; k++)
            {
                object v = Registry.GetValue(Key, keys[k], null);
                if (v is int) cache[k] = Color.FromArgb(255, Color.FromArgb((int)v));
            }
        }
        return cache[i];
    }

    public static void Set(int i, Color? c)
    {
        Get(0);
        cache[i] = c;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\BateriaMouse\Cores"))
                if (c.HasValue) k.SetValue(keys[i], c.Value.ToArgb() & 0xFFFFFF, RegistryValueKind.DWord);
                else k.DeleteValue(keys[i], false);
        }
        catch { }
        Stamp++;
        if (Changed != null) Changed();
    }

    public static Color Or(int i, Color automatic) { Color? c = Get(i); return c.HasValue ? c.Value : automatic; }
}

// Janela de cores: uma linha por cor, com amostra, e a previa da faixa e da sobreposicao embaixo.
class ColorsWindow : Form
{
    readonly bool light = Look.Light("AppsUseLightTheme");
    readonly Theme t;
    readonly PictureBox preview = new PictureBox();
    readonly List<Button> swatches = new List<Button>();
    readonly string textFont = Flyout.Pick("Segoe UI Variable Text", "Segoe UI");
    readonly string iconFont = Flyout.Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
    static ColorsWindow open;

    public static void ShowOne()
    {
        if (open == null || open.IsDisposed) open = new ColorsWindow();
        open.Show();
        open.Activate();
    }

    ColorsWindow()
    {
        t = Theme.Get(light);
        Text = "Personalizar cores";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font(textFont, 10f);
        BackColor = t.Back;
        ForeColor = t.Text;
        ShowIcon = false;
        Padding = new Padding(18);

        TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top, BackColor = t.Back };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < Cores.Labels.Length; i++)
        {
            int index = i;
            Label name = new Label { Text = Cores.Labels[i], AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 24, 8) };
            Button swatch = new Button { Size = new Size(64, 26), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 10, 4) };
            swatch.FlatAppearance.BorderColor = t.Line;
            swatch.Click += delegate { Pick(index); };
            Button reset = Flat("Padrão");
            reset.Click += delegate { Cores.Set(index, null); };
            swatches.Add(swatch);
            grid.Controls.Add(name, 0, i);
            grid.Controls.Add(swatch, 1, i);
            grid.Controls.Add(reset, 2, i);
        }

        Label title = new Label { Text = "Prévia", AutoSize = true, Dock = DockStyle.Top, ForeColor = t.Sub, Padding = new Padding(0, 14, 0, 6) };
        preview.Dock = DockStyle.Top;
        preview.Height = 132;
        preview.SizeMode = PictureBoxSizeMode.CenterImage;

        FlowLayoutPanel bottom = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 12, 0, 0) };
        Button close = Flat("Fechar");
        close.Click += delegate { Close(); };
        Button all = Flat("Voltar tudo ao padrão");
        all.Click += delegate { for (int i = 0; i < Cores.Labels.Length; i++) if (Cores.Get(i).HasValue) Cores.Set(i, null); };
        bottom.Controls.Add(close);
        bottom.Controls.Add(all);

        // Dock=Top empilha de baixo para cima na ordem de entrada.
        Controls.Add(bottom);
        Controls.Add(preview);
        Controls.Add(title);
        Controls.Add(grid);

        Cores.Changed += Refresh2;
        FormClosed += delegate { Cores.Changed -= Refresh2; if (preview.Image != null) preview.Image.Dispose(); };
        Load += delegate
        {
            ClientSize = new Size(Math.Max(grid.PreferredSize.Width, 440) + Padding.Horizontal,
                grid.PreferredSize.Height + title.PreferredSize.Height + preview.Height + bottom.PreferredSize.Height + Padding.Vertical + 12);
            Refresh2();
        };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    // Barra de titulo escura quando o Windows esta no modo escuro.
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = light ? 0 : 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);
    }

    Button Flat(string text)
    {
        Button b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Pill, ForeColor = t.Text, Cursor = Cursors.Hand, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 6, 4), Padding = new Padding(6, 0, 6, 0) };
        b.FlatAppearance.BorderColor = t.Line;
        return b;
    }

    void Pick(int i)
    {
        using (ColorDialog d = new ColorDialog { FullOpen = true, Color = Current(i) })
            if (d.ShowDialog(this) == DialogResult.OK) Cores.Set(i, d.Color);
    }

    // A cor que aparece hoje, mesmo quando e a automatica.
    Color Current(int i)
    {
        switch (i)
        {
            case Cores.Good: return Theme.Level(new Reading { Percent = 80 }, light);
            case Cores.Half: return Theme.Level(new Reading { Percent = 25 }, light);
            case Cores.Low: return Theme.Level(new Reading { Percent = 10 }, light);
            case Cores.Text: return Cores.Or(Cores.Text, light ? Color.FromArgb(27, 27, 27) : Color.White);
            default: return Color.FromArgb(255, Overlay.Back);
        }
    }

    void Refresh2()
    {
        for (int i = 0; i < swatches.Count; i++)
        {
            swatches[i].BackColor = Current(i);
            swatches[i].FlatAppearance.MouseOverBackColor = Current(i);
            swatches[i].Text = Cores.Get(i).HasValue ? "" : "auto";
            Color c = Current(i);
            swatches[i].ForeColor = c.GetBrightness() > 0.55f ? Color.Black : Color.White;
        }
        Bitmap old = preview.Image as Bitmap;
        preview.Image = Sample();
        if (old != null) old.Dispose();
    }

    // Barra de tarefas escura e clara, o painel com os tres niveis e a sobreposicao sobre um "jogo".
    Bitmap Sample()
    {
        float k = DeviceDpi / 96f;
        int w = (int)(440 * k), h = (int)(130 * k), bar = (int)(32 * k);
        Bitmap img = new Bitmap(w, h);
        List<Strip.Item> items = new List<Strip.Item>
        {
            new Strip.Item { Glyph = "\uE962", Text = "80%" },
            new Strip.Item { Glyph = "\uE7F6", Text = "25%" },
            new Strip.Item { Glyph = "\uE765", Text = "10%", Low = true }
        };
        using (Graphics g = Graphics.FromImage(img))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(t.Back);
            for (int row = 0; row < 2; row++)
            {
                bool l = row == 1;
                int y = row * (bar + (int)(6 * k));
                using (SolidBrush b = new SolidBrush(l ? Color.FromArgb(238, 238, 238) : Color.FromArgb(32, 32, 32))) g.FillRectangle(b, 0, y, w / 2 - 6, bar);
                using (Bitmap s = Strip.Draw(items, bar, k, l, false, textFont, iconFont)) g.DrawImage(s, 4, y);
            }
            // Os tres niveis como barras do painel.
            int px = w / 2 + 6, pw = w - px, ph = (int)(10 * k);
            int[] values = { 80, 25, 10 };
            for (int i = 0; i < 3; i++)
            {
                RectangleF r = new RectangleF(px, i * (ph + 12 * k) + 8 * k, pw - 8 * k, ph);
                using (GraphicsPath p = Flyout.Round(r, ph / 2f)) using (SolidBrush b = new SolidBrush(t.Shell)) g.FillPath(b, p);
                RectangleF fill = new RectangleF(r.X, r.Y, r.Width * values[i] / 100f, r.Height);
                using (GraphicsPath p = Flyout.Round(fill, ph / 2f)) using (SolidBrush b = new SolidBrush(Theme.Level(new Reading { Percent = values[i] }, light))) g.FillPath(b, p);
            }
            // "Jogo" com a sobreposicao no canto.
            int gy = (int)(2 * bar + 14 * k);
            Rectangle game = new Rectangle(0, gy, w, h - gy);
            using (LinearGradientBrush b = new LinearGradientBrush(game, Color.FromArgb(70, 96, 120), Color.FromArgb(150, 130, 90), 20f)) g.FillRectangle(b, game);
            using (Bitmap o = Overlay.Render(items, k, textFont, iconFont)) g.DrawImage(o, (int)(10 * k), gy + (int)(10 * k));
        }
        return img;
    }
}
