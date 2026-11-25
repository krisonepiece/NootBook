namespace NootBook.Desktop.ViewModels;

/// <summary>Hosts the application settings sections.</summary>
public sealed class SettingsViewModel(AiSettingsViewModel ai, NootBook.Package.Sqlite.SqliteLearningStore? learning = null) : ViewModelBase
{
    /// <summary>Existing AI provider configuration.</summary>
    public AiSettingsViewModel Ai { get; } = ai;
    internal NootBook.Package.Sqlite.SqliteLearningStore? Learning { get; } = learning;

    /// <summary>Opens on the updates section, for the start-up update notice.</summary>
    internal bool ShowUpdates { get; init; }
}
