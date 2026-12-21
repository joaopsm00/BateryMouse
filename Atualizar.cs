// Atualizacao pelo GitHub: a pasta dist/ do repositorio guarda o .exe mais novo e o versao.txt.
// versao.txt: 1a linha a versao, 2a o SHA-256 do .exe, o resto sao as novidades.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

static class Updater
{
    public const string Version = "1.1.0";
    const string Base = "https://raw.githubusercontent.com/joaopsm00/BateryMouse/main/dist/";

    public class Info { public Version Version; public string Sha256, Notes; }

    public static bool Newer(Info i) { return i.Version > new Version(Version); }

    // Lanca excecao se nao houver internet ou o arquivo vier estranho.
    public static Info Latest()
    {
        string text = Encoding.UTF8.GetString(Download(Base + "versao.txt?t=" + DateTime.UtcNow.Ticks));
        string[] lines = text.Replace("\r", "").Split('\n');
        if (lines.Length < 2 || lines[1].Trim().Length != 64) throw new InvalidDataException("versao.txt incompleto");
        return new Info
        {
            Version = new Version(lines[0].Trim()),
            Sha256 = lines[1].Trim().ToLowerInvariant(),
            Notes = string.Join("\n", lines, 2, lines.Length - 2).Trim()
        };
    }

    // Baixa, confere e troca o .exe; depois abre a versao nova. Quem chama fecha o app em seguida.
    public static void Install(Info i)
    {
        byte[] data = Download(Base + "BateriaMouse.exe?t=" + DateTime.UtcNow.Ticks);
        string hash;
        using (SHA256 sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        if (hash != i.Sha256 || data.Length < 2 || data[0] != 'M' || data[1] != 'Z')
            throw new InvalidDataException("o arquivo baixado não confere; nada foi trocado");

        string exe = Application.ExecutablePath, fresh = exe + ".novo", old = OldPath();
        File.WriteAllBytes(fresh, data);
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old); // o Windows deixa renomear o .exe que esta rodando
        try { File.Move(fresh, exe); }
        catch { File.Move(old, exe); throw; }
        Process.Start(exe, "--atualizado");
    }

    // A versao nova apaga a antiga assim que ela fecha.
    public static void Cleanup()
    {
        string old = OldPath();
        for (int i = 0; i < 20 && File.Exists(old); i++)
        {
            try { File.Delete(old); } catch { System.Threading.Thread.Sleep(250); }
        }
    }

    static string OldPath() { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "BateriaMouse.old"); }

    static byte[] Download(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        using (WebClient w = new WebClient())
        {
            w.Headers[HttpRequestHeader.UserAgent] = "BateriaMouse/" + Version;
            w.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            return w.DownloadData(url);
        }
    }
}
