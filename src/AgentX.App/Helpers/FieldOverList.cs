using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Serilog;
using Windows.System;

namespace AgentX.App.Helpers;

/// <summary>
/// A list worked from the field above it. The field keeps the focus: the arrows move the lit row and
/// Enter opens it. A screen reader follows the focus and would not hear of the row, so the field
/// speaks it.
/// </summary>
public sealed class FieldOverList
{
    private readonly TextBox _field;
    private readonly ListView _list;
    private readonly Func<object, Task> _openAsync;

    /// <param name="openAsync">Opens a row of the list.</param>
    public FieldOverList(TextBox field, ListView list, Func<object, Task> openAsync)
    {
        _field = field;
        _list = list;
        _openAsync = openAsync;
        field.KeyDown += OnFieldKeyDown;
        list.ItemClick += (_, args) => Open(args.ClickedItem);
    }

    /// <summary>Lights the first row. To be called whenever the list was filled anew.</summary>
    public void LightFirst()
    {
        _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        if (_list.SelectedItem is null) return;

        _list.ScrollIntoView(_list.SelectedItem);
        if (_field.Text.Length > 0) SpeakLitRow();
    }

    private void OnFieldKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                Open(_list.SelectedItem);
                break;
            case VirtualKey.Down:
                Move(1);
                break;
            case VirtualKey.Up:
                Move(-1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Move(int step)
    {
        var count = _list.Items.Count;
        if (count == 0) return;

        _list.SelectedIndex = (_list.SelectedIndex + step + count) % count;
        _list.ScrollIntoView(_list.SelectedItem);
        SpeakLitRow();
    }

    private void SpeakLitRow() =>
        FrameworkElementAutomationPeer.CreatePeerForElement(_field)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other,
            AutomationNotificationProcessing.MostRecent,
            _list.SelectedItem?.ToString() ?? string.Empty,
            "LitRow");

    private async void Open(object? row)
    {
        if (row is null) return;

        try
        {
            await _openAsync(row);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Row} could not be opened", row);
        }
    }
}
