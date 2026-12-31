using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Vulbis.Launcher;

/// <summary>The pieces both views are made of.</summary>
internal static class Parts
{
    /// <summary>A button that waits for its work before it can be pressed again.</summary>
    public static Button Command(string text, Func<Task> work, bool main = false)
    {
        var button = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        if (main) { button.Classes.Add("accent"); button.HorizontalAlignment = HorizontalAlignment.Stretch; button.MinHeight = 42; button.FontWeight = FontWeight.SemiBold; }
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await work(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    /// <summary>A button that is only a drawing: its name is for the tooltip and for screen readers.</summary>
    public static Button Drawing(string geometry, string name, Action work)
    {
        var button = new Button { Background = Brushes.Transparent, Padding = new(8), Content = new PathIcon { Data = Geometry.Parse(geometry), Width = 20, Height = 20, Foreground = Brand.Quiet } };
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => work();
        return button;
    }

    public static TextBlock Line() => new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brand.Quiet };

    public static void Say(TextBlock line, string text, IBrush? color = null)
    {
        line.Text = text;
        line.Foreground = color ?? Brand.Quiet;
        line.IsVisible = text.Length > 0;
    }

    public static void PressOnEnter(Control from, Button button)
        => from.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
}
