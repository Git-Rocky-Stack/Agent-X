using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Controls;

/// <summary>
/// Lettering on a plate, in tracked capitals. A title is cut into the metal, with a catch of light
/// under each letter and shadow above it, and can run on into a milled line; a label is printed.
/// <para>
/// The words stay as written in the resource files: the capitals are made here, in the reader's own
/// language, and a screen reader is given the original. A field that names this label in
/// <c>AutomationProperties.LabeledBy</c> is announced with the same words.
/// </para>
/// </summary>
public sealed partial class EngravedLabel : Control
{
    private TextBlock? _ink;
    private TextBlock? _light;
    private TextBlock? _shadow;
    private FrameworkElement? _rule;
    private ColumnDefinition? _textColumn;
    private ColumnDefinition? _ruleColumn;

    public EngravedLabel()
    {
        DefaultStyleKey = typeof(EngravedLabel);
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(EngravedLabel),
        new PropertyMetadata(string.Empty, static (d, _) => ((EngravedLabel)d).ShowText()));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty IsCutProperty = DependencyProperty.Register(
        nameof(IsCut), typeof(bool), typeof(EngravedLabel),
        new PropertyMetadata(false, static (d, _) => ((EngravedLabel)d).ShowForm()));

    /// <summary>Cut into the metal rather than printed on it.</summary>
    public bool IsCut
    {
        get => (bool)GetValue(IsCutProperty);
        set => SetValue(IsCutProperty, value);
    }

    public static readonly DependencyProperty HasRuleProperty = DependencyProperty.Register(
        nameof(HasRule), typeof(bool), typeof(EngravedLabel),
        new PropertyMetadata(false, static (d, _) => ((EngravedLabel)d).ShowForm()));

    /// <summary>Runs on into a milled line that fills the rest of the width. The text then keeps to one line.</summary>
    public bool HasRule
    {
        get => (bool)GetValue(HasRuleProperty);
        set => SetValue(HasRuleProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _ink = GetTemplateChild("PART_Ink") as TextBlock;
        _light = GetTemplateChild("PART_Light") as TextBlock;
        _shadow = GetTemplateChild("PART_Shadow") as TextBlock;
        _rule = GetTemplateChild("PART_Rule") as FrameworkElement;
        _textColumn = GetTemplateChild("PART_TextColumn") as ColumnDefinition;
        _ruleColumn = GetTemplateChild("PART_RuleColumn") as ColumnDefinition;
        ShowText();
        ShowForm();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LabelPeer(this);

    private void ShowText()
    {
        if (_ink is null || _light is null || _shadow is null) return;

        _ink.Text = _light.Text = _shadow.Text = (Text ?? string.Empty).ToUpper(CultureInfo.CurrentUICulture);
    }

    private void ShowForm()
    {
        if (_ink is null || _light is null || _shadow is null || _rule is null || _textColumn is null || _ruleColumn is null) return;

        _light.Visibility = _shadow.Visibility = IsCut ? Visibility.Visible : Visibility.Collapsed;
        _rule.Visibility = HasRule ? Visibility.Visible : Visibility.Collapsed;

        // Wrapping needs a bounded width, which an Auto column never gives.
        _textColumn.Width = HasRule ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        _ruleColumn.Width = HasRule ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        foreach (var text in new[] { _ink, _light, _shadow })
        {
            text.TextWrapping = HasRule ? TextWrapping.NoWrap : TextWrapping.Wrap;
        }
    }
    /// <summary>One piece of text with the words as written, for screen readers and for the fields it labels.</summary>
    private sealed partial class LabelPeer(EngravedLabel owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetClassNameCore() => nameof(EngravedLabel);

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? owner.Text ?? string.Empty : name;
        }
    }
}
