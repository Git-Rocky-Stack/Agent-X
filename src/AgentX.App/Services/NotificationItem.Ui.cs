using AgentX.App.Controls;

namespace AgentX.App.Services;

/// <summary>
/// WinUI-only presentation members for <see cref="NotificationItem"/>.
/// Kept in a separate partial so the core notification model in
/// <c>NotificationService.cs</c> stays UI-framework-free and can be compiled
/// into non-WinUI projects (e.g. the unit-test project links it directly).
/// </summary>
public partial class NotificationItem
{
    /// <summary>The LED in front of the notification.</summary>
    public LampState Lamp => Severity switch
    {
        NotificationSeverity.Success => LampState.Go,
        NotificationSeverity.Warning => LampState.Hold,
        NotificationSeverity.Error => LampState.NoGo,
        _ => LampState.Scope,
    };
}
