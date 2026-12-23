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
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent cb, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);

    const string Key = @"HKEY_CURRENT_USER\Software\BateriaMouse";
    readonly Timer follow = new Timer();
    readonly Timer guard = new Timer(); // o jogo as vezes passa por cima: volta para a frente em ate 50 ms
    readonly WinEvent onEvent;          // guardado para o coletor de lixo nao apagar
    readonly IntPtr hook;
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
        p.Caption = "Battery Control (jogos)";
        p.Style = unchecked((int)0x80000000);                 // WS_POPUP
        p.ExStyle = 0x80000 | 0x20 | 0x8000000 | 0x80 | 0x8;  // LAYERED, TRANSPARENT (clique atravessa), NOACTIVATE, TOOLWINDOW, TOPMOST
        CreateHandle(p);
        follow.Interval = 250;
        follow.Tick += delegate { Place(); };
        follow.Start();
        guard.Interval = 50;
        guard.Tick += delegate { if (shown && Covered()) Raise(); };
        guard.Start();
        // Troca de janela da frente ou mudanca de ordem: confere na hora, sem esperar o relogio.
        onEvent = delegate(IntPtr hk, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (ev == 3) Place(); // EVENT_SYSTEM_FOREGROUND
            else if (shown && obj == 0 && Covered()) Raise(); // EVENT_OBJECT_REORDER
        };
        hook = SetWinEventHook(3, 3, IntPtr.Zero, onEvent, 0, 0, 0);
        hookOrder = SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, onEvent, 0, 0, 0);
    }

    readonly IntPtr hookOrder;

    // Alguma janela visivel acima da sobreposicao, tapando ela? (GW_HWNDPREV sobe na pilha ate o topo)
    bool Covered()
    {
        Rect me;
        if (!GetWindowRect(Handle, out me)) return false;
        for (IntPtr h = GetWindow(Handle, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
        {
            Rect r;
            if (IsWindowVisible(h) && GetWindowRect(h, out r) && r.L < me.R && r.R > me.L && r.T < me.B && r.B > me.T) return true;
        }
        return false;
    }

    void Raise() { SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); } // TOPMOST sem mover nem ativar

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

    public void Close()
    {
        follow.Stop(); guard.Stop();
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        if (hookOrder != IntPtr.Zero) UnhookWinEvent(hookOrder);
        DestroyHandle();
    }

    // Tela cheia exclusiva: o jogo e dono da tela e o Windows pode nao mostrar janela nenhuma por cima.
    // Aparecer ai exigiria entrar no processo do jogo, e o anti-cheat pune isso. Entao so avisa, ao sair do jogo.
    public event Action<string> ExclusiveSeen;
    int exclusiveTicks;
    string exclusiveGame;

    void WatchExclusive(bool show, IntPtr front)
    {
        int state;
        if (show)
        {
            if (SHQueryUserNotificationState(out state) != 0 || state != 3) return; // QUNS_RUNNING_D3D_FULL_SCREEN
            if (++exclusiveTicks == 20) // uns 5 segundos: ignora so a troca de tela
            {
                System.Text.StringBuilder t = new System.Text.StringBuilder(80);
                GetWindowText(front, t, 80);
                exclusiveGame = t.Length > 0 ? t.ToString() : "O jogo";
            }
            return;
        }
        exclusiveTicks = 0;
        if (exclusiveGame == null) return;
        string game = exclusiveGame;
        exclusiveGame = null;
        if (ExclusiveSeen != null) ExclusiveSeen(game);
    }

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
            if (Covered()) Raise(); // o jogo tambem fica "sempre acima"
        }
        if (show != shown) { ShowWindow(Handle, show ? 4 : 0); shown = show; } // 4: mostra sem ativar
        WatchExclusive(show, front);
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
