using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Vulbis.Launcher;

/// <summary>The only window: which server, which copy of the game and which account, in that order.</summary>
internal sealed class MainWindow : Window
{
    private static readonly IBrush Quiet = new SolidColorBrush(Color.Parse("#9AA3B2")), Warning = new SolidColorBrush(Color.Parse("#F2C46D")),
        Bad = new SolidColorBrush(Color.Parse("#F28B82"));

    private readonly Preferences _preferences;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Texts _texts;
    private readonly ServerApi _api;
    private readonly GameLauncher _games;

    private readonly AutoCompleteBox _address;
    private readonly Button _connect, _choose, _play;
    private readonly TextBlock _serverSays, _exposed, _clientSays, _accountSays;
    private readonly ProgressBar _copying = new() { Maximum = 1, IsVisible = false };
    private readonly TextBox _login, _password;
    private readonly CheckBox _newAccount;
    private readonly StackPanel _clientPart, _accountPart;
    private GameServer? _server;
    private ClientFolder? _client;

    public MainWindow(Preferences preferences)
    {
        _preferences = preferences;
        _texts = Texts.For(preferences.Language);
        _api = new(_http, _texts);
        _games = new(_http, _api, _texts);
        _games.AllClosed += () => Dispatcher.UIThread.Post(() => { if (!IsVisible) Close(); else Say(_accountSays!, ""); });

        Title = "Vulbis";
        Width = 460; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _address = new() { ItemsSource = preferences.Servers, Text = preferences.Servers.FirstOrDefault() ?? "", PlaceholderText = _texts.ServerHint, MinimumPrefixLength = 0 };
        _connect = Command(_texts.Connect, ConnectAsync);
        _serverSays = Line(); _exposed = Line(); _clientSays = Line(); _accountSays = Line();
        _choose = Command(_texts.ChooseClient, ChooseClientAsync);
        _login = new() { PlaceholderText = _texts.Login, Text = preferences.Login };
        _password = new() { PlaceholderText = _texts.Password, PasswordChar = '•' };
        _newAccount = new() { Content = _texts.NewAccount };
        _play = Command(_texts.Play, PlayAsync);
        _play.Classes.Add("accent"); _play.HorizontalAlignment = HorizontalAlignment.Stretch;

        var addressRow = new DockPanel { HorizontalSpacing = 8 };
        DockPanel.SetDock(_connect, Dock.Right);
        addressRow.Children.Add(_connect); addressRow.Children.Add(_address);

        _clientPart = Part(_texts.Game, _clientSays, _copying, _choose);
        _accountPart = Part(_texts.Account, _login, _password, _newAccount, _play, _accountSays);
        _clientPart.IsVisible = _accountPart.IsVisible = false;

        var language = Command(_texts.OtherLanguage, ChangeLanguageAsync);
        language.HorizontalAlignment = HorizontalAlignment.Right; language.Background = Brushes.Transparent; language.Foreground = Quiet;

        Content = new StackPanel
        {
            Margin = new Thickness(24, 16, 24, 24), Spacing = 20,
            Children = { language, Part(_texts.Server, addressRow, _serverSays, _exposed), _clientPart, _accountPart },
        };
        _address.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) _connect.RaiseEvent(new(Button.ClickEvent)); };
        _password.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) _play.RaiseEvent(new(Button.ClickEvent)); };
        // The open games ask their questions through this program: it leaves with the last one.
        Closing += (_, e) => { if (_games.Open > 0) { e.Cancel = true; Hide(); } };
        Opened += (_, _) => { if (_address.Text is { Length: > 0 }) _connect.RaiseEvent(new(Button.ClickEvent)); };
    }

    private async Task ConnectAsync()
    {
        _server = null;
        _clientPart.IsVisible = _accountPart.IsVisible = false;
        Say(_exposed, ""); Say(_serverSays, _texts.Searching);
        string typed = _address.Text?.Trim() ?? "";
        try
        {
            var server = await _api.FindAsync(typed);
            if (!server.Online) throw new LauncherException(_texts.Offline);
            _server = server;
        }
        catch (LauncherException ex) { Say(_serverSays, ex.Message, Bad); return; }

        _preferences.Remember(typed);
        _preferences.Save();
        Say(_serverSays, _texts.ServerFound(_server.Name, _server.Client));
        Say(_exposed, ServerAddress.IsExposed(_server.Api) ? _texts.Exposed : "", Warning);
        _newAccount.IsVisible = _server.OpenRegistration;
        _newAccount.IsChecked = false;
        _clientPart.IsVisible = true;

        var copy = Preferences.Copy(_server.Client);
        if (copy is { Exists: true, IsOurs: true }) UseClient(copy);
        else { Say(_clientSays, _texts.CopyExplained); _choose.IsVisible = true; }
    }

    private async Task ChooseClientAsync()
    {
        if (_server is not { } server) return;
        var start = Directory.Exists(_preferences.Source) ? await StorageProvider.TryGetFolderFromPathAsync(_preferences.Source) : null;
        var chosen = await StorageProvider.OpenFolderPickerAsync(new() { Title = _texts.ChooseClient, SuggestedStartLocation = start });
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;

        var source = new ClientFolder(path);
        if (!source.Exists) { Say(_clientSays, _texts.NotAClient, Bad); return; }
        if (source.Version != server.Client) { Say(_clientSays, _texts.WrongVersion(source.Version, server.Client), Bad); return; }
        _preferences.Source = path;
        _preferences.Save();

        Say(_clientSays, _texts.CopyExplained);
        _copying.IsVisible = true; _choose.IsVisible = false; _connect.IsEnabled = false;
        try
        {
            string destination = Preferences.Copy(server.Client).Path;
            UseClient(await Task.Run(() => source.CopyTo(destination, done => Dispatcher.UIThread.Post(() => _copying.Value = done), CancellationToken.None)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(_clientSays, _texts.CopyFailed(ex.Message), Bad);
            _choose.IsVisible = true;
        }
        finally { _copying.IsVisible = false; _connect.IsEnabled = true; }
    }

    private void UseClient(ClientFolder client)
    {
        _client = client;
        Say(_clientSays, _texts.ClientReady(client.Version));
        _choose.IsVisible = false;
        _accountPart.IsVisible = true;
        (_login.Text is { Length: > 0 } ? _password : _login).Focus();
    }

    private async Task PlayAsync()
    {
        if (_server is not { } server || _client is not { } client) return;
        string login = _login.Text?.Trim() ?? "", password = _password.Text ?? "";
        Say(_accountSays, _texts.Opening);
        try
        {
            if (_newAccount is { IsVisible: true, IsChecked: true }) await _api.CreateAccountAsync(server, login, password);
            _newAccount.IsChecked = false;
            var session = await _api.SignInAsync(server, login, password);
            _preferences.Login = login;
            _preferences.Save();
            await _games.StartAsync(server, session, client);
            _password.Text = "";
            Say(_accountSays, _texts.Opened);
        }
        catch (Exception ex) when (ex is LauncherException or IOException or UnauthorizedAccessException) { Say(_accountSays, ex.Message, Bad); }
    }

    private Task ChangeLanguageAsync()
    {
        if (_games.Open > 0) return Task.CompletedTask;
        _preferences.Language = _texts.GameLanguage == "pt" ? "en" : "pt";
        _preferences.Save();
        var next = new MainWindow(_preferences);
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = next;
        next.Show();
        Close();
        return Task.CompletedTask;
    }

    /// <summary>A button that waits for its work before it can be pressed again.</summary>
    private static Button Command(string text, Func<Task> work)
    {
        var button = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await work(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private static StackPanel Part(string title, params Control[] content)
    {
        var part = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold } } };
        part.Children.AddRange(content);
        return part;
    }

    private static TextBlock Line() => new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Quiet };

    private static void Say(TextBlock line, string text, IBrush? color = null)
    {
        line.Text = text;
        line.Foreground = color ?? Quiet;
        line.IsVisible = text.Length > 0;
    }
}
