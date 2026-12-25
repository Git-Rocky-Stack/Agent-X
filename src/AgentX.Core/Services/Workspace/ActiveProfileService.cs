using AgentX.Core.AI;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using Serilog;

namespace AgentX.Core.Services.Workspace;

/// <inheritdoc cref="IActiveProfileService"/>
public sealed class ActiveProfileService : IActiveProfileService
{
    private readonly IWorkspaceProfileService _profiles;
    private readonly IAiService _aiService;
    private volatile ProfileInUse? _current;

    public ActiveProfileService(IWorkspaceProfileService profiles, IAiService aiService)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
    }

    /// <inheritdoc />
    public ProfileInUse? Current => _current;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public async Task UseAsync(long id)
    {
        var profile = await _profiles.GetProfileAsync(id).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Workspace profile {id} does not exist and cannot be used.");

        // Asked for again also when it is in use already: the user may have picked another model since.
        await _aiService.UseProfileModelAsync(profile.ActiveModelId).ConfigureAwait(false);
        Show(Read(profile));
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        if (_current is null)
        {
            return;
        }

        await _aiService.UseProfileModelAsync(null).ConfigureAwait(false);
        Show(null);
    }

    /// <inheritdoc />
    public async Task UseDefaultAsync()
    {
        if (await _profiles.GetDefaultProfileAsync().ConfigureAwait(false) is { } profile)
        {
            await UseAsync(profile.Id).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task RefreshAsync()
    {
        if (_current is not { } before)
        {
            return;
        }

        if (await _profiles.GetProfileAsync(before.Id).ConfigureAwait(false) is not { } profile)
        {
            await StopAsync().ConfigureAwait(false);
            return;
        }

        var saved = Read(profile);
        if (saved.Model != before.Model)
        {
            await _aiService.UseProfileModelAsync(saved.Model).ConfigureAwait(false);
        }

        if (saved != before)
        {
            Show(saved);
        }
    }

    private static ProfileInUse Read(WorkspaceProfileEntity profile) => new(
        profile.Id,
        profile.Name,
        string.IsNullOrWhiteSpace(profile.ActiveModelId) ? null : profile.ActiveModelId.Trim(),
        CollectionSet.Parse(profile.ActiveCollectionIds));

    private void Show(ProfileInUse? profile)
    {
        _current = profile;
        Log.Information("Workspace profile in use: {ProfileId}", profile?.Id);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
