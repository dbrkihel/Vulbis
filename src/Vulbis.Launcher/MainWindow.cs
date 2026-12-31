using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Vulbis.Launcher;

/// <summary>The only window: the brand on one side and, on the other, the way into the game or the settings.</summary>
internal sealed class MainWindow : Window
{
    private readonly Preferences _preferences;
    private readonly Texts _texts;
    private readonly LauncherState _state;
    private readonly GameLauncher _games;
    private readonly PlayView _play;
    private readonly SettingsView _settings;
    private readonly ContentControl _side = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    public MainWindow(Preferences preferences, bool settings = false)
    {
        _preferences = preferences;
        _texts = Texts.For(preferences.Language);
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var api = new ServerApi(http, _texts);
        _state = new(preferences, api, _texts, GameClient.Supported);
        _games = new(http, api, _texts);
        _play = new(_state, api, _games, _texts, ShowSettings);
        _settings = new(_state, _texts, () => _side.Content = _play, ChangeLanguage);
        _side.Content = settings ? _settings : _play;

        Title = "Vulbis";
        Icon = new(AssetLoader.Open(new Uri("avares://VulbisLauncher/favicon.ico")));
        Width = 860; Height = 520; CanResize = false;
        Background = Brand.Background;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var brand = new Panel { Children = { Brand.Leaves(360), Brand.Logo(190) } };
        var side = new Border { Background = Brand.Surface, Padding = new Thickness(40, 28), Child = _side };
        Grid.SetColumn(side, 1);
        Content = new Grid { ColumnDefinitions = new("*,440"), Children = { brand, side } };

        _state.Changed += () => Dispatcher.UIThread.Post(() => { _play.Show(); _settings.Show(); });
        _games.AllClosed += () => Dispatcher.UIThread.Post(() => { if (!IsVisible) Close(); else _play.GameClosed(); });
        // The open games ask their questions through this program: it leaves with the last one.
        Closing += (_, e) => { if (_games.Open > 0) { e.Cancel = true; Hide(); } };
        Opened += async (_, _) => await _state.ConnectAsync(preferences.Server);
    }

    private void ShowSettings()
    {
        _settings.Fill();
        _side.Content = _settings;
    }

    /// <summary>The whole window is made again in the other language. Not while a game or a copy needs this one.</summary>
    private bool ChangeLanguage(string language)
    {
        if (_games.Open > 0 || _state.Copying != null) return false;
        _preferences.Language = language;
        _preferences.Save();
        var next = new MainWindow(_preferences, settings: true);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = next;
        next.WindowStartupLocation = WindowStartupLocation.Manual; next.Position = Position;
        next.Show();
        Close();
        return true;
    }
}
