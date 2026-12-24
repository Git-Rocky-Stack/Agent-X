using AgentX.Mobile.Models;
using AgentX.Mobile.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgentX.Mobile.ViewModels;

/// <summary>The connection to the desktop app: its address, the token, and whether they work.</summary>
public sealed partial class SettingsViewModel(AgentXApiClient api, SettingsService settings) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyPropertyChangedFor(nameof(HasOwnAddress))]
    private string _address = settings.ApiUrl;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _token = string.Empty;

    [ObservableProperty]
    private Notice? _notice;

    /// <summary>What the desktop app reported about itself when it last answered.</summary>
    [ObservableProperty]
    private HealthDto? _desktop;

    public static string AppVersion => AppInfo.Current.VersionString;

    /// <summary>Whether the address was changed from the one the app starts with.</summary>
    public bool HasOwnAddress => Address.Trim() != AgentXApiClient.DefaultBaseUrl;

    private bool CanConnect => !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(Token);

    /// <summary>Reads the stored token, which only secure storage's asynchronous interface gives out.</summary>
    public async Task LoadAsync()
    {
        if (Token.Length == 0)
            Token = await settings.GetApiTokenAsync() ?? string.Empty;
    }

    /// <summary>Keeps the address and token, uses them from now on, and says whether Agent-X answers to them.</summary>
    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync(CancellationToken ct)
    {
        Desktop = null;
        Notice = Notice.Working("Connecting");

        try
        {
            // The client checks the address first, so one it refuses is never stored.
            var address = Address.Trim().TrimEnd('/');
            api.SetBaseUrl(address);
            settings.ApiUrl = address;
            Address = address;

            var token = Token.Trim();
            api.SetToken(token);
            var isKept = await settings.SetApiTokenAsync(token);

            var result = await api.GetHealthAsync(ct);
            Desktop = result.Data;
            Notice = (result.IsSuccess, isKept) switch
            {
                (false, _) => Notice.Fault(result.ErrorMessage),
                (true, false) => new Notice(Tone.Hold, "Connected. This phone could not store the token, so it will ask for it again after a restart."),
                _ => Notice.Done("Connected"),
            };
        }
        catch (ApiAddressException refused)
        {
            Notice = Notice.Fault(refused.Message);
        }
        catch (OperationCanceledException)
        {
            Notice = null;
        }
    }

    [RelayCommand]
    private void UseDefaultAddress() => Address = AgentXApiClient.DefaultBaseUrl;
}
