using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Doca;

/// <summary>
/// First run: one short screen saying where things went (the taskbar just vanished) and the four choices that
/// matter most. Everything applies at once, like in Preferências; closing it any way is fine.
/// </summary>
internal sealed class WelcomeWindow : Window
{
    private static WelcomeWindow? open;

    public static void ShowSingle(DocaConfig cfg)
    {
        if (open == null)
        {
            open = new WelcomeWindow(cfg);
            open.Closed += (_, _) => open = null;
            open.Show();
        }
        open.Activate();
    }

#pragma warning disable WPF0001 // Fluent ThemeMode is marked experimental
    private WelcomeWindow(DocaConfig cfg)
    {
        ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
        Look.ApplyAccent(Resources, Look.Accent);
        Title = "Boas-vindas ao Doca";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily(cfg.Font);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        UseLayoutRounding = true;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var body = new StackPanel { Margin = new Thickness(32, 20, 32, 24) };
        var logo = SettingsWindow.LogoTile(60, 14);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        body.Children.Add(logo);
        body.Children.Add(new TextBlock { Text = "Boas-vindas ao Doca", FontSize = Look.Large, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 16) });

        // Named by what it does, not by feature: these three are how you get around from now on.
        body.Children.Add(SettingsWindow.Card(
            Place("\uE74B", "Seus apps", "Encoste o mouse na borda de baixo da tela para abrir a Dock."),
            Place("\uE823", "Painel", "Clique no relógio, no alto da tela: música, Wi-Fi, volume, notificações."),
            Place("\uE721", "Busca", "Alt+Espaço abre apps e configurações e faz contas.")));

        body.Children.Add(SettingsWindow.Card(
            SettingsWindow.Row("No topo da tela", "A barra completa tem também os menus do app e os ícones da bandeja.",
                SettingsWindow.TopChoice(cfg, () => Changed(Apply.Screens))),
            SettingsWindow.Toggle("Ocultar a Dock automaticamente", "Desligado: ela fica sempre à vista.",
                () => cfg.AutoHideDock, v => { cfg.AutoHideDock = v; Changed(Apply.Dock); }),
            SettingsWindow.Toggle("Esconder a barra de tarefas do Windows", "Ela volta quando você sai do Doca.",
                () => cfg.HideTaskbar, v => { cfg.HideTaskbar = v; Changed(Apply.Taskbar); }),
            SettingsWindow.Toggle("Iniciar com o Windows", null, () => Startup.Enabled, _ => Startup.Toggle())));

        body.Children.Add(new TextBlock
        {
            Text = "Para mudar isso depois, ou sair do Doca, use o botão direito no relógio.",
            FontSize = Look.Small, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 16),
        });
        var start = new Button { Content = "Começar a usar", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(28, 8, 28, 9) };
        start.SetResourceReference(StyleProperty, "AccentButtonStyle");
        start.Click += (_, _) => Close();
        body.Children.Add(start);
        Content = body;

        void Changed(Apply what)
        {
            cfg.Save();
            App.ApplySettings(what);
        }
    }

    private static Grid Place(string glyph, string title, string text)
    {
        var g = new Grid { Margin = new Thickness(0, 11, 0, 11) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var tile = SettingsWindow.IconTile(glyph, Look.Accent, Look.AccentFill, 30);
        tile.Margin = new Thickness(0, 0, 14, 0);
        g.Children.Add(tile);
        var texts = SettingsWindow.RowText(title, text);
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);
        return g;
    }
}
