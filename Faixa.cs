// Faixa na barra de tarefas, ao lado do Wi-Fi: icone do Windows + porcentagem de cada aparelho.
// O Windows 11 nao deixa apps escreverem texto na bandeja; por isso e uma janelinha transparente
// que pertence a barra de tarefas (fica sempre acima dela e some junto em tela cheia).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Strip : NativeWindow
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct Track { public int Size, Flags; public IntPtr Hwnd; public int Time; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref Track t);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Pt pos, ref Size size, IntPtr src, ref Pt from, int key, ref Blend b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    public event Action LeftClick, RightClick;
    public Rectangle Bounds { get; private set; }
    public bool Active { get { return Handle != IntPtr.Zero; } } // false se nao ha barra de tarefas

    readonly System.Windows.Forms.Timer follow = new System.Windows.Forms.Timer();
    readonly string textFont = Flyout.Pick("Segoe UI Variable Text", "Segoe UI");
    readonly string iconFont = Flyout.Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
    readonly float k;
    Reading mouse;
    List<Device> audio = new List<Device>();
    bool hover, shown;
    string drawn;

    public Strip()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        follow.Interval = 250;
        follow.Tick += delegate { Place(); };
        follow.Start();
    }

    public void SetData(Reading r, List<Device> devices) { mouse = r; audio = devices; Place(); }

    public void Close() { follow.Stop(); if (Active) DestroyHandle(); }

    void Place()
    {
        IntPtr bar = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        IntPtr tray = bar == IntPtr.Zero ? IntPtr.Zero : FindWindowExW(bar, IntPtr.Zero, "TrayNotifyWnd", null);
        Rect b, t;
        if (tray == IntPtr.Zero || !GetWindowRect(bar, out b) || !GetWindowRect(tray, out t)) { if (Active) DestroyHandle(); return; }
        if (!Active) // primeira vez, ou o Explorer reiniciou e levou a janela junto
        {
            CreateParams p = new CreateParams();
            p.Caption = "Battery Control";
            p.Style = unchecked((int)0x80000000);          // WS_POPUP
            p.ExStyle = 0x80000 | 0x8000000 | 0x80 | 0x8;  // LAYERED, NOACTIVATE, TOOLWINDOW, TOPMOST
            p.Parent = bar;                                // dona da janela
            CreateHandle(p);
            drawn = null; shown = false; hover = false;
        }
        bool show = IsWindowVisible(bar) && !FullScreen(new Rectangle(b.L, b.T, b.R - b.L, b.B - b.T));
        if (show)
        {
            bool light = Look.Light("SystemUsesLightTheme");
            int h = b.B - b.T;
            string state = t.L + "," + b.T + "," + h + "," + light + "," + hover + "," + Cores.Stamp + ",";
            foreach (Item i in Items()) state += i.Glyph + i.Text + i.Dim + i.Low + i.Bolt;
            if (state != drawn)
            {
                using (Bitmap img = Draw(Items(), h, k, light, hover)) Push(img, t.L - img.Width, b.T);
                drawn = state;
            }
        }
        if (show != shown) { ShowWindow(Handle, show ? 8 : 0); shown = show; } // 8: mostra sem tirar o foco
    }

    public static bool FullScreen(Rectangle bar)
    {
        IntPtr f = GetForegroundWindow();
        Rect r;
        if (f == IntPtr.Zero || f == GetShellWindow() || !GetWindowRect(f, out r)) return false;
        Rectangle s = Screen.FromRectangle(bar).Bounds;
        if (r.L > s.Left || r.T > s.Top || r.R < s.Right || r.B < s.Bottom) return false;
        System.Text.StringBuilder c = new System.Text.StringBuilder(64);
        GetClassNameW(f, c, 64);
        string n = c.ToString(); // area de trabalho, menu Iniciar e alternador tambem cobrem a tela
        return n != "WorkerW" && n != "Progman" && n != "Windows.UI.Core.CoreWindow" && n != "XamlExplorerHostIslandWindow";
    }

    public class Item { public string Glyph, Text; public bool Dim, Low, Bolt; }

    List<Item> Items() { return Items(mouse, audio); }

    public static List<Item> Items(Reading r, List<Device> devices)
    {
        List<Item> list = new List<Item>();
        if (r != null)
            list.Add(new Item { Glyph = "", Text = r.Percent + "%", Dim = r.Stale, Bolt = r.Charging, Low = !r.Charging && !r.Stale && r.Percent <= 15 });
        foreach (Device a in devices)
            if (a.Percent >= 0)
                list.Add(new Item { Glyph = a.Glyph, Text = a.Percent + "%", Dim = a.Stale, Bolt = a.Charging, Low = !a.Charging && !a.Stale && a.Percent <= 15 });
        if (list.Count == 0) list.Add(new Item { Glyph = "\uE962", Text = "", Dim = true }); // so o icone, para ainda dar acesso ao menu
        return list;
    }

    Bitmap Draw(List<Item> items, int h, float k, bool light, bool hover) { return Draw(items, h, k, light, hover, textFont, iconFont); }

    public static Bitmap Draw(List<Item> items, int h, float k, bool light, bool hover, string textFont, string iconFont)
    {
        int pad = (int)Math.Round(8 * k), icon = (int)Math.Round(16 * k), gap = (int)Math.Round(5 * k), between = (int)Math.Round(12 * k), boltW = (int)Math.Round(11 * k);
        StringFormat sf = StringFormat.GenericTypographic;
        using (Font text = new Font(textFont, 12 * k, GraphicsUnit.Pixel))
        using (Font glyph = new Font(iconFont, icon, GraphicsUnit.Pixel))
        using (Font bolt = new Font(iconFont, 10 * k, GraphicsUnit.Pixel))
        {
            int[] tw = new int[items.Count];
            int w = pad * 2 + between * (items.Count - 1);
            using (Bitmap one = new Bitmap(1, 1))
            using (Graphics m = Graphics.FromImage(one))
            {
                m.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int i = 0; i < items.Count; i++)
                {
                    tw[i] = items[i].Text == "" ? 0 : (int)Math.Ceiling(m.MeasureString(items[i].Text, text, PointF.Empty, sf).Width);
                    w += icon + (tw[i] > 0 ? gap + tw[i] : 0) + (items[i].Bolt ? boltW : 0);
                }
            }
            Bitmap img = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(img))
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // alfa 1: invisivel, mas recebe o clique
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (hover)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath p = Flyout.Round(new RectangleF(1, 2 * k, w - 2, h - 4 * k), 4 * k))
                    using (SolidBrush b = new SolidBrush(light ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(22, 255, 255, 255)))
                        g.FillPath(b, p);
                }
                int x = pad;
                for (int i = 0; i < items.Count; i++)
                {
                    Item it = items[i];
                    Color c = it.Low ? Cores.Or(Cores.Low, light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 153, 164))
                        : Cores.Or(Cores.Text, light ? Color.FromArgb(27, 27, 27) : Color.White);
                    if (it.Dim) c = Color.FromArgb(130, c);
                    using (SolidBrush b = new SolidBrush(c))
                    {
                        Put(g, it.Glyph, glyph, b, x, h);
                        x += icon + gap;
                        Put(g, it.Text, text, b, x, h);
                        x += tw[i];
                        if (it.Bolt) { Put(g, "", bolt, b, x + (int)Math.Round(2 * k), h); x += boltW; }
                    }
                    x += between;
                }
            }
            return img;
        }
    }

    static void Put(Graphics g, string s, Font f, Brush b, int x, int h)
    {
        float lh = g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Height;
        g.DrawString(s, f, b, x, (int)Math.Round((h - lh) / 2), StringFormat.GenericTypographic);
    }

    void Push(Bitmap img, int x, int y)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = img.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, bmp);
        Pt pos = new Pt { X = x, Y = y }, from = new Pt();
        Size size = img.Size;
        Blend blend = new Blend { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref from, 0, ref blend, 2);
        SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        Bounds = new Rectangle(x, y, size.Width, size.Height);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0021: m.Result = (IntPtr)3; return; // WM_MOUSEACTIVATE: nao tira o foco de ninguem
            case 0x0200: // WM_MOUSEMOVE
                if (!hover)
                {
                    hover = true;
                    Track t = new Track { Flags = 2, Hwnd = Handle };
                    t.Size = Marshal.SizeOf(t);
                    TrackMouseEvent(ref t);
                    Place();
                }
                break;
            case 0x02A3: hover = false; Place(); break; // WM_MOUSELEAVE
            case 0x0202: if (LeftClick != null) LeftClick(); break;
            case 0x0205: if (RightClick != null) RightClick(); break;
        }
        base.WndProc(ref m);
    }
}
