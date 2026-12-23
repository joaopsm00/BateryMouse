// Widget "Bateria" da Xbox Game Bar. O Battery Control escreve as porcentagens num arquivo na pasta
// deste pacote; aqui so le e desenha. A Game Bar cuida de mostrar por cima do jogo: nada entra no jogo.
using System;
using System.IO;
using Microsoft.Gaming.XboxGameBar;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Core;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Text;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using WinRT;

namespace BatteryWidget;

public static class Program
{
    [MTAThread] // app UWP exige MTA na entrada; cada janela ganha a propria thread
    static void Main() { Application.Start(p => { _ = new App(); }); }
}

public partial class App : Application
{
    public App()
    {
        // O motivo de uma falha fica em erro.txt, porque a Game Bar so mostra uma janela preta.
        UnhandledException += (s, e) => { try { File.WriteAllText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "erro.txt"), DateTime.Now + "\n" + e.Message + "\n" + e.Exception); } catch { } };
    }

    protected override void OnActivated(IActivatedEventArgs args)
    {
        if (args.Kind != ActivationKind.Protocol || args.As<IProtocolActivatedEventArgs>().Uri.Scheme != "ms-gamebarwidget") return;
        XboxGameBarWidgetActivatedEventArgs e = args.As<XboxGameBarWidgetActivatedEventArgs>();
        if (!e.IsLaunchActivation) return;
        // A Game Bar chama cada abertura em uma thread nova: tudo da tela precisa nascer aqui, nunca no App.
        BatteryView view = new();
        view.Attach(new XboxGameBarWidget(e, Window.Current.CoreWindow, view.Frame));
        Window.Current.Activate();
    }

    // So para teste (o widget nao aparece no menu Iniciar): abre numa segunda janela, com thread propria, como a Game Bar.
    protected override async void OnLaunched(LaunchActivatedEventArgs e)
    {
        System.Runtime.InteropServices.NativeLibrary.Load("Microsoft.Gaming.XboxGameBar.dll"); // falha aqui se faltar dependencia no pacote
        Window.Current.Content = new Grid();
        Window.Current.Activate();
        int id = 0;
        CoreApplicationView other = CoreApplication.CreateNewView();
        await other.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
        {
            _ = new BatteryView();
            Window.Current.Activate();
            id = ApplicationView.GetForCurrentView().Id;
        });
        await ApplicationViewSwitcher.TryShowAsStandaloneAsync(id);
    }
}

// Uma por janela. Guarda so objetos da thread em que nasceu.
sealed class BatteryView
{
    public readonly Frame Frame = new() { RequestedTheme = ElementTheme.Dark };
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
    readonly Border pill;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    XboxGameBarWidget? widget;
    string? drawn;

    public BatteryView()
    {
        pill = new Border { Child = row, Padding = new Thickness(12, 5, 12, 5), CornerRadius = new CornerRadius(15), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Shade(1);
        Frame.Content = new Grid { Children = { pill } }; // sem fundo: em volta da pilula aparece o jogo
        Window.Current.Content = Frame;
        Window.Current.Closed += (s, a) => { timer.Stop(); widget = null; };
        timer.Tick += (s, a) => Refresh();
        timer.Start();
        Refresh();
    }

    public void Attach(XboxGameBarWidget w)
    {
        widget = w;
        Shade(w.RequestedOpacity);
        // O evento pode chegar em outra thread.
        w.RequestedOpacityChanged += async (s, a) =>
        {
            double o = s.RequestedOpacity;
            await Frame.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Shade(o));
        };
    }

    // A transparencia escolhida na Game Bar vale para o fundo; os numeros continuam nitidos.
    void Shade(double opacity) { pill.Background = new SolidColorBrush(Color.FromArgb((byte)(150 * Math.Clamp(opacity, 0, 1)), 12, 12, 12)); }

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
            item.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Glyph = ((char)glyph).ToString(), FontSize = 17, Foreground = new SolidColorBrush(c) });
            item.Children.Add(new TextBlock { Text = f[1], FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(item);
        }
        if (row.Children.Count == 0) row.Children.Add(new TextBlock { Text = "Abra o Battery Control", FontSize = 13, Foreground = new SolidColorBrush(Colors.White) });
    }
}
