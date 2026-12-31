using Avalonia.Controls;
using Avalonia.Layout;

namespace Vulbis.Launcher;

/// <summary>The first thing a player sees: the account and the button. What is missing is told here and solved in the settings.</summary>
internal sealed class PlayView : DockPanel
{
    private const string Gear = "M19.4 13a7.6 7.6 0 0 0 0-2l2-1.6-2-3.4-2.4 1a7.4 7.4 0 0 0-1.7-1L15 3.5h-4l-.4 2.5a7.4 7.4 0 0 0-1.7 1l-2.4-1-2 3.4L6.6 11a7.6 7.6 0 0 0 0 2l-2.1 1.6 2 3.4 2.4-1a7.4 7.4 0 0 0 1.7 1l.4 2.5h4l.4-2.5a7.4 7.4 0 0 0 1.7-1l2.4 1 2-3.4zM13 15.2a3.2 3.2 0 1 1 0-6.4 3.2 3.2 0 0 1 0 6.4z";

    private readonly LauncherState _state;
    private readonly ServerApi _api;
    private readonly GameLauncher _games;
    private readonly Texts _texts;
    private readonly TextBlock _server = Parts.Line(), _missing = Parts.Line(), _says = Parts.Line(), _exposed = Parts.Line();
    private readonly TextBox _login, _password;
    private readonly CheckBox _newAccount;
    private readonly Button _play, _solve;
    private readonly ProgressBar _copying = new() { Maximum = 1, IsVisible = false };
    private readonly StackPanel _form;
    private Func<Task> _solution = () => Task.CompletedTask;

    public PlayView(LauncherState state, ServerApi api, GameLauncher games, Texts texts, Action settings)
    {
        (_state, _api, _games, _texts) = (state, api, games, texts);
        Settings = settings;
        _login = new() { PlaceholderText = texts.Login, Text = state.Preferences.Login, MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center };
        _password = new() { PlaceholderText = texts.Password, PasswordChar = '•', MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center };
        _newAccount = new() { Content = texts.NewAccount };
        _play = Parts.Command(texts.Play, PlayAsync, main: true);
        _solve = Parts.Command("", () => _solution(), main: true);
        _form = new() { Spacing = 12, Children = { _login, _password, _newAccount, _play, _says, _exposed } };
        Parts.PressOnEnter(_login, _play); Parts.PressOnEnter(_password, _play);

        var top = new DockPanel { Children = { Right(Parts.Drawing(Gear, texts.Settings, settings)), _server } };
        _server.VerticalAlignment = VerticalAlignment.Center;
        SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(new StackPanel
        {
            Spacing = 16, VerticalAlignment = VerticalAlignment.Center,
            Children = { Brand.Title(texts.Welcome), _missing, _copying, _solve, _form },
        });
        Show();
    }

    private Action Settings { get; }

    public void Show()
    {
        Parts.Say(_server, _state.Searching ? _texts.Searching : _state.Server is { } found ? "● " + (found.Name.Length > 0 ? found.Name : _texts.Server) : "", _state.Server != null ? Brand.Good : null);
        bool ready = _state is { Server: not null, Client: not null };
        bool started = _form.IsVisible;
        _form.IsVisible = ready;
        _newAccount.IsVisible = _state.Server is { OpenRegistration: true };
        Parts.Say(_exposed, _state.Server is { } server && ServerAddress.IsExposed(server.Api) ? _texts.Exposed : "", Brand.Warning);
        _copying.IsVisible = _state.Copying != null;
        _copying.Value = _state.Copying ?? 0;
        if (ready) { Miss("", null, null); if (!started) (_login.Text is { Length: > 0 } ? _password : _login).Focus(); }
        else if (_state.Copying != null) Miss(_texts.CopyExplained, null, null);
        else if (_state.Searching) Miss("", null, null);
        else if (_state.ServerProblem.Length > 0) Miss(_state.ServerProblem, _texts.TryAgain, () => _state.ConnectAsync(_state.Preferences.Server));
        else if (_state.Server == null) Miss(_texts.NoServer, _texts.OpenSettings, OpenSettings);
        else if (_state.ClientProblem.Length > 0) Miss(_state.ClientProblem, _texts.OpenSettings, OpenSettings);
        else if (_state.Found is { } installed) Miss(_texts.GameFound + " " + _texts.CopyExplained, _texts.Prepare, () => _state.PrepareAsync(installed.Path));
        else Miss(_texts.NoGame(GameClient.Supported.Version), _texts.OpenSettings, OpenSettings);
    }

    public void GameClosed() => Parts.Say(_says, "");

    private Task OpenSettings() { Settings(); return Task.CompletedTask; }

    private void Miss(string text, string? action, Func<Task>? solution)
    {
        Parts.Say(_missing, text);
        _solve.IsVisible = solution != null;
        if (solution == null) return;
        _solve.Content = action;
        _solution = solution;
    }

    private async Task PlayAsync()
    {
        if (_state is not { Server: { } server, Client: { } client }) return;
        string login = _login.Text?.Trim() ?? "", password = _password.Text ?? "";
        Parts.Say(_says, _texts.Opening);
        try
        {
            if (_newAccount is { IsVisible: true, IsChecked: true }) await _api.CreateAccountAsync(server, login, password);
            _newAccount.IsChecked = false;
            var session = await _api.SignInAsync(server, login, password);
            _state.Preferences.Login = login;
            _state.Preferences.Save();
            await _games.StartAsync(server, session, client);
            _password.Text = "";
            Parts.Say(_says, _texts.Opened);
        }
        catch (Exception ex) when (ex is LauncherException or IOException or UnauthorizedAccessException) { Parts.Say(_says, ex.Message, Brand.Bad); }
    }

    private static Control Right(Control control) { SetDock(control, Dock.Right); return control; }
}
