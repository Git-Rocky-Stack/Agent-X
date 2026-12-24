using System.ComponentModel;
using System.Globalization;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Serilog;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AgentX.App.Views;

/// <summary>
/// Plugin Manager page: Two-panel master/detail layout with a scrollable plugin
/// list sidebar on the left and a full detail panel on the right. Handles file
/// picker for plugin installation, toggle enable/disable, and uninstall actions.
/// </summary>
public sealed partial class PluginManagerPage : Page
{
    /// <summary>Set while an enable or disable started from the detail switch runs.</summary>
    private bool _pluginChangeInFlight;

    public PluginManagerViewModel ViewModel { get; }

    public PluginManagerPage()
    {
        ViewModel = PageViewModelFactory.Create<PluginManagerViewModel>();
        ViewModel.ConfirmDestructiveActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        InitializeComponent();

        ViewModel.FilePickerRequested += OnFilePickerRequestedAsync;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        Loaded += async (_, _) =>
        {
            await ViewModel.InitializeAsync();
            if (ViewModel.FocusedPluginId > 0)
            {
                // Operations sent the user here for the first row
                PluginRepeater.GetOrCreateElement(0).StartBringIntoView();
            }
        };
    }

    // -- File picker --

    /// <summary>
    /// Shows a file picker for .agentx-plugin / .zip files and returns the
    /// selected path, or null if the user cancelled.
    /// </summary>
    private async Task<string?> OnFilePickerRequestedAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.SuggestedStartLocation = PickerLocationId.Downloads;
            picker.FileTypeFilter.Add(".agentx-plugin");
            picker.FileTypeFilter.Add(".zip");

            // Initialize the picker with the current window handle (required for WinUI 3)
            var window = App.MainWindow;
            var hwnd = WindowNative.GetWindowHandle(window);
            InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();

            if (file is not null)
            {
                Log.Debug("Plugin file selected: {Path}", file.Path);
                return file.Path;
            }

            Log.Debug("File picker cancelled by user");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to show file picker for plugin installation");
            return null;
        }
    }

    // -- Selection: master/detail binding --

    /// <summary>
    /// Uninstalls the selected plugins. Uninstall removes files from disk and cannot be undone,
    /// so the view model asks for confirmation first, the same way as for a single plugin.
    /// </summary>
    private async void OnBulkUninstallPluginsClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.BulkUninstallCommand.ExecuteAsync(null);
    }

    /// <summary>Opens the plugin whose row was clicked.</summary>
    private void OnPluginItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PluginDisplayItem plugin })
        {
            ViewModel.ShowPluginCommand.Execute(plugin);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PluginManagerViewModel.OpenPlugin))
        {
            if (ViewModel.OpenPlugin is { } plugin)
            {
                PopulateDetailPanel(plugin);
            }

            DetailPanel.Visibility = VisibleWhen(ViewModel.OpenPlugin is not null);
            EmptyStatePanel.Visibility = VisibleWhen(ViewModel.OpenPlugin is null);
        }
        else if (e.PropertyName == nameof(PluginManagerViewModel.FocusedPluginSourceLabel))
        {
            ShowArrival();
        }
    }

    /// <summary>
    /// Populates all named elements in the detail panel with data from
    /// the given <see cref="PluginDisplayItem"/>.
    /// </summary>
    private void PopulateDetailPanel(PluginDisplayItem plugin)
    {
        ShowArrival();

        DetailName.Text = plugin.Name;
        DetailAuthor.Text = $"{plugin.Author}, v{plugin.Version}";
        DetailDescription.Text = plugin.Description;
        DetailDescription.Visibility = VisibleWhen(!string.IsNullOrWhiteSpace(plugin.Description));

        // Unhooked while it is set, so that showing a plugin does not switch it.
        DetailToggle.Toggled -= OnPluginToggled;
        DetailToggle.IsOn = plugin.IsEnabled;
        DetailToggle.Tag = plugin.Id;
        DetailToggle.Toggled += OnPluginToggled;

        DetailType.Text = plugin.TypeLabel;
        DetailInstalledAt.Text = plugin.InstalledAtFormatted;
        DetailLastActivated.Text = plugin.LastActivatedAtFormatted;
        DetailPluginId.Text = plugin.PluginId;
        DetailInstallPath.Text = plugin.InstallPath;

        DetailSettings.Visibility = VisibleWhen(plugin.HasSettings);
        DetailSettingsJson.Text = plugin.SettingsJson ?? string.Empty;

        var hasReadme = !string.IsNullOrWhiteSpace(plugin.ReadmeContent);
        DetailDocumentation.Visibility = VisibleWhen(hasReadme);
        DetailReadmeContent.Segments = hasReadme ? Helpers.MarkdownParser.Parse(plugin.ReadmeContent!) : null;
    }

    private static Visibility VisibleWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowArrival() =>
        DetailArrival.Text = ViewModel.OpenPlugin?.IsFocused == true ? ViewModel.FocusedPluginSourceLabel : string.Empty;

    // -- Plugin actions: event handlers for data-template items --

    /// <summary>
    /// Handles the ToggleSwitch Toggled event. The plugin ID is stored in the Tag property so
    /// the correct command can be dispatched. Once the command has finished, the switch shows the
    /// state the plugin is in: a failed enable leaves it disabled, so the
    /// switch flips back instead of reading Active over a plugin that is not running. One change
    /// runs at a time; a flip while one runs is undone when it settles.
    /// </summary>
    private async void OnPluginToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { Tag: long pluginId } toggle || _pluginChangeInFlight)
        {
            return;
        }

        _pluginChangeInFlight = true;
        try
        {
            if (toggle.IsOn)
            {
                await ViewModel.EnablePluginCommand.ExecuteAsync(pluginId);
            }
            else
            {
                await ViewModel.DisablePluginCommand.ExecuteAsync(pluginId);
            }
        }
        finally
        {
            _pluginChangeInFlight = false;
        }

        ShowOpenPluginState();
    }

    /// <summary>
    /// Sets the detail switch and last activation of the plugin on show from its
    /// real state, which may be another plugin than the one toggled if another was opened
    /// meanwhile. Toggled is unhooked while the switch is set, so this starts no change.
    /// </summary>
    private void ShowOpenPluginState()
    {
        if (ViewModel.OpenPlugin is not { } plugin)
        {
            return;
        }

        DetailLastActivated.Text = plugin.LastActivatedAtFormatted;

        DetailToggle.Toggled -= OnPluginToggled;
        DetailToggle.IsOn = plugin.IsEnabled;
        DetailToggle.Toggled += OnPluginToggled;
    }

    /// <summary>Uninstalls the open plugin. The view model asks for confirmation first.</summary>
    private async void OnUninstallPluginClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.OpenPlugin is { } plugin)
        {
            await ViewModel.UninstallPluginCommand.ExecuteAsync(plugin.Id);
        }
    }

    // -- Helper: empty state visibility --

    /// <summary>Visible when the list was read and no plugin is installed.</summary>
    private Visibility HasNoPlugins(int pluginCount, bool isLoading, Outcome? outcome) =>
        pluginCount == 0 && !isLoading && outcome?.IsFailure != true ? Visibility.Visible : Visibility.Collapsed;
}
