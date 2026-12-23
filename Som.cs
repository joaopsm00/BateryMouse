// Som de bateria baixa: toca mesmo com o jogo em tela cheia exclusiva, onde nenhuma janela aparece.
using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using Microsoft.Win32;

static class Som
{
    const string Key = @"HKEY_CURRENT_USER\Software\BateriaMouse";
    static SoundPlayer player; // guardado: o som para se o objeto for recolhido

    // Ligado por padrao; o menu da faixa liga e desliga.
    public static bool Enabled
    {
        get { object v = Registry.GetValue(Key, "Som", 1); return !(v is int) || (int)v != 0; }
        set { try { Registry.SetValue(Key, "Som", value ? 1 : 0); } catch { } }
    }

    public static void Play()
    {
        try
        {
            if (player == null) player = new SoundPlayer(new MemoryStream(Wav()));
            player.Play();
        }
        catch { } // sem placa de som: o aviso na tela continua
    }

    // Duas notas descendo, repetidas uma vez. Feito aqui para nao depender dos sons do Windows, que podem estar desligados.
    public static byte[] Wav()
    {
        const int rate = 44100;
        double[] notes = { 880, 659.26, 0, 880, 659.26 };
        double[] length = { 0.14, 0.24, 0.12, 0.14, 0.30 };
        List<short> data = new List<short>();
        for (int n = 0; n < notes.Length; n++)
        {
            int count = (int)(length[n] * rate);
            for (int i = 0; i < count; i++)
            {
                double t = i / (double)rate, left = length[n] - t;
                double shape = Math.Min(1, t / 0.008) * Math.Min(1, left / 0.03) * Math.Exp(-3 * t); // sem estalo no comeco e no fim
                double wave = Math.Sin(2 * Math.PI * notes[n] * t) + 0.25 * Math.Sin(4 * Math.PI * notes[n] * t);
                data.Add((short)(notes[n] == 0 ? 0 : wave * shape * 0.35 * short.MaxValue));
            }
        }
        MemoryStream m = new MemoryStream();
        BinaryWriter w = new BinaryWriter(m);
        int bytes = data.Count * 2;
        w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + bytes); w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(bytes);
        foreach (short s in data) w.Write(s);
        w.Flush();
        return m.ToArray();
    }
}

// Avisa uma vez ao chegar em 15% e outra em 5%. So rearma depois de carregar ou passar de 20%.
class LowBattery
{
    readonly Dictionary<string, int> stage = new Dictionary<string, int>();

    public bool Check(string id, int percent, bool charging)
    {
        if (percent < 0) return false;
        if (charging || percent > 20) { stage.Remove(id); return false; }
        int now = percent <= 5 ? 2 : percent <= 15 ? 1 : 0, before;
        stage.TryGetValue(id, out before);
        if (now <= before) return false;
        stage[id] = now;
        return true;
    }
}
