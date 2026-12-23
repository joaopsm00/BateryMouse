// Nome, versao e descricao que aparecem em Propriedades > Detalhes do .exe.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("Battery Control")]
[assembly: AssemblyDescription("Mostra a bateria do mouse, fones e teclados na barra de tarefas")]
[assembly: AssemblyProduct("Battery Control")]
[assembly: AssemblyCompany("joaopsm00")]
[assembly: AssemblyCopyright("joaopsm00")]
[assembly: AssemblyVersion(Updater.Version)]
[assembly: AssemblyFileVersion(Updater.Version)]

// ---------- Deteccao automatica de aparelhos sem fio (receptores USB) ----------
// Fica neste arquivo porque os Instalar.bat ja distribuidos baixam uma lista fixa de fontes.
// Cada aparelho conectado e reconhecido pelo que o Windows informa dele. Nao existe um jeito unico
// de ler a bateria por receptor: tenta o padrao HID e os protocolos conhecidos, so com perguntas
// de leitura, e so para as marcas que usam cada um.
// Protocolos portados do Battery Hub (github.com/battery-hub/battery-hub, licenca MIT; LICENCAS.txt).

class HidChannel
{
    public string Path;
    public int Page, Usage, In, Out, Feature;
}

class WirelessDevice
{
    public int Vid, Pid;
    public string Key, Product = "";
    public Kind Kind;
    public bool HasInput;       // e mouse, teclado ou fone
    public List<HidChannel> Channels = new List<HidChannel>();
    public string Id { get { return Vid.ToString("x4") + ":" + Pid.ToString("x4"); } }
    public HidChannel Find(int page, int usage)
    {
        return Channels.Find(delegate(HidChannel c) { return c.Page == page && (usage < 0 || c.Usage == usage); });
    }
    public bool LooksWireless
    {
        get
        {
            string p = Product.ToLowerInvariant();
            return p.Contains("wireless") || p.Contains("2.4g") || p.Contains("receiver") || p.Contains("dongle") || p.Contains("sem fio");
        }
    }
}

static class Detector
{
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, byte[] caps, ref ushort count, IntPtr pre);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr pre, byte[] report, int len);

    static readonly Native.PropKey ContainerKey = new Native.PropKey { Id = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Pid = 2 };

    // ---------- Trabalho de fundo: um aparelho calado pode demorar, e a tela nao pode esperar ----------
    static readonly object gate = new object(), busy = new object();
    static readonly Dictionary<string, Device> known = new Dictionary<string, Device>();
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static List<Device> snapshot = new List<Device>();
    static bool started;

    public static List<Device> Snapshot()
    {
        lock (gate)
        {
            if (!started)
            {
                started = true;
                Thread t = new Thread(Loop) { IsBackground = true, Name = "Detector" };
                t.Start();
            }
            return new List<Device>(snapshot);
        }
    }

    public static void Wake() { wake.Set(); } // algo foi plugado ou tirado

    static void Loop()
    {
        while (true)
        {
            bool all = true;
            try
            {
                List<Device> now = ReadAll(null);
                all = now.TrueForAll(delegate(Device d) { return d.Percent >= 0 && !d.Stale; });
                lock (gate) snapshot = now;
            }
            catch { }
            wake.WaitOne(all ? 30000 : 10000); // calado: pode ter so dormido
        }
    }

    public static List<Device> ReadAll(StringBuilder log)
    {
        lock (busy)
        {
            List<Device> found = new List<Device>();
            foreach (WirelessDevice w in List())
            {
                Protocol p = ProtocolFor(w);
                if (p != null && p.Kind.HasValue) w.Kind = p.Kind.Value; // muito receptor de mouse se declara teclado
                if (log != null) lock (log) log.AppendLine("Aparelho: " + w.Id + " \"" + w.Product + "\" " + (w.HasInput ? w.Kind.ToString() : "outro") + " leitura=" + (p == null ? "padrao" : p.Name));
                if (p == null && (!w.HasInput || !w.LooksWireless)) continue;
                List<Device> read = null;
                try { read = p != null ? p.Read(w, log) : null; }
                catch (Exception e) { if (log != null) lock (log) log.AppendLine("  erro: " + e.Message); }
                if (read == null || read.Count == 0)
                {
                    int level = Standard(w, log);
                    if (level > 0) read = new List<Device> { new Device { Percent = level } };
                }
                if (read == null) read = new List<Device>();
                if (read.Count == 0)
                {
                    // Calado agora: vale o ultimo numero, marcado como antigo.
                    List<Device> before = new List<Device>();
                    foreach (KeyValuePair<string, Device> k in known) if (k.Key.StartsWith(w.Key + "|")) before.Add(k.Value);
                    if (before.Count == 0 && (w.LooksWireless || p.Always)) before.Add(new Device { Address = w.Key, Name = NameOf(w), Kind = w.Kind, When = DateTime.Now });
                    foreach (Device d in before)
                        found.Add(new Device { Address = d.Address, Name = d.Name, Kind = d.Kind, Percent = d.Percent, Link = "2.4 GHz", When = d.When, Stale = p != null });
                    continue;
                }
                for (int i = 0; i < read.Count; i++)
                {
                    Device d = read[i];
                    d.Address = w.Key + "|" + i;
                    if (d.Name == null) { d.Name = NameOf(w); d.Kind = w.Kind; }
                    d.Link = "2.4 GHz";
                    d.When = DateTime.Now;
                    known[d.Address] = d;
                    found.Add(d);
                    if (log != null) lock (log) log.AppendLine("  " + d.Kind + ": " + d.Name + " " + d.Percent + "%" + (d.Charging ? " carregando" : ""));
                }
            }
            return found;
        }
    }

    static string NameOf(WirelessDevice w)
    {
        // "Wireless-Receiver", "2.4G Dongle": nome do receptor, que nao diz nada a quem le.
        string p = w.Product.Trim(), bare = p.ToLowerInvariant().Replace("-", " ").Replace("_", " ");
        foreach (string s in new[] { "2.4ghz", "2.4g", "wireless", "receiver", "dongle", "usb", "device", "gaming", "mouse", "keyboard", "kb" }) bare = bare.Replace(s, "");
        if (bare.Trim().Length > 1) return p.Replace('_', ' ');
        return w.Kind == Kind.Mouse ? "Mouse sem fio" : w.Kind == Kind.Keyboard ? "Teclado sem fio" : "Fone sem fio";
    }

    // ---------- O que esta conectado ----------
    static List<WirelessDevice> List()
    {
        Dictionary<string, WirelessDevice> map = new Dictionary<string, WirelessDevice>();
        List<string> paths = Mouse.HidPaths();
        paths.Sort(StringComparer.Ordinal); // mi_00 primeiro: a primeira colecao diz o que o aparelho e
        foreach (string path in paths)
        {
            int v = path.IndexOf("vid_"), p = path.IndexOf("pid_");
            if (v < 0 || p < 0 || path.Length < p + 8 || Mouse.HandledHere(path)) continue; // Bluetooth usa outro formato
            int vid, pid;
            if (!int.TryParse(path.Substring(v + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out vid)) continue;
            if (!int.TryParse(path.Substring(p + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out pid)) continue;
            string[] part = path.Split('#');
            byte[] box = part.Length < 3 ? null : Mouse.Prop("HID\\" + part[1] + "\\" + part[2], ContainerKey);
            string key = vid.ToString("x4") + ":" + pid.ToString("x4") + ":" + (box != null && box.Length == 16 ? new Guid(box).ToString("N").Substring(0, 12) : "");
            using (SafeFileHandle q = Native.CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pre;
                if (q.IsInvalid || !Native.HidD_GetPreparsedData(q, out pre)) continue;
                Native.HidCaps c;
                Native.HidP_GetCaps(pre, out c);
                Native.HidD_FreePreparsedData(pre);
                WirelessDevice w;
                if (!map.TryGetValue(key, out w)) map[key] = w = new WirelessDevice { Vid = vid, Pid = pid, Key = key };
                if (w.Product.Length == 0)
                {
                    byte[] name = new byte[256];
                    if (HidD_GetProductString(q, name, name.Length)) w.Product = Encoding.Unicode.GetString(name).Split('\0')[0].Trim();
                }
                w.Channels.Add(new HidChannel { Path = path, Page = c.UsagePage, Usage = c.Usage, In = c.InputLen, Out = c.OutputLen, Feature = c.FeatureLen });
                if (c.UsagePage == 0x0B) { w.Kind = Kind.Headphones; w.HasInput = true; }
                else if (!w.HasInput && c.UsagePage == 1 && (c.Usage == 2 || c.Usage == 6)) { w.Kind = c.Usage == 2 ? Kind.Mouse : Kind.Keyboard; w.HasInput = true; }
            }
        }
        return new List<WirelessDevice>(map.Values);
    }

    // ---------- Conversa com o aparelho ----------
    // Um canal aberto. Os pacotes sao os do hidapi: sem o id quando ele e 0.
    class Pipe : IDisposable
    {
        readonly FileStream fs;
        readonly int inLen, outLen;
        public readonly SafeFileHandle Handle;
        readonly Queue<byte[]> frames = new Queue<byte[]>();
        bool closed;

        public Pipe(HidChannel c)
        {
            inLen = c.In; outLen = c.Out;
            Handle = Native.CreateFileW(c.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (Handle.IsInvalid) { int e = Marshal.GetLastWin32Error(); Handle.Dispose(); throw new IOException("canal nao abriu, erro " + e); }
            fs = new FileStream(Handle, FileAccess.ReadWrite, 1, true);
            if (inLen > 0) Listen();
        }

        void Listen()
        {
            byte[] buf = new byte[inLen];
            try
            {
                fs.BeginRead(buf, 0, inLen, delegate(IAsyncResult ar)
                {
                    try
                    {
                        int n = fs.EndRead(ar);
                        int skip = n > 0 && buf[0] == 0 ? 1 : 0;
                        byte[] f = new byte[n - skip];
                        Array.Copy(buf, skip, f, 0, f.Length);
                        lock (frames) { if (closed) return; frames.Enqueue(f); Monitor.PulseAll(frames); }
                        Listen();
                    }
                    catch { }
                }, null);
            }
            catch { }
        }

        // request[0] e o id do relatorio.
        public void Write(byte[] request)
        {
            byte[] b = new byte[outLen];
            Array.Copy(request, b, Math.Min(request.Length, outLen));
            IAsyncResult w = fs.BeginWrite(b, 0, b.Length, null, null);
            if (!w.AsyncWaitHandle.WaitOne(800)) throw new IOException("o aparelho nao aceitou a pergunta");
            fs.EndWrite(w);
        }

        public byte[] Next(int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            lock (frames)
            {
                while (frames.Count == 0)
                {
                    int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !Monitor.Wait(frames, left)) return null;
                }
                return frames.Dequeue();
            }
        }

        // Pergunta e espera a resposta que o "parse" aceitar.
        public T Ask<T>(byte[] request, Func<byte[], T> parse, int ms, StringBuilder log) where T : class
        {
            lock (frames) frames.Clear();
            Write(request);
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                byte[] f = left <= 0 ? null : Next(left);
                if (f == null) return null;
                T r = parse(f);
                if (log != null && r != null) lock (log) log.AppendLine("  resposta: " + BitConverter.ToString(f, 0, Math.Min(f.Length, 33)));
                if (r != null) return r;
            }
        }

        public void Dispose() { lock (frames) closed = true; try { fs.Dispose(); } catch { } }
    }

    static byte[] Pad(int length, params byte[] start)
    {
        byte[] b = new byte[length];
        Array.Copy(start, b, start.Length);
        return b;
    }

    static List<Device> One(Device d) { return d == null || d.Percent < 1 || d.Percent > 100 ? null : new List<Device> { d }; }

    // Padrao HID "Battery Strength" (pagina 06, uso 20) e "Absolute State Of Charge" (85, 65).
    static int Standard(WirelessDevice w, StringBuilder log)
    {
        foreach (HidChannel c in w.Channels)
            using (SafeFileHandle q = Native.CreateFileW(c.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pre;
                if (q.IsInvalid || !Native.HidD_GetPreparsedData(q, out pre)) continue;
                try
                {
                    foreach (int type in new[] { 2, 0 }) // feature, depois entrada
                    {
                        int size = type == 2 ? c.Feature : c.In;
                        if (size == 0) continue;
                        ushort count = 128;
                        byte[] caps = new byte[72 * count];
                        if (HidP_GetValueCaps(type, caps, ref count, pre) != 0x00110000) continue;
                        for (int i = 0; i < count; i++)
                        {
                            int o = i * 72;
                            int page = BitConverter.ToUInt16(caps, o), usage = BitConverter.ToUInt16(caps, o + 56);
                            if (!(page == 0x06 && usage == 0x20) && !(page == 0x85 && usage == 0x65)) continue;
                            byte[] report = new byte[size];
                            report[0] = caps[o + 2];
                            uint v;
                            if (!(type == 2 ? HidD_GetFeature(q, report, size) : HidD_GetInputReport(q, report, size))) continue;
                            if (HidP_GetUsageValue(type, (ushort)page, BitConverter.ToUInt16(caps, o + 6), (ushort)usage, out v, pre, report, size) != 0x00110000) continue;
                            int min = BitConverter.ToInt32(caps, o + 40), max = BitConverter.ToInt32(caps, o + 44);
                            if (max <= min) { min = 0; max = 100; }
                            int level = (int)Math.Round(100.0 * ((int)v - min) / (max - min));
                            if (log != null) lock (log) log.AppendLine("  bateria padrao HID: " + level + "%");
                            if (level > 0 && level <= 100) return level;
                        }
                    }
                }
                finally { Native.HidD_FreePreparsedData(pre); }
            }
        return -1;
    }

    // ---------- Protocolos ----------
    class Protocol
    {
        public string Name;
        public Kind? Kind;
        public bool Always; // mostra mesmo sem resposta: so existe sem fio
        public Func<WirelessDevice, bool> Match;
        public Func<WirelessDevice, StringBuilder, List<Device>> Read;
    }

    static Protocol ProtocolFor(WirelessDevice w) { return Array.Find(protocols, delegate(Protocol p) { return p.Match(w); }); }

    static readonly HashSet<string> CompxKeyboards = new HashSet<string> {
        "3554:fa09", "41e4:2001", "41e4:2004", "3837:201b", "391d:2a01", "391d:2a02", "258a:027b", "258a:024f", "258a:027f", "379a:a006", "258a:0150" };
    static readonly HashSet<string> CompxExact = new HashSet<string> {
        "046a:0330", "046a:0332", "3710:5406", "3710:3414", "3710:3510", "3710:3527", "3710:5504", "3710:7507", "33e4:3854", "3367:1961", "14a5:c009", "14a5:c010", "35bb:d3fb",
        "391d:1005", "391d:1a05", "391d:101d", "391d:1a1a", "391d:1032", "391d:102d", "391d:1034", "391d:1a2f", "391d:1035", "391d:1a30", "391d:1036", "391d:1a31", "391d:1038", "391d:1a32", "391d:1039", "391d:1a33" };
    // Receptores que mandam a bateria de 0 a 10.
    static readonly HashSet<string> Tenths = new HashSet<string> { "25a7:fa3f", "25a7:fa07", "25a7:fa08", "25a7:fa4a" };

    static readonly Protocol[] protocols =
    {
        new Protocol { Name = "teclado Compx", Kind = global::Kind.Keyboard, Always = true,
            Match = delegate(WirelessDevice w) { return CompxKeyboards.Contains(w.Id) && w.Find(0xFF02, 2) != null && w.Find(0xFF02, 2).Out == 20; }, Read = ReadCompxKeyboard },
        new Protocol { Name = "Compx", Kind = global::Kind.Mouse, Always = true, Match = IsCompx, Read = ReadCompx },
        new Protocol { Name = "SONiX", Kind = global::Kind.Keyboard, Always = true,
            Match = delegate(WirelessDevice w) { return w.Id == "0c45:fefe" && w.Find(0xFF60, 0x61) != null; }, Read = ReadSonix },
        new Protocol { Name = "MCHOSE", Kind = global::Kind.Headphones, Always = true,
            Match = delegate(WirelessDevice w) { return (w.Id == "291d:385d" && System.Text.RegularExpressions.Regex.IsMatch(w.Product, @"\b[VGS]9\s*PRO\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) || w.Id == "3837:600a") && w.Find(0xFF90, -1) != null; }, Read = ReadMchose },
        new Protocol { Name = "Logitech HID++",
            Match = delegate(WirelessDevice w) { return w.Vid == 0x046D && LogitechChannel(w) != null; }, Read = ReadLogitech },
        new Protocol { Name = "Razer",
            Match = delegate(WirelessDevice w) { return w.Vid == 0x1532 && RazerId(w.Pid) != 0 && w.Channels.Exists(delegate(HidChannel c) { return c.Feature == 91; }); }, Read = ReadRazer },
    };

    // --- Compx: Redragon, VXE, VGN, ATK, Pulsar, Dareu... (o mesmo do M816)
    static bool IsCompx(WirelessDevice w)
    {
        HidChannel main = w.Find(0xFF02, 2);
        if (main == null || (main.Out != 17 && main.Feature != 17)) return false;
        if (w.Vid == 0x3554 || CompxExact.Contains(w.Id)) return true;
        if (w.Vid == 0x25A7 && w.Find(0xFF01, -1) != null) return true;
        return (w.Vid == 0x373B || w.Vid == 0x25A7 || w.Vid == 0x260D || w.Vid == 0x379A) && w.Find(0xFF04, 2) != null;
    }

    static List<Device> ReadCompx(WirelessDevice w, StringBuilder log)
    {
        bool tenths = Tenths.Contains(w.Id);
        HidChannel main = w.Find(0xFF02, 2), side = w.Find(0xFF01, -1);
        byte[] ask = Compx(0x04);
        Pipe other = null;
        using (Pipe pipe = new Pipe(main))
            try
            {
                if (side != null && side.In == 17) try { other = new Pipe(side); } catch (IOException) { }
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    bool byFeature = main.Feature == 17 && (main.In != 17 || main.Out != 17);
                    if (byFeature) HidD_SetFeature(pipe.Handle, ask, 17); else pipe.Write(ask);
                    DateTime end = DateTime.UtcNow.AddMilliseconds(500);
                    while (DateTime.UtcNow < end)
                    {
                        byte[] f = pipe.Next(40) ?? (other != null ? other.Next(40) : null);
                        if (f == null && byFeature)
                        {
                            f = Pad(17, 0x08);
                            if (!HidD_GetFeature(pipe.Handle, f, 17)) f = null;
                        }
                        Device d = f == null ? null : ParseCompx(f, tenths);
                        if (d == null) continue;
                        if (log != null) lock (log) log.AppendLine("  resposta: " + BitConverter.ToString(f));
                        return One(d);
                    }
                }
            }
            finally { if (other != null) other.Dispose(); }
        return null;
    }

    static byte[] Compx(byte command)
    {
        byte[] b = Pad(17, 0x08, command);
        b[16] = CompxSum(b);
        return b;
    }

    static byte CompxSum(byte[] b)
    {
        int s = 0;
        for (int i = 0; i < 16; i++) s += b[i];
        return (byte)(0x55 - s);
    }

    static Device ParseCompx(byte[] f, bool tenths)
    {
        if (f.Length != 17 || (f[0] != 0x08 && f[0] != 0x09) || f[1] != 0x04) return null;
        if (f[0] == 0x08 && f[16] != CompxSum(f)) return null;
        int level = f[0] == 0x09 ? f[6] & 0x7F : f[6];
        if ((tenths || f[0] == 0x09 && (f[5] == 1 || f[4] == 0x0A)) && level <= 10) level *= 10;
        if (level < 1 || level > 100) return null;
        return new Device { Percent = level, Charging = level < 100 && (f[0] == 0x08 ? f[7] == 1 : f[7] != 0 || (f[6] & 0x80) != 0) };
    }

    // --- Teclados no receptor Compx: AULA, MCHOSE, VGN, Royal Kludge...
    static List<Device> ReadCompxKeyboard(WirelessDevice w, StringBuilder log)
    {
        byte[][] asks = { Sum20(0x05, 0x01), Sum20(0x4A, 0x01), Sum20(0x4A, 0x00) };
        using (Pipe pipe = new Pipe(w.Find(0xFF02, 2)))
            for (int attempt = 0; attempt < 4; attempt++)
            {
                foreach (byte[] a in asks)
                    if (attempt < 2) pipe.Write(a); else HidD_SetOutputReport(pipe.Handle, a, a.Length);
                byte[] f;
                while ((f = pipe.Next(500)) != null)
                {
                    Device d = ParseCompxKeyboard(f);
                    if (d == null) continue;
                    if (log != null) lock (log) log.AppendLine("  resposta: " + BitConverter.ToString(f));
                    return One(d);
                }
            }
        return null;
    }

    static byte[] Sum20(byte command, byte argument)
    {
        byte[] b = Pad(20, 0x13, command, argument);
        b[19] = (byte)(0x13 + command + argument);
        return b;
    }

    static Device ParseCompxKeyboard(byte[] f)
    {
        if (f.Length != 20 || f[0] != 0x13) return null;
        int s = 0;
        for (int i = 0; i < 19; i++) s += f[i];
        if ((byte)s != f[19]) return null;
        int level, flags;
        if ((f[1] & 0x7F) == 0x4A && f[2] == 1 && f[3] == 0 && f[4] == 2) { level = f[5]; flags = f[6]; }
        else if (f[1] == 0x0A && f[2] == 1 && f[4] == 4 && f[5] == 5) { level = f[6]; flags = f[7]; }
        else return null;
        return level < 1 || level > 100 ? null : new Device { Percent = level, Charging = (flags & 0xF0) != 0 && (flags & 0x0F) == 0 };
    }

    // --- Teclados no receptor SONiX: AULA, Ajazz, GANSS, EWEADN...
    static List<Device> ReadSonix(WirelessDevice w, StringBuilder log)
    {
        using (Pipe pipe = new Pipe(w.Find(0xFF60, 0x61)))
        {
            byte[] first = Pad(33, 0x00, 0x20, 0x01);
            first[32] = 0x21;
            Device d = pipe.Ask<Device>(first, ParseSonix, 700, log) ?? pipe.Ask<Device>(Pad(33, 0x00, 0xAA, 0x10, 0x18), ParseSonix, 700, log);
            return One(d);
        }
    }

    static Device ParseSonix(byte[] f)
    {
        if (f.Length >= 4 && f[0] == 0x20 && f[1] == 1 && f[2] == 0 && f[3] >= 1 && f[3] <= 100) return new Device { Percent = f[3] };
        if (f.Length >= 27 && f[0] == 0x55 && f[1] == 0x10 && f[3] == 0 && f[4] == 0 && f[25] >= 1 && f[25] <= 100)
            return new Device { Percent = f[25], Charging = f[26] == 1 || f[26] == 2 };
        return null;
    }

    // --- Fones MCHOSE V9/G9/S9 PRO e V9 Turbo+
    static List<Device> ReadMchose(WirelessDevice w, StringBuilder log)
    {
        using (Pipe pipe = new Pipe(w.Find(0xFF90, -1)))
            return One(pipe.Ask<Device>(Pad(64, 0x55, 0x65, 0x01), ParseMchose, 1500, log));
    }

    static Device ParseMchose(byte[] f)
    {
        if (f.Length < 4 || f[0] != 0x55 || f[1] != 0x65 || f[2] < 1 || f[2] > 100) return null;
        if (f[3] != 0 && (f[3] < 2 || f[3] > 4)) return null; // 1A: desligado
        return new Device { Percent = f[2], Charging = f[3] == 3 };
    }

    // --- Logitech HID++ 2.0: o proprio aparelho diz o nome e o tipo
    static readonly Dictionary<string, byte[]> slots = new Dictionary<string, byte[]>();
    static readonly Dictionary<string, DateTime> searched = new Dictionary<string, DateTime>();

    static HidChannel LogitechChannel(WirelessDevice w) { return w.Find(0xFF00, 2) ?? w.Find(0xFF43, 0x0202) ?? w.Find(0xFF43, 0x0302); }

    static List<Device> ReadLogitech(WirelessDevice w, StringBuilder log)
    {
        HidChannel c = LogitechChannel(w);
        if (c.In != 20 || c.Out != 20) return null;
        byte[] use;
        DateTime at;
        bool again = !slots.TryGetValue(w.Key, out use) || use.Length == 0 || !searched.TryGetValue(w.Key, out at) || DateTime.UtcNow - at > TimeSpan.FromMinutes(5);
        if (again)
        {
            use = w.Product.ToLowerInvariant().Contains("receiver") ? new byte[] { 1, 2, 3, 4, 5, 6 } : new byte[] { 0xFF, 1 };
            searched[w.Key] = DateTime.UtcNow;
        }
        List<Device> found = new List<Device>();
        List<byte> alive = new List<byte>();
        using (Pipe pipe = new Pipe(c))
            foreach (byte slot in use)
            {
                Device d = null;
                foreach (int feature in new[] { 0x1004, 0x1000, 0x1001 })
                {
                    byte[] index = Hidpp(pipe, slot, 0, 0, log, (byte)(feature >> 8), (byte)feature);
                    if (index == null) break; // ninguem nesta vaga
                    if (index[0] == 0) continue;
                    d = ParseHidpp(feature, Hidpp(pipe, slot, index[0], feature == 0x1004 ? 1 : 0, log));
                    break;
                }
                if (d == null || d.Percent < 1 || d.Percent > 100) continue;
                LogitechName(pipe, slot, d, w);
                alive.Add(slot);
                found.Add(d);
            }
        if (alive.Count > 0) slots[w.Key] = alive.ToArray(); else slots.Remove(w.Key);
        return found;
    }

    static byte[] Hidpp(Pipe pipe, byte slot, byte index, int function, StringBuilder log, params byte[] args)
    {
        byte call = (byte)(function << 4 | 0x0B);
        byte[] request = Pad(20, 0x11, slot, index, call);
        Array.Copy(args, 0, request, 4, args.Length);
        byte[] f = pipe.Ask<byte[]>(request, delegate(byte[] r)
        {
            if (r.Length < 7 || r[1] != slot) return null;
            if (r[2] == index && r[3] == call) return r;
            return (r[2] == 0xFF || r[2] == 0x8F) && r[3] == index && r[4] == call ? new byte[0] : null; // recusou
        }, 400, log);
        if (f == null || f.Length < 7) return null;
        byte[] p = new byte[f.Length - 4];
        Array.Copy(f, 4, p, 0, p.Length);
        return p;
    }

    static Device ParseHidpp(int feature, byte[] p)
    {
        if (p == null || p.Length < 3) return null;
        if (feature == 0x1001)
        {
            int mv = p[0] << 8 | p[1];
            bool on = (p[2] & 0x80) != 0 && (p[2] & 7) < 2;
            return new Device { Percent = on && (p[2] & 7) == 1 ? 100 : Voltage(mv), Charging = on };
        }
        int level = p[0];
        if (feature == 0x1004 && level == 0) level = (p[1] & 8) != 0 ? 100 : (p[1] & 4) != 0 ? 50 : (p[1] & 2) != 0 ? 20 : (p[1] & 1) != 0 ? 5 : 0;
        bool full = p[2] == 3;
        return new Device { Percent = full ? 100 : level, Charging = p[2] == 1 || p[2] == 2 || full || feature == 0x1000 && p[2] == 4 };
    }

    static int Voltage(int mv)
    {
        int[] v = { 4190, 4060, 3980, 3920, 3870, 3830, 3790, 3760, 3730, 3690, 3500 };
        if (mv >= v[0]) return 100;
        for (int i = 1; i < v.Length; i++)
            if (mv >= v[i]) return 100 - 10 * i + (mv - v[i]) * 10 / (v[i - 1] - v[i]);
        return 0;
    }

    static void LogitechName(Pipe pipe, byte slot, Device d, WirelessDevice w)
    {
        d.Name = "Logitech"; d.Kind = w.Kind;
        byte[] index = Hidpp(pipe, slot, 0, 0, null, 0x00, 0x05);
        if (index == null || index[0] == 0) return;
        byte[] count = Hidpp(pipe, slot, index[0], 0, null), type = Hidpp(pipe, slot, index[0], 2, null);
        string name = "";
        while (count != null && name.Length < count[0])
        {
            byte[] part = Hidpp(pipe, slot, index[0], 1, null, (byte)name.Length);
            string s = part == null ? "" : Encoding.ASCII.GetString(part, 0, Math.Min(part.Length, count[0] - name.Length)).Split('\0')[0];
            if (s.Length == 0) break;
            name += s;
        }
        if (name.Length > 0) d.Name = name;
        if (type != null) d.Kind = type[0] == 0 || type[0] == 2 ? Kind.Keyboard : type[0] == 8 ? Kind.Headphones : Kind.Mouse;
    }

    // --- Razer: relatorio de 90 bytes, com um numero que muda por modelo (lista do OpenRazer)
    static readonly HashSet<int> RazerFF = new HashSet<int> { 0x1f, 0x24, 0x25, 0x32, 0x3e, 0x3f, 0x44, 0x45, 0x7a, 0x7b, 0x83 };
    static readonly HashSet<int> Razer3F = new HashSet<int> { 0x59, 0x5a, 0x6f, 0x70, 0x72, 0x73, 0x7c, 0x7d, 0x25a };
    static readonly HashSet<int> Razer9F = new HashSet<int> { 0x25c, 0x271, 0x290, 0x296, 0x2ba, 0x2d2, 0x2d5 };
    static readonly HashSet<int> Razer1F = new HashSet<int> {
        0x62, 0x77, 0x80, 0x86, 0x88, 0x8f, 0x90, 0x94, 0x95, 0x9a, 0x9c, 0x9e, 0x9f, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xaa, 0xab, 0xaf, 0xb0, 0xb3, 0xb4, 0xb6, 0xb7,
        0xb8, 0xb9, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2, 0xc3, 0xc4, 0xc5, 0xc7, 0xc8, 0xcc, 0xcd, 0xd0, 0xd1, 0xd3, 0xd4, 0xd6, 0xd7, 0xda, 0xdb, 0xde, 0xdf, 0xe0, 0xe2,
        0xe3, 0xe5, 0xe6, 0xe7, 0xe8, 0xea, 0xeb, 0x258, 0x292, 0x298, 0x2b9, 0x2cd, 0x2d4, 0x2d7 };

    static byte RazerId(int pid)
    {
        return (byte)(RazerFF.Contains(pid) ? 0xFF : Razer3F.Contains(pid) ? 0x3F : Razer9F.Contains(pid) ? 0x9F : Razer1F.Contains(pid) ? 0x1F : 0);
    }

    static List<Device> ReadRazer(WirelessDevice w, StringBuilder log)
    {
        foreach (HidChannel c in w.Channels)
        {
            if (c.Feature != 91) continue;
            using (SafeFileHandle h = Native.CreateFileW(c.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) // o Windows prende o canal do mouse para leitura
            {
                if (h.IsInvalid) continue;
                byte[] level = Razer(h, RazerId(w.Pid), 0x80, log);
                if (level == null || level[10] == 0) continue;
                byte[] charging = Razer(h, RazerId(w.Pid), 0x84, log);
                return One(new Device { Percent = (int)Math.Round(level[10] * 100 / 255.0), Charging = charging != null && charging[10] != 0 });
            }
        }
        return null;
    }

    static byte[] RazerRequest(byte transaction, byte command)
    {
        byte[] b = Pad(91, 0, 0, transaction, 0, 0, 0, 0x02, 0x07, command); // b[0] e o id do relatorio
        for (int i = 3; i < 89; i++) b[89] ^= b[i];
        return b;
    }

    static byte[] Razer(SafeFileHandle h, byte transaction, byte command, StringBuilder log)
    {
        for (int send = 0; send < 3; send++)
        {
            if (!HidD_SetFeature(h, RazerRequest(transaction, command), 91)) return null;
            for (int i = 0; i < 6; i++)
            {
                Thread.Sleep(40);
                byte[] r = new byte[91];
                if (!HidD_GetFeature(h, r, 91)) return null;
                if (r[1] <= 1) continue;                      // ainda pensando
                if (r[7] != 0x07 || r[8] != command) break;   // resposta de outro programa
                if (log != null) lock (log) log.AppendLine("  resposta: " + BitConverter.ToString(r, 0, 12));
                if (r[1] == 2) return r;
                if (r[1] == 5) return null;                   // nao tem bateria
                break;
            }
        }
        return null;
    }
}
