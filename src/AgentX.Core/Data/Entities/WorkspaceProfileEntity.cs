namespace AgentX.Core.Data.Entities;

/// <summary>
/// Represents a saved workspace profile: a named preset with a model, a list of
/// collection IDs and the user's notes.
/// <see cref="Services.Workspace.IActiveProfileService"/> puts a profile into use.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ActiveCollectionIds"/> is stored as a comma-separated string of
/// <c>long</c> IDs (e.g. <c>"1,4,12"</c>) so that the entity remains self-contained
/// without a join table.  <see cref="Services.Collections.CollectionSet"/> reads and
/// writes this form.
/// </para>
/// <para>
/// <see cref="CustomSettings"/> holds the notes the user keeps with the profile.  The
/// column kept its first name; nothing reads the text.
/// </para>
/// <para>
/// Only one profile should have <see cref="IsDefault"/> set to <c>true</c> at any
/// given time.  <see cref="Services.Workspace.WorkspaceProfileService.SetDefaultProfileAsync"/>
/// promotes the target and clears every other profile in a single UPDATE statement.
/// </para>
/// </remarks>
public class WorkspaceProfileEntity
{
    /// <summary>Gets or sets the primary key.</summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the display name shown in the profile picker.
    /// Must not be null or empty.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional user-supplied description of the profile's purpose.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the model that answers while this profile is in use
    /// (e.g. <c>"llama3.1:8b"</c>, <c>"mistral:latest"</c>), or <c>null</c> for the one
    /// from Settings.
    /// </summary>
    public string? ActiveModelId { get; set; }

    /// <summary>
    /// Gets or sets a comma-separated list of <see cref="CollectionEntity.Id"/> values
    /// (e.g. <c>"1,4,12"</c>) that Ask Your Files and Search look in while this profile is
    /// in use, or <c>null</c> for every document.
    /// </summary>
    public string? ActiveCollectionIds { get; set; }

    /// <summary>
    /// Gets or sets the user's notes. Nothing in the application interprets them.
    /// </summary>
    public string? CustomSettings { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this profile is put into use when the
    /// application starts. At most one profile carries this flag.
    /// </summary>
    public bool IsDefault { get; set; }

    /// <summary>Gets or sets the UTC timestamp when this profile was first created.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the most recent update to any field on
    /// this profile, including <see cref="IsDefault"/> changes.
    /// </summary>
    public DateTime UpdatedAt { get; set; }
}
