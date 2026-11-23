using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NootBook.Desktop.ViewModels;
using NootBook.Desktop.Services;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

/// <summary>Reusable reading view for a saved card.</summary>
public partial class PinCardPreview : UserControl
{
    private NotebookViewModel? notebook;
    private bool isPinned;

    /// <summary>Creates the preview.</summary>
    public PinCardPreview() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        notebook ??= this.FindAncestorOfType<NotebookView>()?.DataContext as NotebookViewModel;
        RefreshCard();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
            RefreshCard();
    }

    private async void RefreshCard()
    {
        PinButton.IsVisible = false;
        PinStatus.IsVisible = false;
        VideoSourceButton.IsVisible = false;
        if (notebook is null || DataContext is not PinCard card)
            return;
        SpeechPlayback.Model = notebook;
        ExamplePlayback.Model = notebook;
        AdvancedDetails.IsVisible = card.Vocabulary is not null ||
            new[] { card.DictionaryForm, card.Usage, card.Pattern }.Any(value => !string.IsNullOrWhiteSpace(value));
        SourceLabel.Text = notebook.SourceStatus(card);
        CardKindLabel.Text = UiStrings.Get(card.Kind switch { "word" => "UiWord", "sentence" => "UiSentence", _ => "UiPhrase" });
        SourceButton.IsVisible = notebook.HasCurrentSource(card);
        VideoSourceButton.IsVisible = OperatingSystem.IsWindows() && card.SourceIds.Count > 0;
        AudioButton.IsVisible = notebook.HasSavedAudio(card);
        ShowPin(false);
        NoteInput.IsEnabled = false;
        SaveNoteButton.IsEnabled = false;
        NoteInput.Text = "";
        NoteStatus.Text = "";
        if (notebook.HasLearningStore)
            await LoadPinAsync(notebook, card);
    }

    private async Task LoadPinAsync(NotebookViewModel model, PinCard card)
    {
        PinButton.IsVisible = true;
        PinButton.IsEnabled = false;
        try
        {
            var note = await model.LoadCardNoteAsync(card);
            if (ReferenceEquals(DataContext, card))
            {
                ShowPin(note?.IsPinned == true);
                NoteInput.Text = note?.Note ?? "";
                NoteInput.IsEnabled = note?.IsPinned == true;
                SaveNoteButton.IsEnabled = note?.IsPinned == true;
                PinButton.IsEnabled = true;
                PinStatus.IsVisible = false;
            }
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(DataContext, card))
                ShowPinError(exception);
        }
    }

    private void ShowPin(bool value)
    {
        isPinned = value;
        UnpinnedMark.IsVisible = !value;
        PinnedMark.IsVisible = value;
        NotesSection.IsVisible = value;
        if (!value)
        {
            NoteInput.IsEnabled = false;
            SaveNoteButton.IsEnabled = false;
        }
        var action = UiStrings.Get(value ? "UiUnpin" : "UiPin");
        AutomationProperties.SetName(PinButton, action);
        ToolTip.SetTip(PinButton, action);
    }

    private void ShowPinError(Exception exception)
    {
        PinStatus.Text = UiStrings.Get("UiPinFailed");
        PinStatus.IsVisible = true;
        DesktopDiagnostics.Failure(PinStatus.Text, exception);
    }

    private async void OnPinClick(object? sender, RoutedEventArgs e)
    {
        if (notebook is null || DataContext is not PinCard card || !PinButton.IsEnabled)
            return;
        var pinned = !isPinned;
        PinButton.IsEnabled = false;
        PinStatus.IsVisible = false;
        try
        {
            await notebook.SetCardPinnedAsync(card, pinned);
            if (ReferenceEquals(DataContext, card))
                await LoadPinAsync(notebook, card);
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(DataContext, card))
                ShowPinError(exception);
        }
        finally
        {
            if (ReferenceEquals(DataContext, card))
                PinButton.IsEnabled = true;
        }
    }

    private async void OnSaveNote(object? sender, RoutedEventArgs e)
    {
        if (notebook is null || DataContext is not PinCard card)
            return;
        SaveNoteButton.IsEnabled = false;
        try
        {
            await notebook.SaveCardNoteAsync(card, NoteInput.Text ?? "");
            if (ReferenceEquals(DataContext, card))
                NoteStatus.Text = UiStrings.Get("UiNoteSaved");
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(DataContext, card))
                NoteStatus.Text = string.Format(UiStrings.Get("UiNoteSaveFailed"), UiStrings.ErrorDetail(exception));
        }
        finally
        {
            if (ReferenceEquals(DataContext, card))
                SaveNoteButton.IsEnabled = true;
        }
    }

    private void OnSource(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PinCard card)
        {
            notebook?.GoToSavedSource(card);
            if (this.FindAncestorOfType<NotebookView>() is null && TopLevel.GetTopLevel(this) is Window dialog)
                dialog.Close();
        }
    }

    private void OnAudio(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PinCard card)
            notebook?.PlaySavedSource(card);
    }

    private async void OnVideoSource(object? sender, RoutedEventArgs e)
    {
        if (notebook is not { IsBusy: false } model || DataContext is not PinCard card ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;
        if (!model.HasCurrentSource(card))
        {
            SourceLabel.Text = UiStrings.Get("UiVideoSourceChanged");
            return;
        }
        await VideoStudyWindow.ShowForNotebookAsync(owner, model, dialogueId: card.SourceIds[0]);
    }

    private async void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (notebook is { IsBusy: false } model && DataContext is PinCard card && TopLevel.GetTopLevel(this) is Window owner &&
            await PinCardEditor.ShowAsync(owner, model, card))
        {
            if (this.FindAncestorOfType<NotebookView>() is null)
                DataContext = model.SelectedSavedCard;
        }
    }

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (notebook is { IsBusy: false } model && DataContext is PinCard card && TopLevel.GetTopLevel(this) is Window owner &&
            await PinCardEditor.ConfirmDeleteAsync(owner) && await model.DeletePinCardAsync(card))
        {
            if (this.FindAncestorOfType<NotebookView>() is null)
                owner.Close();
        }
    }

    private async void OnExpand(object? sender, RoutedEventArgs e)
    {
        if (notebook is null || DataContext is not PinCard card || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var preview = new PinCardPreview { notebook = notebook, DataContext = card, Margin = new Thickness(20) };
        preview.ExpandButton.IsVisible = false;
        var expanded = new Window { Title = UiStrings.Get("UiCards"), Width = 640, Height = 520, Content = preview,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        await expanded.ShowDialog(owner);
        if (ReferenceEquals(DataContext, card) && notebook.HasLearningStore)
            await LoadPinAsync(notebook, card);
    }
}
