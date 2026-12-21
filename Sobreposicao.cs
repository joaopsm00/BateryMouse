// Sobreposicao para jogos: porcentagens no canto da tela, como um contador de FPS.
// E uma janela comum, transparente e acima de tudo: nao entra no jogo, entao o anti-cheat nao tem o que barrar.
// Aparece so quando o app da frente ocupa a tela inteira, e os cliques passam direto para o jogo.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Overlay : NativeWindow
{
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Pt pos, ref Size size, IntPtr src, ref Pt from, int key, ref Blend b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    const string Key = @"HKEY_CURRENT_USER\Software\BateriaMouse";
    readonly Timer follow = new Timer();
    readonly string textFont = Flyout.Pick("Segoe UI Variable Text", "Segoe UI");
    readonly string iconFont = Flyout.Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
    readonly float k;
    Reading mouse;
    List<Device> devices = new List<Device>();
    bool shown;
    string drawn;

    public Overlay()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        CreateParams p = new CreateParams();
        p.Caption = "Bateria em jogos";
        p.Style = unchecked((int)0x80000000);                 // WS_POPUP
        p.ExStyle = 0x80000 | 0x20 | 0x8000000 | 0x80 | 0x8;  // LAYERED, TRANSPARENT (clique atravessa), NOACTIVATE, TOOLWINDOW, TOPMOST
        CreateHandle(p);
        follow.Interval = 250;
        follow.Tick += delegate { Place(); };
        follow.Start();
    }

    // Ligada por padrao; o menu da faixa liga e desliga.
    public static bool Enabled
    {
        get { object v = Microsoft.Win32.Registry.GetValue(Key, "Sobreposicao", 1); return !(v is int) || (int)v != 0; }
        set { try { Microsoft.Win32.Registry.SetValue(Key, "Sobreposicao", value ? 1 : 0); } catch { } }
    }

    public static readonly string[] Corners = { "Em cima, à esquerda", "Em cima, à direita", "Embaixo, à esquerda", "Embaixo, à direita" };

    // 0 em cima a esquerda, 1 em cima a direita, 2 embaixo a esquerda, 3 embaixo a direita.
    public static int Corner
    {
        get { object v = Microsoft.Win32.Registry.GetValue(Key, "Canto", 0); return v is int && (int)v >= 0 && (int)v < 4 ? (int)v : 0; }
        set { try { Microsoft.Win32.Registry.SetValue(Key, "Canto", value); } catch { } }
    }

    public void SetData(Reading r, List<Device> list) { mouse = r; devices = list; drawn = null; Place(); }

    public void Close() { follow.Stop(); DestroyHandle(); }

    void Place()
    {
        IntPtr front = GetForegroundWindow();
        Rectangle screen = Screen.FromHandle(front).Bounds;
        List<Strip.Item> items = Strip.Items(mouse, devices);
        bool any = !(items.Count == 1 && items[0].Text == "");
        bool show = any && front != IntPtr.Zero && Enabled && Strip.FullScreen(screen);
        if (show)
        {
            int corner = Corner;
            string state = screen.ToString() + corner + "," + Cores.Stamp;
            foreach (Strip.Item i in items) state += i.Glyph + i.Text + i.Dim + i.Low + i.Bolt;
            if (state != drawn)
            {
                using (Bitmap img = Draw(items))
                {
                    int m = (int)Math.Round(10 * k);
                    int x = corner % 2 == 0 ? screen.Left + m : screen.Right - m - img.Width;
                    int y = corner < 2 ? screen.Top + m : screen.Bottom - m - img.Height;
                    Push(img, x, y);
                }
                drawn = state;
            }
            // O jogo tambem fica "sempre acima"; reafirmar a cada volta mantem a sobreposicao na frente.
            SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // NOSIZE, NOMOVE, NOACTIVATE
        }
        if (show != shown) { ShowWindow(Handle, show ? 4 : 0); shown = show; } // 4: mostra sem ativar
    }

    // Os mesmos icones e numeros da faixa, sobre uma pilula escura para ler em qualquer mapa.
    Bitmap Draw(List<Strip.Item> items) { return Render(items, k, textFont, iconFont); }

    // Fundo escolhido nas cores, sempre um pouco transparente para nao tapar o jogo.
    public static Color Back { get { Color c = Cores.Or(Cores.GameBack, Color.FromArgb(12, 12, 12)); return Color.FromArgb(150, c); } }

    public static Bitmap Render(List<Strip.Item> items, float k, string textFont, string iconFont)
    {
        int h = (int)Math.Round(26 * k);
        using (Bitmap content = Strip.Draw(items, h, k, false, false, textFont, iconFont))
        {
            Bitmap img = new Bitmap(content.Width, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(img))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath p = Flyout.Round(new RectangleF(0.5f, 0.5f, img.Width - 1, h - 1), h / 2f))
                using (SolidBrush b = new SolidBrush(Back))
                using (Pen edge = new Pen(Color.FromArgb(40, 255, 255, 255)))
                { g.FillPath(b, p); g.DrawPath(edge, p); }
                g.DrawImage(content, 0, 0);
            }
            return img;
        }
    }

    void Push(Bitmap img, int x, int y)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = img.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, bmp);
        Pt pos = new Pt { X = x, Y = y }, from = new Pt();
        Size size = img.Size;
        Blend blend = new Blend { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref from, 0, ref blend, 2);
        SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
    }
}
