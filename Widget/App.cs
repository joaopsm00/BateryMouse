// Widget "Bateria" da Xbox Game Bar. O Battery Control escreve as porcentagens num arquivo na pasta
// deste pacote; aqui so le e desenha. A Game Bar cuida de mostrar por cima do jogo: nada entra no jogo.
using System;
using System.IO;
using Microsoft.Gaming.XboxGameBar;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using WinRT;

namespace BatteryWidget;

public static class Program
{
    [MTAThread] // app da Game Bar (UWP) exige MTA na entrada; a janela ganha a propria thread
    static void Main() { Application.Start(p => { _ = new App(); }); }
}

public partial class App : Application
{
    XboxGameBarWidget? widget;
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 14 };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    string? drawn;

    protected override void OnActivated(IActivatedEventArgs args)
    {
        if (args.Kind != ActivationKind.Protocol || args.As<IProtocolActivatedEventArgs>().Uri.Scheme != "ms-gamebarwidget") return;
        XboxGameBarWidgetActivatedEventArgs e = args.As<XboxGameBarWidgetActivatedEventArgs>();
        if (!e.IsLaunchActivation) return;
        Frame frame = Show();
        widget = new XboxGameBarWidget(e, Window.Current.CoreWindow, frame);
        Window.Current.Closed += (s, a) => { timer.Stop(); widget = null; };
        Window.Current.Activate();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(); Window.Current.Activate(); }

    Frame Show()
    {
        Frame frame = new() { RequestedTheme = ElementTheme.Dark };
        frame.Content = new Grid { Background = new SolidColorBrush(Color.FromArgb(110, 12, 12, 12)), Children = { row } };
        Window.Current.Content = frame;
        timer.Tick += (s, a) => Refresh();
        timer.Start();
        Refresh();
        return frame;
    }

    // Uma linha por aparelho: codigo do icone, texto, situacao (n normal, b baixa, c carregando, d sem resposta).
    void Refresh()
    {
        string data = "";
        try
        {
            string file = Path.Combine(ApplicationData.Current.LocalFolder.Path, "bateria.txt");
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(2)) data = File.ReadAllText(file);
        }
        catch (IOException) { return; } // sendo gravado agora: tenta no proximo segundo
        catch (UnauthorizedAccessException) { return; }
        if (data == drawn) return;
        drawn = data;
        row.Children.Clear();
        foreach (string line in data.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = line.Trim().Split('|');
            if (f.Length < 3 || !int.TryParse(f[0], System.Globalization.NumberStyles.HexNumber, null, out int glyph)) continue;
            Color c = f[2] == "b" ? Color.FromArgb(255, 255, 107, 107) : f[2] == "c" ? Color.FromArgb(255, 108, 203, 95) : f[2] == "d" ? Color.FromArgb(255, 150, 150, 150) : Colors.White;
            StackPanel item = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
            item.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Glyph = ((char)glyph).ToString(), FontSize = 18, Foreground = new SolidColorBrush(c) });
            item.Children.Add(new TextBlock { Text = f[1], FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(item);
        }
        if (row.Children.Count == 0) row.Children.Add(new TextBlock { Text = "Abra o Battery Control", FontSize = 13, Foreground = new SolidColorBrush(Colors.White) });
    }
}
