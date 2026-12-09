using CommunityToolkit.Mvvm.ComponentModel;

namespace NexGrades.App.Features.Settings;

/// <summary>
/// State of the reset-database dialog. Removing all data is destructive, so the confirm button is enabled only while
/// the user has ticked the acknowledgement.
/// </summary>
public sealed partial class ResetDatabaseDialogViewModel : ObservableObject
{
    /// <summary>Whether the user ticked "I understand that all data in NexGrades is removed."; enables the confirm button.</summary>
    [ObservableProperty]
    private bool _isConfirmed;
}
