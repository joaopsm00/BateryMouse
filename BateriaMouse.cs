// Bateria do mouse Redragon M816-STD na bandeja do Windows (Bluetooth, 2.4 GHz e cabo).
// Compilar: compilar.ps1 (usa o csc.exe que ja vem com o Windows, C# 5).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;


class Reading
{
    public string Name = "Redragon M816-STD";
    public int Percent = -1;
    public bool Charging;
    public string Link;      // "Bluetooth", "2.4 GHz", "Cabo"
    public DateTime When;
    public bool Stale;       // o mouse nao respondeu agora (dormindo); e a ultima leitura
}

enum Kind { Headphones, Speaker, Keyboard, Mouse }

// Qualquer aparelho Bluetooth alem do mouse principal.
class Device
{
    public string Name, Address;
    public int Percent = -1; // -1: conectado, mas nao informa a bateria
    public Kind Kind;
    public bool Charging, Stale;    // Stale: nao respondeu agora
    public string Link = "Bluetooth";
    public DateTime When;
    public string Glyph
    {
        get
        {
            switch (Kind)
            {
                case Kind.Speaker: return "\uE7F5";
                case Kind.Keyboard: return "\uE765";
                case Kind.Mouse: return "\uE962";
                default: return "\uE7F6";
            }
        }
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct PropKey { public Guid Id; public uint Pid; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HidCaps
    {
        public ushort Usage, UsagePage, InputLen, OutputLen, FeatureLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_ID_List_SizeW(out uint len, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_ID_ListW(string filter, char[] buf, uint len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_DevNode_PropertyW(uint node, ref PropKey key, out uint type, byte[] buf, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_Interface_List_SizeW(out uint len, ref Guid cls, string id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, char[] buf, uint len, uint flags);

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
}

static class Mouse
{
    const string BtVidPid = "VID&0225A7_PID&FA6C"; // M816-STD em Bluetooth
    const string UsbCable = "vid_3554&pid_f511";
    const string UsbDongle = "vid_3554&pid_f5d5";

    static readonly Native.PropKey BatteryKey = new Native.PropKey { Id = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Pid = 2 };
    static readonly Native.PropKey ConnectedKey = new Native.PropKey { Id = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), Pid = 15 };

    static readonly Native.PropKey NameKey = new Native.PropKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
    static readonly Native.PropKey ClassKey = new Native.PropKey { Id = new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), Pid = 10 };

    static readonly Native.PropKey DeviceClassKey = new Native.PropKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 9 };

    // Receptor usado por varias marcas (Ajazz AJ139/AJ159/AJ179, Leobog GM2, Inphic...).
    // No cabo os mesmos mouses usam os tres primeiros codigos; o cabo vem antes do receptor.
    static readonly string[] SharedDongles = { "vid_248a&pid_5c2e", "vid_248a&pid_5d2e", "vid_248a&pid_5e2e", "vid_249a&pid_5c2f", "vid_248a&pid_5c2f" };

    // Aparelhos lidos aqui; os outros ficam com o Detector.
    public static bool HandledHere(string path)
    {
        return path.Contains(UsbCable) || path.Contains(UsbDongle) || Array.Exists(SharedDongles, delegate(string d) { return path.Contains(d); });
    }

    public static bool DonglePresent;
    public static string DongleName; // nome do mouse que usa o receptor plugado

    // O mouse so usa um modo por vez. Cabo primeiro; Bluetooth antes do receptor,
    // porque o receptor continua plugado mesmo com o mouse em outro modo.
    // Chamado a cada segundo: conexao e Bluetooth sao consultas locais ao Windows. A pergunta
    // por USB chega ate o mouse, entao so e feita quando algo muda ou de tempos em tempos.
    public static Reading Read(StringBuilder log, bool force)
    {
        List<string> hid = HidPaths();
        bool cable = hid.Exists(delegate(string p) { return p.Contains(UsbCable); });
        bool own = hid.Exists(delegate(string p) { return p.Contains(UsbDongle); });
        string shared = Array.Find(SharedDongles, delegate(string d) { return hid.Exists(delegate(string p) { return p.Contains(d); }); });
        DonglePresent = own || shared != null;
        DongleName = own || shared == null ? new Reading().Name : SharedName;
        Reading bt = ReadBluetooth(log);
        string seen = cable + "|" + own + "|" + shared + "|" + (bt != null);
        if (force || seen != usbSeen || DateTime.Now >= nextUsb)
        {
            usb = ReadUsb(hid, UsbCable, "Cabo", log);
            if (usb == null && bt == null) usb = ReadUsb(hid, UsbDongle, "2.4 GHz", log);
            if (usb == null && bt == null && shared != null) usb = ReadShared(hid, shared, log);
            usbSeen = seen;
            nextUsb = DateTime.Now.AddSeconds(usb != null ? 15 : 3);
        }
        return usb ?? bt;
    }

    static Reading usb;
    static string usbSeen;
    static DateTime nextUsb;

    public static List<Device> ReadDevices(StringBuilder log)
    {
        List<Device> all = ReadInputs(log);
        all.AddRange(ReadAudio(log));
        return all;
    }

    // ---------- Teclados e outros mouses Bluetooth ----------
    static List<Device> ReadInputs(StringBuilder log)
    {
        List<Device> found = new List<Device>();
        List<string> hid = null;
        foreach (string dev in DeviceIds("BTHLE"))
        {
            int i = dev.IndexOf(@"\DEV_", StringComparison.OrdinalIgnoreCase);
            byte[] con = i < 0 ? null : Prop(dev, ConnectedKey);
            if (con == null || con[0] == 0) continue;
            string addr = dev.Substring(i + 5).Split('\\')[0];
            if (hid == null) { hid = DeviceIds("HID"); hid.Sort(StringComparer.OrdinalIgnoreCase); }
            // Muitos mouses tambem se declaram teclado (macros) e vice-versa; a primeira colecao diz o que ele e.
            string first = hid.Find(delegate(string h) { return h.IndexOf("_" + addr, StringComparison.OrdinalIgnoreCase) >= 0; });
            byte[] cls = first == null ? null : Prop(first, DeviceClassKey);
            string kind = cls == null ? "" : Encoding.Unicode.GetString(cls).TrimEnd('\0');
            if (kind != "Mouse" && kind != "Keyboard") continue; // celular, relogio etc.
            Device a = new Device { Address = addr, Kind = kind == "Mouse" ? Kind.Mouse : Kind.Keyboard };
            byte[] name = Prop(dev, NameKey), bat = Prop(dev, BatteryKey);
            a.Name = name != null ? Encoding.Unicode.GetString(name).TrimEnd('\0') : a.Kind == Kind.Mouse ? "Mouse Bluetooth" : "Teclado Bluetooth";
            if (bat != null && bat[0] <= 100) a.Percent = bat[0];
            bool main = first.IndexOf(BtVidPid, StringComparison.OrdinalIgnoreCase) >= 0;
            Log(log, a.Kind + ": " + a.Name + " bateria=" + (a.Percent < 0 ? "nao informa" : a.Percent.ToString()) + (main ? " (principal)" : ""));
            if (!main) found.Add(a);
        }
        return found;
    }

    // ---------- Fones e caixas Bluetooth ----------
    static List<Device> ReadAudio(StringBuilder log)
    {
        List<Device> found = new List<Device>();
        List<string> ids = DeviceIds("BTHENUM");
        foreach (string dev in ids)
        {
            int i = dev.IndexOf(@"\DEV_", StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;
            string addr = dev.Substring(i + 5).Split('\\')[0];
            byte[] con = Prop(dev, ConnectedKey);
            if (con == null || con[0] == 0) continue;
            bool audio = false;
            byte[] bat = Prop(dev, BatteryKey);
            foreach (string svc in ids)
            {
                if (svc.IndexOf("&" + addr + "_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool handsFree = svc.IndexOf("{0000111E-", StringComparison.OrdinalIgnoreCase) >= 0;
                if (handsFree || svc.IndexOf("{0000110B-", StringComparison.OrdinalIgnoreCase) >= 0) audio = true;
                if (handsFree && bat == null) bat = Prop(svc, BatteryKey); // o perfil de chamadas e quem traz a bateria
            }
            if (!audio) continue;
            Device a = new Device { Address = addr, Name = "Fone Bluetooth" };
            byte[] name = Prop(dev, NameKey), cod = Prop(dev, ClassKey);
            if (name != null) a.Name = Encoding.Unicode.GetString(name).TrimEnd('\0');
            if (cod != null && cod.Length >= 4) if (((BitConverter.ToUInt32(cod, 0) >> 2) & 0x3F) == 5) a.Kind = Kind.Speaker;
            if (bat != null && bat[0] <= 100) a.Percent = bat[0];
            Log(log, "Audio: " + a.Name + " bateria=" + (a.Percent < 0 ? "nao informa" : a.Percent.ToString()));
            found.Add(a);
        }
        if (found.Count == 0) Log(log, "Audio: nenhum conectado");
        return found;
    }

    static List<string> Split(char[] buf)
    {
        return new List<string>(new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries));
    }

    static void Log(StringBuilder log, string s) { if (log != null) log.AppendLine(s); }

    // ---------- Bluetooth: o Windows ja le a bateria ----------
    static Reading ReadBluetooth(StringBuilder log)
    {
        string addr = null;
        foreach (string id in DeviceIds("BTHLEDevice"))
        {
            int i = id.IndexOf(BtVidPid, StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;
            string part = id.Substring(i).Split('\\')[0];
            addr = part.Substring(part.LastIndexOf('_') + 1);
            foreach (string dev in DeviceIds("BTHLE"))
            {
                if (dev.IndexOf("DEV_" + addr, StringComparison.OrdinalIgnoreCase) < 0) continue;
                byte[] con = Prop(dev, ConnectedKey), bat = Prop(dev, BatteryKey);
                bool connected = con != null && con.Length > 0 && con[0] != 0;
                Log(log, "Bluetooth: conectado=" + connected + " bateria=" + (bat == null ? "?" : bat[0].ToString()));
                if (connected && bat != null && bat.Length > 0 && bat[0] <= 100)
                    return new Reading { Percent = bat[0], Link = "Bluetooth", When = DateTime.Now };
                break;
            }
        }
        if (addr == null) Log(log, "Bluetooth: mouse nao pareado");
        return null;
    }

    static List<string> DeviceIds(string enumerator)
    {
        uint len;
        const uint flags = 0x1 | 0x100; // por enumerador, so presentes
        if (Native.CM_Get_Device_ID_List_SizeW(out len, enumerator, flags) != 0 || len == 0) return new List<string>();
        char[] buf = new char[len];
        if (Native.CM_Get_Device_ID_ListW(enumerator, buf, len, flags) != 0) return new List<string>();
        return Split(buf);
    }

    public static byte[] Prop(string id, Native.PropKey key)
    {
        uint node, type, size = 512;
        if (Native.CM_Locate_DevNodeW(out node, id, 0) != 0) return null;
        byte[] buf = new byte[size];
        if (Native.CM_Get_DevNode_PropertyW(node, ref key, out type, buf, ref size, 0) != 0 || size == 0) return null;
        Array.Resize(ref buf, (int)size);
        return buf;
    }

    // ---------- Cabo e 2.4 GHz: pergunta ao mouse pelo canal HID do fabricante ----------
    public static List<string> HidPaths()
    {
        Guid g; uint len;
        Native.HidD_GetHidGuid(out g);
        if (Native.CM_Get_Device_Interface_List_SizeW(out len, ref g, null, 0) != 0) return new List<string>();
        char[] buf = new char[len];
        if (Native.CM_Get_Device_Interface_ListW(ref g, null, buf, len, 0) != 0) return new List<string>();
        return Split(buf).ConvertAll(delegate(string s) { return s.ToLowerInvariant(); });
    }

    static Reading ReadUsb(List<string> all, string vidPid, string link, StringBuilder log)
    {
        List<string> paths = all.FindAll(delegate(string p) { return p.Contains(vidPid); });
        Log(log, link + ": " + (paths.Count == 0 ? "nao conectado" : paths.Count + " interfaces HID"));
        List<FileStream> inputs = new List<FileStream>(), outputs = new List<FileStream>(), opened = new List<FileStream>();
        try
        {
            foreach (string p in paths)
            {
                Native.HidCaps c;
                using (SafeFileHandle q = Native.CreateFileW(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    IntPtr pre;
                    if (q.IsInvalid || !Native.HidD_GetPreparsedData(q, out pre)) continue;
                    Native.HidP_GetCaps(pre, out c);
                    Native.HidD_FreePreparsedData(pre);
                }
                Log(log, string.Format("  pagina={0:X4} uso={1:X4} in={2} out={3} feat={4}", c.UsagePage, c.Usage, c.InputLen, c.OutputLen, c.FeatureLen));
                if (c.UsagePage < 0xFF00 || (c.InputLen != 17 && c.OutputLen != 17)) continue;
                SafeFileHandle h = Native.CreateFileW(p, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                if (h.IsInvalid) { Log(log, "  nao abriu, erro " + Marshal.GetLastWin32Error()); h.Dispose(); continue; }
                FileStream fs = new FileStream(h, FileAccess.ReadWrite, 1, true);
                opened.Add(fs);
                if (c.InputLen == 17) inputs.Add(fs);
                if (c.OutputLen == 17) outputs.Add(fs);
            }
            if (inputs.Count == 0) return null;
            foreach (FileStream o in outputs)
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Reading r = Ask(o, inputs, link, log);
                    if (r != null) return r;
                }
        }
        catch (Exception e) { Log(log, "  erro: " + e.Message); }
        finally { foreach (FileStream f in opened) try { f.Dispose(); } catch { } }
        return null;
    }

    // ---------- Receptor 2.4 GHz compartilhado ----------
    // Canal 2, relatorios de 32 bytes sem id. 0x12 diz se o mouse esta acordado e 0x10 traz a bateria;
    // dormindo, o receptor repete a ultima resposta que tinha.
    const string SharedName = "Mouse sem fio";

    static Reading ReadShared(List<string> all, string vidPid, StringBuilder log)
    {
        string path = all.Find(delegate(string p) { return p.Contains(vidPid + "&mi_02"); });
        Log(log, "Receptor " + vidPid + ": " + (path == null ? "sem o canal da bateria" : "encontrado"));
        if (path == null) return null;
        SafeFileHandle h = Native.CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) { Log(log, "  nao abriu, erro " + Marshal.GetLastWin32Error()); h.Dispose(); return null; }
        try
        {
            using (FileStream fs = new FileStream(h, FileAccess.ReadWrite, 1, true))
            {
                byte[] awake = AskShared(fs, 0x12, log);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Reading r = ParseShared(AskShared(fs, 0x10, log), awake);
                    if (r != null) { if (!vidPid.EndsWith("5c2f")) r.Link = "Cabo"; return r; }
                }
            }
        }
        catch (Exception e) { Log(log, "  erro: " + e.Message); }
        return null;
    }

    static byte[] AskShared(FileStream fs, byte command, StringBuilder log)
    {
        byte[] cmd = new byte[33]; // cmd[0] e o id do relatorio: 0
        cmd[1] = command;
        IAsyncResult w = fs.BeginWrite(cmd, 0, 33, null, null);
        if (!w.AsyncWaitHandle.WaitOne(800)) throw new IOException("o receptor nao aceitou a pergunta");
        fs.EndWrite(w);
        DateTime end = DateTime.Now.AddMilliseconds(500);
        while (true)
        {
            byte[] buf = new byte[33];
            if (sharedRead == null || sharedStream != fs)
            {
                sharedStream = fs; sharedBuf = buf;
                sharedRead = fs.BeginRead(buf, 0, 33, null, null);
            }
            int left = (int)(end - DateTime.Now).TotalMilliseconds;
            if (left <= 0 || !sharedRead.AsyncWaitHandle.WaitOne(left)) { Log(log, "  " + command.ToString("X2") + ": sem resposta"); return null; }
            IAsyncResult ar = sharedRead;
            sharedRead = null;
            int n = fs.EndRead(ar);
            Log(log, "  " + command.ToString("X2") + ": " + BitConverter.ToString(sharedBuf, 0, n));
            if (n == 33 && sharedBuf[1] == command) return sharedBuf; // outra coisa: resposta atrasada
        }
    }

    // Leitura que ficou esperando entre uma pergunta e outra.
    static IAsyncResult sharedRead;
    static FileStream sharedStream;
    static byte[] sharedBuf;

    static Reading ParseShared(byte[] b, byte[] awake)
    {
        if (b == null || b.Length != 33 || b[1] != 0x10) return null;
        int sum = 0;
        for (int i = 5; i < 32; i++) sum += b[i];
        if ((byte)sum != b[32] || b[14] < 1 || b[14] > 100) return null;
        return new Reading
        {
            Name = SharedName, Percent = b[14], Charging = (b[13] & 1) == 1, Link = "2.4 GHz", When = DateTime.Now,
            Stale = awake != null && awake[1] == 0x12 && awake[3] == 0xFF
        };
    }

    // Para o diagnostico: aparelhos USB que o app ainda nao conhece.
    public static void LogUnknown(StringBuilder log)
    {
        foreach (string p in HidPaths())
        {
            int i = p.IndexOf("vid_");
            if (i < 0 || p.Contains(UsbCable) || p.Contains(UsbDongle)) continue;
            Native.HidCaps c;
            using (SafeFileHandle q = Native.CreateFileW(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pre;
                if (q.IsInvalid || !Native.HidD_GetPreparsedData(q, out pre)) continue;
                Native.HidP_GetCaps(pre, out c);
                Native.HidD_FreePreparsedData(pre);
            }
            lock (log) log.AppendLine(string.Format("USB: {0} pagina={1:X4} uso={2:X4} in={3} out={4} feat={5}",
                p.Substring(i).Split('#')[0], c.UsagePage, c.Usage, c.InputLen, c.OutputLen, c.FeatureLen));
        }
    }

    static Reading Ask(FileStream output, List<FileStream> inputs, string link, StringBuilder log)
    {
        // Pacote de 17 bytes: id 08, comando 04 (bateria), zeros, soma de verificacao.
        byte[] cmd = new byte[17];
        cmd[0] = 0x08; cmd[1] = 0x04; cmd[16] = Checksum(cmd);

        Reading result = null;
        object gate = new object();
        ManualResetEvent done = new ManualResetEvent(false);
        foreach (FileStream input in inputs)
        {
            FileStream s = input;
            byte[] buf = new byte[17];
            AsyncCallback cb = null;
            cb = delegate(IAsyncResult ar)
            {
                try
                {
                    int n = s.EndRead(ar);
                    lock (gate)
                    {
                        if (done.WaitOne(0)) return;
                        Log(log, "  resposta: " + BitConverter.ToString(buf, 0, n));
                        if (n == 17 && buf[0] == 0x08 && buf[1] == 0x04 && buf[2] == 0
                            && buf[16] == Checksum(buf) && buf[6] <= 100 && (buf[6] > 0 || buf[8] > 0))
                        {
                            result = new Reading { Percent = buf[6], Charging = buf[7] == 1, Link = link, When = DateTime.Now };
                            done.Set();
                            return;
                        }
                    }
                    s.BeginRead(buf, 0, 17, cb, null);
                }
                catch { } // dispositivo removido ou leitura cancelada ao fechar
            };
            s.BeginRead(buf, 0, 17, cb, null);
        }
        Log(log, "  pergunta: " + BitConverter.ToString(cmd));
        IAsyncResult w = output.BeginWrite(cmd, 0, 17, null, null);
        if (w.AsyncWaitHandle.WaitOne(800)) output.EndWrite(w);
        done.WaitOne(800);
        lock (gate) { done.Set(); return result; }
    }

    static byte Checksum(byte[] b)
    {
        int s = 0;
        for (int i = 0; i < 16; i++) s += b[i];
        return (byte)(0x55 - s);
    }
}

static class Look
{
    public static bool Light(string name)
    {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 0);
        return v is int && (int)v == 1;
    }

    // Icone de reserva na bandeja (avisos, ou se a faixa nao puder aparecer).
    public static Bitmap Glyph(int size, bool light)
    {
        Bitmap bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp))
        using (Font f = new Font(Flyout.Pick("Segoe Fluent Icons", "Segoe MDL2 Assets"), size, GraphicsUnit.Pixel))
        using (SolidBrush b = new SolidBrush(light ? Color.FromArgb(27, 27, 27) : Color.White))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString("\uE962", f, b, 0, 0, StringFormat.GenericTypographic);
        }
        return bmp;
    }
}

class App : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BateriaMouse";
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Flyout flyout = new Flyout();
    readonly Strip strip = new Strip();
    readonly Overlay overlay = new Overlay();
    DateTime trayUntil; // a bandeja so aparece enquanto ha um aviso na tela
    readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer soon = new System.Windows.Forms.Timer();
    Reading last;
    List<Device> devices = new List<Device>();
    readonly LowBattery low = new LowBattery();
    string drawn;
    bool busy, again;
    Reading saved; // ultima leitura boa, guardada entre uma abertura e outra

    App()
    {
        ShowInTaskbar = false;
        IntPtr force = Handle; // janela oculta: recebe avisos de dispositivo e traz a thread da interface

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Atualizar agora", null, delegate { RefreshNow(true); });
        ToolStripMenuItem auto = new ToolStripMenuItem("Iniciar com o Windows");
        auto.Click += delegate { SetAutoStart(!AutoStart()); };
        menu.Items.Add(auto);
        ToolStripMenuItem games = new ToolStripMenuItem("Mostrar em jogos de tela cheia");
        games.Click += delegate { Overlay.Enabled = !Overlay.Enabled; };
        menu.Items.Add(games);
        ToolStripMenuItem where = new ToolStripMenuItem("Posição nos jogos");
        for (int i = 0; i < Overlay.Corners.Length; i++)
        {
            int c = i;
            ToolStripMenuItem option = new ToolStripMenuItem(Overlay.Corners[i]);
            option.Click += delegate { Overlay.Corner = c; Overlay.Enabled = true; };
            where.DropDownItems.Add(option);
        }
        where.DropDownOpening += delegate
        {
            for (int i = 0; i < where.DropDownItems.Count; i++) ((ToolStripMenuItem)where.DropDownItems[i]).Checked = i == Overlay.Corner;
        };
        menu.Items.Add(where);
        ToolStripMenuItem sound = new ToolStripMenuItem("Som de bateria baixa");
        sound.Click += delegate { Som.Enabled = !Som.Enabled; if (Som.Enabled) Som.Play(); }; // ao ligar, toca para voce conhecer
        menu.Items.Add(sound);
        menu.Items.Add("Personalizar cores…", null, delegate { ColorsWindow.ShowOne(); });
        Cores.Changed += delegate { flyout.Invalidate(true); };
        menu.Items.Add("Salvar diagnóstico", null, delegate { SaveDiag(); });
        menu.Items.Add("Procurar atualização (versão " + Updater.Version + ")", null, delegate { CheckUpdate(true); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, delegate { tray.Visible = false; strip.Close(); overlay.Close(); Application.Exit(); });
        menu.Opening += delegate { auto.Checked = AutoStart(); games.Checked = Overlay.Enabled; sound.Checked = Som.Enabled; };
        MenuLook.Apply(menu);
        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            // O clique no icone ja fechou o painel ao tirar o foco dele; nao reabrir.
            if ((DateTime.Now - flyout.HiddenAt).TotalMilliseconds < 300) return;
            flyout.ShowNearTray();
            RefreshNow(true);
        };
        strip.LeftClick += delegate
        {
            if (flyout.Visible) { flyout.Conceal(); return; }
            flyout.ShowNearTray();
            RefreshNow(true);
        };
        strip.RightClick += delegate
        {
            flyout.Conceal();
            menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
            Native.SetForegroundWindow(menu.Handle); // para fechar ao clicar fora
        };

        if (AutoStart()) SetAutoStart(true); // corrige o caminho se o .exe mudou de pasta
        saved = LoadLast();
        Update(null);
        poll.Interval = 1000;
        poll.Tick += delegate { if (!busy) RefreshNow(false); };
        poll.Start();
        tray.BalloonTipClicked += delegate { if (pending != null) Offer(pending); };
        if (JustUpdated) Notify("Battery Control atualizado", "Agora na versão " + Updater.Version + ".", ToolTipIcon.Info);
        // Uma olhada por dia, 30 s depois de abrir, sem atrapalhar: so avisa.
        System.Windows.Forms.Timer later = new System.Windows.Forms.Timer { Interval = 30000 };
        later.Tick += delegate
        {
            later.Stop();
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\BateriaMouse", "UltimaVerificacao", null);
            long t;
            if (v is string && long.TryParse((string)v, out t) && (DateTime.Now - new DateTime(t)).TotalHours < 20) return;
            CheckUpdate(false);
        };
        later.Start();
        soon.Interval = 400;
        soon.Tick += delegate { soon.Stop(); RefreshNow(true); };
        SystemEvents.UserPreferenceChanged += delegate { BeginInvoke((Action)delegate { Update(last); }); };
        RefreshNow(true);
    }

    protected override void SetVisibleCore(bool v) { base.SetVisibleCore(false); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0219) { soon.Stop(); soon.Start(); Detector.Wake(); } // WM_DEVICECHANGE
        base.WndProc(ref m);
    }

    void SaveLast(Reading r)
    {
        bool same = saved != null && saved.Percent == r.Percent && (r.When - saved.When).TotalMinutes < 5;
        if (same) return;
        saved = r;
        try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\BateriaMouse", "Ultima", r.Percent + "|" + r.When.Ticks); } catch { }
    }

    static Reading LoadLast()
    {
        string[] v = ((Registry.GetValue(@"HKEY_CURRENT_USER\Software\BateriaMouse", "Ultima", null) as string) ?? "").Split('|');
        int percent; long ticks;
        if (v.Length != 2 || !int.TryParse(v[0], out percent) || !long.TryParse(v[1], out ticks)) return null;
        if (percent < 0 || percent > 100 || ticks < 0 || ticks > DateTime.Now.Ticks) return null;
        return new Reading { Percent = percent, When = new DateTime(ticks) };
    }

    void RefreshNow(bool force)
    {
        if (busy) { again |= force; return; }
        busy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Reading r = null;
            List<Device> a = new List<Device>();
            try { r = Mouse.Read(null, force); } catch { }
            try { a = Mouse.ReadDevices(null); } catch { }
            a.AddRange(Detector.Snapshot());
            bool dongle = Mouse.DonglePresent;
            try
            {
                BeginInvoke((Action)delegate
                {
                    busy = false;
                    // Receptor plugado e mouse calado: esta dormindo. Mostra a ultima leitura, apagada.
                    if (r != null && r.Stale) { if (saved != null) r.When = saved.When; }
                    else if (r != null) SaveLast(r);
                    else if (dongle && saved != null)
                        r = new Reading { Name = Mouse.DongleName, Percent = saved.Percent, Link = "2.4 GHz", When = saved.When, Stale = true };
                    // Sem o M816, outro mouse assume o lugar principal; de preferencia um que esteja respondendo.
                    Device other = r != null ? null : a.Find(delegate(Device d) { return d.Kind == Kind.Mouse && d.Percent >= 0 && !d.Stale; })
                        ?? a.Find(delegate(Device d) { return d.Kind == Kind.Mouse && d.Percent >= 0; });
                    if (other != null)
                    {
                        a.Remove(other);
                        r = new Reading { Name = other.Name, Percent = other.Percent, Charging = other.Charging, Stale = other.Stale, Link = other.Link, When = other.Link == "Bluetooth" ? DateTime.Now : other.When };
                    }
                    devices = a;
                    Update(r);
                    if (again) { again = false; RefreshNow(true); }
                });
            }
            catch (InvalidOperationException) { } // app fechando
        });
    }

    void Update(Reading r)
    {
        last = r;
        flyout.SetData(r, devices);
        strip.SetData(r, devices);
        overlay.SetData(r, devices);
        WidgetLink.Send(r, devices);
        WarnDevices();

        string tip = r == null ? "Mouse não encontrado"
            : "Mouse: " + r.Percent + "%" + (r.Charging ? " (carregando)" : r.Stale ? " (sem resposta)" : "");
        foreach (Device a in devices) if (a.Percent >= 0) tip += "\n" + a.Name + ": " + a.Percent + "%";
        if (tip.Length > 63) tip = tip.Substring(0, 62) + "…"; // limite do Windows
        if (tray.Text != tip) tray.Text = tip;

        int size = SystemInformation.SmallIconSize.Width;
        bool light = Look.Light("SystemUsesLightTheme");
        string look = size + "|" + light;
        if (look != drawn) { drawn = look; SetIcon(Look.Glyph(size, light)); }
        bool needTray = !strip.Active || DateTime.Now < trayUntil;
        if (tray.Visible != needTray) tray.Visible = needTray;

        if (r == null || r.Stale) return;
        if (low.Check("mouse", r.Percent, r.Charging))
            Warn("Bateria do mouse baixa", "Restam " + r.Percent + "%. Conecte o cabo para carregar.");
    }

    public static bool JustUpdated;
    Updater.Info pending; // versao nova avisada, esperando o clique

    void CheckUpdate(bool manual)
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            Updater.Info info = null;
            string error = null;
            try { info = Updater.Latest(); }
            catch (Exception e) { error = e.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (error == null) try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\BateriaMouse", "UltimaVerificacao", DateTime.Now.Ticks.ToString()); } catch { }
                    if (error != null) { if (manual) MessageBox.Show("Não deu para verificar agora: " + error, "Battery Control", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    if (!Updater.Newer(info))
                    {
                        if (manual) MessageBox.Show("Você já tem a versão mais nova (" + Updater.Version + ").", "Battery Control", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    pending = info;
                    if (manual) Offer(info);
                    else Notify("Versão " + info.Version + " disponível", "Clique aqui para atualizar.", ToolTipIcon.Info);
                });
            }
            catch (InvalidOperationException) { } // app fechando
        });
    }

    void Offer(Updater.Info info)
    {
        string text = "A versão " + info.Version + " está disponível. Você tem a " + Updater.Version + "."
            + (info.Notes.Length > 0 ? "\n\nNovidades:\n" + info.Notes : "") + "\n\nAtualizar agora? O app fecha e abre de novo sozinho.";
        if (MessageBox.Show(text, "Battery Control", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Cursor = Cursors.WaitCursor;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string error = null;
            try { Updater.Install(info); }
            catch (Exception e) { error = e.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (error != null) { MessageBox.Show("A atualização não deu certo: " + error, "Battery Control", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    tray.Visible = false; strip.Close(); overlay.Close(); Application.Exit();
                });
            }
            catch (InvalidOperationException) { }
        });
    }

    void Notify(string title, string text, ToolTipIcon icon)
    {
        trayUntil = DateTime.Now.AddSeconds(12);
        tray.Visible = true;
        tray.ShowBalloonTip(5000, title, text, icon);
    }

    void WarnDevices()
    {
        foreach (Device a in devices)
            if (!a.Stale && low.Check(a.Address, a.Percent, a.Charging))
                Warn("Bateria baixa: " + a.Name, "Restam " + a.Percent + "%.");
    }

    void Warn(string title, string text)
    {
        Notify(title, text, ToolTipIcon.Warning);
        if (Som.Enabled) Som.Play();
    }

    void SetIcon(Bitmap image)
    {
        Icon old = tray.Icon;
        using (Bitmap b = image)
        {
            IntPtr h = b.GetHicon();
            using (Icon tmp = Icon.FromHandle(h)) tray.Icon = (Icon)tmp.Clone();
            // O clone usa o mesmo handle; IconOwner destroi o anterior, que ja saiu da bandeja.
            IconOwner.Replace(h);
        }
        if (old != null) old.Dispose();
    }

    static class IconOwner
    {
        static IntPtr current;
        public static void Replace(IntPtr h)
        {
            if (current != IntPtr.Zero) Native.DestroyIcon(current);
            current = h;
        }
    }

    static bool AutoStart()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null;
    }

    static void SetAutoStart(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\""); else k.DeleteValue(RunName, false);
    }

    static string WriteDiag()
    {
        StringBuilder log = new StringBuilder("Diagnostico " + DateTime.Now + "\r\n");
        Reading r = Mouse.Read(log, true);
        Mouse.ReadDevices(log);
        List<Device> usb = Detector.ReadAll(log);
        Mouse.LogUnknown(log);
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) { Mouse.Read(null, false); Mouse.ReadDevices(null); }
        lock (log) log.AppendLine("Custo por atualizacao: " + sw.ElapsedMilliseconds / 20.0 + " ms");
        string text;
        lock (log) text = log.ToString();
        text += r == null ? "RESULTADO: sem leitura\r\n" : "RESULTADO: " + r.Percent + "% " + r.Link + (r.Charging ? " carregando" : "") + "\r\n";
        foreach (Device d in usb) text += "  " + d.Name + ": " + (d.Percent < 0 ? "sem leitura" : d.Percent + "%") + "\r\n";
        string file = Path.Combine(Application.StartupPath, "diagnostico.txt");
        File.WriteAllText(file, text, Encoding.UTF8);
        return file;
    }

    void SaveDiag()
    {
        try { Notify("Diagnóstico salvo", WriteDiag(), ToolTipIcon.Info); }
        catch (Exception e) { MessageBox.Show(e.Message, "Battery Control"); }
    }

    // Mostra a faixa na barra por alguns segundos e salva a imagem, para conferir o visual.
    static void Preview()
    {
        Strip s = new Strip();
        List<Device> devices = Mouse.ReadDevices(null);
        s.SetData(Mouse.Read(null, true), devices);
        Wait(1200);
        Rectangle bar = new Rectangle(s.Bounds.X - 60, s.Bounds.Y, Screen.PrimaryScreen.Bounds.Right - s.Bounds.X + 60, s.Bounds.Height);
        using (Bitmap sheet = new Bitmap(Math.Max(1000, bar.Width * 3), bar.Height * 4 + 640))
        using (Graphics g = Graphics.FromImage(sheet))
        using (Bitmap real = new Bitmap(bar.Width, bar.Height))
        using (Graphics rg = Graphics.FromImage(real))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            rg.CopyFromScreen(bar.Location, Point.Empty, bar.Size);
            g.DrawImage(real, 0, 0, bar.Width * 3, bar.Height * 3);
            g.DrawImage(real, 0, bar.Height * 3 + 10, bar.Width, bar.Height);
            int y = bar.Height * 4 + 20;
            List<Device> two = new List<Device> { new Device { Percent = 12 }, new Device { Percent = 100, Kind = Kind.Speaker }, new Device { Percent = 57, Kind = Kind.Keyboard } };
            Reading[] rs = { new Reading { Percent = 64, Charging = true }, new Reading { Percent = 47, Stale = true }, null };
            for (int t = 0; t < 2; t++)
            {
                g.FillRectangle(t == 1 ? Brushes.Gainsboro : Brushes.Black, 0, y + t * 110, sheet.Width, 110);
                int x = 5;
                for (int i = 0; i < 3; i++)
                    using (Bitmap b = Strip.Draw(Strip.Items(rs[i], i == 0 ? two : new List<Device>()), 32, 1, t == 1, i == 0, "Segoe UI Variable Text", "Segoe Fluent Icons"))
                    { g.DrawImage(b, x, y + t * 110 + 5, b.Width * 2, b.Height * 2); x += b.Width * 2 + 15; }
            }
            List<Device> sample = new List<Device>(devices);
            sample.Insert(0, new Device { Name = "HREBOS-525Keyboard", Percent = 57, Kind = Kind.Keyboard });
            using (Flyout f = new Flyout())
                for (int i = 0; i < 2; i++)
                {
                    f.SetData(i == 0 ? Mouse.Read(null, false) : null, i == 0 ? sample : new List<Device>());
                    using (Bitmap b = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(b, new Rectangle(Point.Empty, f.Size));
                        g.DrawImage(b, 5 + i * (f.Width + 10), y + 225, b.Width, b.Height);
                    }
                }
            sheet.Save(Path.Combine(Application.StartupPath, "preview.png"));
        }
        s.Close();
    }

    // Abre uma janela preta em tela cheia, como um jogo, e fotografa o canto com a sobreposicao.
    static void OverlayTest()
    {
        int before = Overlay.Corner;
        Overlay o = new Overlay();
        o.SetData(Mouse.Read(null, true), Mouse.ReadDevices(null));
        Form game = new Form { FormBorderStyle = FormBorderStyle.None, BackColor = Color.FromArgb(40, 60, 50), TopMost = true, StartPosition = FormStartPosition.Manual, Bounds = Screen.PrimaryScreen.Bounds };
        game.Show();
        game.Activate();
        Native.SetForegroundWindow(game.Handle);
        Wait(1500);
        // Os quatro cantos, um depois do outro, numa folha so.
        Rectangle s = Screen.PrimaryScreen.Bounds;
        Size piece = new Size(360, 70);
        using (Bitmap sheet = new Bitmap(piece.Width * 2 + 10, piece.Height * 2 + 10))
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.White);
            for (int c = 0; c < 4; c++)
            {
                Overlay.Corner = c;
                Wait(500);
                Point at = new Point(c % 2 == 0 ? s.Left : s.Right - piece.Width, c < 2 ? s.Top : s.Bottom - piece.Height);
                using (Bitmap shot = new Bitmap(piece.Width, piece.Height))
                {
                    using (Graphics sg = Graphics.FromImage(shot)) sg.CopyFromScreen(at, Point.Empty, piece);
                    g.DrawImage(shot, (c % 2) * (piece.Width + 10), (c / 2) * (piece.Height + 10));
                }
            }
            sheet.Save(Path.Combine(Application.StartupPath, "sobreposicao.png"));
        }
        Overlay.Corner = before;
        game.Close();
        Wait(600);
        o.Close();
    }

    // Fotografa a janela de cores com as cores padrao e com cores trocadas, e devolve as do usuario.
    static void ColorsTest()
    {
        Color?[] mine = new Color?[Cores.Labels.Length];
        for (int i = 0; i < mine.Length; i++) mine[i] = Cores.Get(i);
        for (int i = 0; i < mine.Length; i++) Cores.Set(i, null);
        ColorsWindow.ShowOne();
        Wait(800);
        Form w = Application.OpenForms[Application.OpenForms.Count - 1];
        Action<string> snap = delegate(string name)
        {
            using (Bitmap b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(Point.Empty, w.Size)); b.Save(Path.Combine(Application.StartupPath, name)); }
        };
        snap("cores-padrao.png");
        Cores.Set(Cores.Good, Color.DeepSkyBlue); Cores.Set(Cores.Half, Color.Orchid); Cores.Set(Cores.Low, Color.OrangeRed);
        Cores.Set(Cores.Text, Color.Gold); Cores.Set(Cores.GameBack, Color.Navy);
        Wait(500);
        snap("cores-trocadas.png");
        for (int i = 0; i < mine.Length; i++) Cores.Set(i, mine[i]);
        w.Close();
    }

    static void Wait(int ms)
    {
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    [STAThread]
    static void Main(string[] args)
    {
        Native.SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length > 0 && args[0] == "--diag") { WriteDiag(); return; }
        if (args.Length > 0 && args[0] == "--preview") { Preview(); return; }
        if (args.Length > 0 && args[0] == "--overlay-test") { OverlayTest(); return; }
        if (args.Length > 0 && args[0] == "--cores-test") { ColorsTest(); return; }
        if (args.Length > 0 && args[0] == "--teste-atualizacao") // atualiza sem perguntar, para testar
        {
            Updater.Info i = Updater.Latest();
            File.WriteAllText(Path.Combine(Application.StartupPath, "teste-atualizacao.txt"), "atual " + Updater.Version + ", GitHub " + i.Version + ", nova " + Updater.Newer(i));
            if (Updater.Newer(i)) Updater.Install(i);
            return;
        }
        // Depois de atualizar, a versao nova espera a antiga fechar e ocupa o lugar dela.
        bool updated = args.Length > 0 && args[0] == "--atualizado";
        using (Mutex m = new Mutex(false, "BateriaMouse-M816" + (args.Length > 0 && !updated ? args[0] : "")))
        {
            bool mine;
            try { mine = m.WaitOne(updated ? 15000 : 0); }
            catch (AbandonedMutexException) { mine = true; }
            if (!mine) return;
            if (updated) Updater.Cleanup();
            App.JustUpdated = updated;
            Application.Run(new App());
            try { m.ReleaseMutex(); } catch { }
        }
    }
}
