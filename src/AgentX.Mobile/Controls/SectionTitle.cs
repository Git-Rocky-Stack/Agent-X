namespace AgentX.Mobile.Controls;

/// <summary>A title engraved in the metal, with the line milled after it.</summary>
public sealed class SectionTitle : Grid
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text), typeof(string), typeof(SectionTitle), string.Empty,
        propertyChanged: (title, _, text) => ((SectionTitle)title)._words.Text = (string)text);

    public static readonly BindableProperty IsPageTitleProperty = BindableProperty.Create(
        nameof(IsPageTitle), typeof(bool), typeof(SectionTitle), false,
        propertyChanged: (title, _, _) => ((SectionTitle)title).Engrave());

    private readonly Label _words = new() { VerticalOptions = LayoutOptions.Center };

    public SectionTitle()
    {
        ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)];
        ColumnSpacing = 12;

        var line = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { Groove("MilledLow"), Groove("MilledHigh") },
        };

        this.Add(_words, 0);
        this.Add(line, 1);
        Engrave();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Whether this names the page rather than a part of it.</summary>
    public bool IsPageTitle
    {
        get => (bool)GetValue(IsPageTitleProperty);
        set => SetValue(IsPageTitleProperty, value);
    }

    private void Engrave()
    {
        _words.SetDynamicResource(StyleProperty, IsPageTitle ? "PageTitleWords" : "SectionTitleWords");
        SemanticProperties.SetHeadingLevel(_words, IsPageTitle ? SemanticHeadingLevel.Level1 : SemanticHeadingLevel.Level2);
    }

    private static BoxView Groove(string style)
    {
        var groove = new BoxView { HeightRequest = 1 };
        groove.SetDynamicResource(StyleProperty, style);
        return groove;
    }
}
