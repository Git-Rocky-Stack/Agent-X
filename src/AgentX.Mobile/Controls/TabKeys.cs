namespace AgentX.Mobile.Controls;

/// <summary>
/// The four pages as a bank of latching keys, the desktop app's control for a short set of choices.
/// It stands in for the platform's tab bar, whose items are built around an icon.
/// </summary>
public sealed class TabKeys : Grid
{
    private static readonly (string Name, string Route)[] Pages =
    [
        ("Documents", "//documents"), ("Search", "//search"), ("Chats", "//chats"), ("Settings", "//settings"),
    ];

    public static readonly BindableProperty CurrentProperty = BindableProperty.Create(
        nameof(Current), typeof(string), typeof(TabKeys), string.Empty,
        propertyChanged: (keys, _, _) => ((TabKeys)keys).ShowCurrent());

    /// <summary>Opens the Settings page, where the connection is made.</summary>
    public static Command OpenSettings { get; } = new(async () => await Shell.Current.GoToAsync("//settings", animate: false));

    public TabKeys()
    {
        ColumnSpacing = 4;
        foreach (var (name, route) in Pages)
        {
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var key = new Key { Text = name, MinimumWidthRequest = 0, HeightRequest = 56 };
            key.Command = new Command(async () =>
            {
                if (Current != name)
                    await Shell.Current.GoToAsync(route, animate: false);
            });
            this.Add(key, ColumnDefinitions.Count - 1);
        }

        ShowCurrent();
    }

    /// <summary>The title of the page this bank stands on.</summary>
    public string Current
    {
        get => (string)GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    private void ShowCurrent()
    {
        foreach (var key in Children.OfType<Key>())
            key.Latch(key.Text == Current);
    }
}
