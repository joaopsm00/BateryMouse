// Manda as porcentagens para o widget da Xbox Game Bar, se ele estiver instalado.
// O widget so pode ler a propria pasta de dados, entao o arquivo vai para la.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class WidgetLink
{
    static string folder, last;
    static DateTime lookedAt, sentAt;

    static string Folder()
    {
        if (folder != null && Directory.Exists(folder)) return folder;
        folder = null;
        if (DateTime.UtcNow - lookedAt < TimeSpan.FromSeconds(10)) return null;
        lookedAt = DateTime.UtcNow;
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(packages)) return null;
        foreach (string d in Directory.GetDirectories(packages, "BatteryControl.Widget_*"))
            if (Directory.Exists(Path.Combine(d, "LocalState"))) folder = Path.Combine(d, "LocalState");
        return folder;
    }

    // Uma linha por aparelho: codigo do icone, texto e situacao (n normal, b baixa, c carregando, d sem resposta).
    public static string Format(Reading r, List<Device> devices)
    {
        StringBuilder s = new StringBuilder();
        foreach (Strip.Item i in Strip.Items(r, devices))
            if (i.Text != "" && i.Glyph != "")
                s.Append(((int)i.Glyph[0]).ToString("X4")).Append('|').Append(i.Text).Append('|').Append(i.Bolt ? 'c' : i.Low ? 'b' : i.Dim ? 'd' : 'n').Append('\n');
        return s.ToString();
    }

    public static void Send(Reading r, List<Device> devices)
    {
        try
        {
            string dir = Folder();
            if (dir == null) return;
            string text = Format(r, devices);
            // Sem mudanca, regrava a cada 20 s: e assim que o widget sabe que o app continua aberto.
            if (text == last && DateTime.UtcNow - sentAt < TimeSpan.FromSeconds(20)) return;
            File.WriteAllText(Path.Combine(dir, "bateria.txt"), text, new UTF8Encoding(false));
            last = text;
            sentAt = DateTime.UtcNow;
        }
        catch (IOException) { } // widget lendo agora: tenta na proxima leitura
        catch (UnauthorizedAccessException) { }
    }
}
