using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Vulbis.Launcher;

/// <summary>Which server, which game and which language: what a player sets once and does not see again.</summary>
internal sealed class SettingsView : DockPanel
{
    private const string Back = "M14.7 5.3 8 12l6.7 6.7 1.4-1.4L10.8 12l5.3-5.3z";

    private readonly LauncherState _state;
    private readonly Texts _texts;
    private readonly AutoCompleteBox _address;
    private readonly TextBlock _serverSays = Parts.Line(), _gameSays = Parts.Line();
    private readonly Button _choose;
    private readonly ProgressBar _copying = new() { Maximum = 1, IsVisible = false };

    public SettingsView(LauncherState state, Texts texts, Action back, Func<string, bool> language)
    {
        (_state, _texts) = (state, texts);
        _address = new() { ItemsSource = state.Preferences.Servers, PlaceholderText = texts.ServerHint, MinimumPrefixLength = 0 };
        var connect = Parts.Command(texts.Connect, () => state.ConnectAsync(_address.Text ?? ""));
        Parts.PressOnEnter(_address, connect);
        var addressRow = new DockPanel { HorizontalSpacing = 8 };
        SetDock(connect, Dock.Right);
        addressRow.Children.Add(connect); addressRow.Children.Add(_address);
        _choose = Parts.Command(texts.ChooseClient, ChooseAsync);

        var languages = new ComboBox { ItemsSource = new[] { "English", "Português (Brasil)" }, SelectedIndex = texts.GameLanguage == "pt" ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        languages.SelectionChanged += (_, _) =>
        {
            string chosen = languages.SelectedIndex == 1 ? "pt" : "en";
            if (chosen != texts.GameLanguage && !language(chosen)) languages.SelectedIndex = texts.GameLanguage == "pt" ? 1 : 0;
        };

        var title = Brand.Title(texts.Settings, 22);
        title.VerticalAlignment = VerticalAlignment.Center;
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(-8, 0, 0, 20), Children = { Parts.Drawing(Back, texts.Back, back), title } };
        SetDock(top, Dock.Top);
        Children.Add(top);
        Children.Add(new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 22,
                Children = { Part(texts.Server, addressRow, _serverSays), Part(texts.Game, _gameSays, _copying, _choose), Part(texts.Language, languages) },
            },
        });
        Fill();
        Show();
    }

    public void Fill() => _address.Text = _state.Preferences.Server;

    public void Show()
    {
        if (_state.Searching) Parts.Say(_serverSays, _texts.Searching);
        else if (_state.ServerProblem.Length > 0) Parts.Say(_serverSays, _state.ServerProblem, Brand.Bad);
        else Parts.Say(_serverSays, _state.Server is { } server ? _texts.ServerFound(server.Name) : "", Brand.Good);

        _copying.IsVisible = _state.Copying != null;
        _copying.Value = _state.Copying ?? 0;
        _choose.IsVisible = _state is { Copying: null, Client: null };
        if (_state.ClientProblem.Length > 0) Parts.Say(_gameSays, _state.ClientProblem, Brand.Bad);
        else if (_state is { Copying: null, Client: not null }) Parts.Say(_gameSays, _texts.ClientReady(GameClient.Supported.Version), Brand.Good);
        else Parts.Say(_gameSays, _texts.CopyExplained);
    }

    private async Task ChooseAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var start = _state.Found is { } found ? await storage.TryGetFolderFromPathAsync(found.Path) : null;
        var chosen = await storage.OpenFolderPickerAsync(new() { Title = _texts.ChooseClient, SuggestedStartLocation = start });
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } path) await _state.PrepareAsync(path);
    }

    private static StackPanel Part(string title, params Control[] content)
    {
        var part = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brand.Ivory } } };
        part.Children.AddRange(content);
        return part;
    }
}
