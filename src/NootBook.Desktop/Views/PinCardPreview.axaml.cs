using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

/// <summary>Reading view for a saved card in the notebook's 學習卡 tab.</summary>
public partial class PinCardPreview : UserControl
{
    /// <summary>Extra action placed among the source-line buttons (the notebook adds 調整音檔範圍 there).</summary>
    public static readonly StyledProperty<Control?> SourceExtraProperty =
        AvaloniaProperty.Register<PinCardPreview, Control?>(nameof(SourceExtra));

    private readonly DispatcherTimer noteTimer = new() { Interval = StudyLibraryViewModel.NoteAutosaveDelay };
    private NotebookViewModel? notebook;
    private ListDetailPanel? layout;
    private bool isPinned;
    private bool loadingNote;
    private PinCard? noteCard;

    /// <summary>Creates the preview.</summary>
    public PinCardPreview()
    {
        InitializeComponent();
        noteTimer.Tick += (_, _) => _ = SaveNoteAsync();
    }

    /// <summary>Extra action placed among the source-line buttons.</summary>
    public Control? SourceExtra { get => GetValue(SourceExtraProperty); set => SetValue(SourceExtraProperty, value); }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        notebook ??= this.FindAncestorOfType<NotebookView>()?.DataContext as NotebookViewModel;
        layout = this.FindAncestorOfType<ListDetailPanel>();
        if (layout is not null)
            layout.PropertyChanged += OnLayoutChanged;
        UpdateMargin();
        RefreshCard();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _ = SaveNoteAsync();
        if (layout is not null)
            layout.PropertyChanged -= OnLayoutChanged;
        layout = null;
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        _ = SaveNoteAsync();
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
            RefreshCard();
    }

    private void OnLayoutChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ListDetailPanel.IsSingleColumnProperty)
            UpdateMargin();
    }

    // §5.3: at ≤900px the detail fills the window, with 16px side margins.
    private void UpdateMargin() => Document.Margin = layout?.IsSingleColumn == true ? new Thickness(16, 12, 16, 32) : new Thickness(32, 20, 32, 48);

    private async void RefreshCard()
    {
        PinButton.IsVisible = false;
        PinStatus.IsVisible = false;
        if (notebook is null || DataContext is not PinCard card)
            return;
        SpeechPlayback.Model = notebook;
        Body.Model = notebook;
        CardKindLabel.Text = CardDocument.KindLabel(card.Kind);
        CardLevelLabel.Text = NotebookViewModel.SavedCardLevel(card.Level) ?? UiStrings.Get("UiUnratedLevel");
        PartOfSpeechLabel.Text = CardDocument.PartOfSpeechLabel(card.Vocabulary?.PartOfSpeech);
        PartOfSpeechTag.IsVisible = PartOfSpeechLabel.Text is not null;
        DictionaryFormText.Text = CardDocument.DistinctDictionaryForm(card);
        DictionaryFormLine.IsVisible = DictionaryFormText.Text is not null;
        ShowSource(notebook, card);
        ShowPin(false);
        loadingNote = true;
        NoteInput.Text = "";
        loadingNote = false;
        NoteInput.IsEnabled = false;
        NoteStatus.Text = "";
        if (notebook.HasLearningStore)
            await LoadPinAsync(notebook, card);
    }

    private void ShowSource(NotebookViewModel model, PinCard card)
    {
        var span = model.SourceSpan(card);
        var hasAudio = model.HasSavedAudio(card);
        // Cards without a source line (typed in by hand) have nothing to show here unless they keep their own clip.
        SourceSection.IsVisible = span is not null || card.SourceIds.Count > 0 || hasAudio;
        if (span is not null)
        {
            SourceText.Text = span.Text;
            var time = span.End > span.Start && card.SourceIds.Count > 1
                ? $"{FormatTime(span.Start)} – {FormatTime(span.End)}" : FormatTime(span.Start);
            SourceMeta.Text = string.IsNullOrWhiteSpace(span.Translation) ? time : $"{time} · {span.Translation}";
        }
        else
        {
            SourceText.Text = model.SourceStatus(card);
            SourceMeta.Text = card.SourceIds.Count > 0 ? UiStrings.Get("UiStaleSourceHelp") : "";
        }
        SourceMeta.IsVisible = !string.IsNullOrEmpty(SourceMeta.Text);
        AudioButton.IsVisible = hasAudio;
        SourceButton.IsVisible = span is not null;
        VideoSourceButton.IsVisible = OperatingSystem.IsWindows() && span is not null;
        SourceExtraHost.IsVisible = span is not null;
    }

    /// <summary>mm:ss, or h:mm:ss past an hour (design §3).</summary>
    internal static string FormatTime(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss") : $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";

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
                loadingNote = true;
                NoteInput.Text = note?.Note ?? "";
                loadingNote = false;
                NoteInput.IsEnabled = note?.IsPinned == true;
                PinButton.IsEnabled = true;
                PinStatus.IsVisible = false;
            }
        }
        catch (Exception exception)
        {
            loadingNote = false;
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
            NoteInput.IsEnabled = false;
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
            ToastService.Show(UiStrings.Get(pinned ? "UiPinned" : "UiUnpinned"));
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

    private void OnNoteChanged(object? sender, TextChangedEventArgs e)
    {
        if (loadingNote || !NoteInput.IsEnabled || DataContext is not PinCard card)
            return;
        noteCard = card;
        NoteStatus.Text = "";
        noteTimer.Stop();
        noteTimer.Start();
    }

    private void OnNoteLostFocus(object? sender, FocusChangedEventArgs e) => _ = SaveNoteAsync();

    // Notes save on their own after typing pauses, when focus leaves, and before another card is shown.
    private async Task SaveNoteAsync()
    {
        noteTimer.Stop();
        if (notebook is null || noteCard is not { } card)
            return;
        noteCard = null;
        var text = NoteInput.Text ?? "";
        try
        {
            await notebook.SaveCardNoteAsync(card, text);
            if (ReferenceEquals(DataContext, card))
                NoteStatus.Text = UiStrings.Get("UiNoteAutosaved");
        }
        catch (Exception exception)
        {
            var message = string.Format(UiStrings.Get("UiNoteSaveFailed"), UiStrings.LearningErrorDetail(exception));
            if (ReferenceEquals(DataContext, card))
                NoteStatus.Text = message;
            DesktopDiagnostics.Failure(message, exception);
        }
    }

    private void OnBack(object? sender, RoutedEventArgs e) => ListDetailPanel.ShowList(this);

    private void OnSource(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PinCard card)
            notebook?.GoToSavedSource(card);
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
            ToastService.Show(UiStrings.Get("UiVideoSourceChanged"));
            return;
        }
        await VideoStudyWindow.ShowForNotebookAsync(owner, model, dialogueId: card.SourceIds[0]);
    }

    private async void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (notebook is { IsBusy: false } model && DataContext is PinCard card && TopLevel.GetTopLevel(this) is Window owner)
            await PinCardEditor.ShowAsync(owner, model, card);
    }

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (notebook is { IsBusy: false } model && DataContext is PinCard card)
        {
            await SaveNoteAsync();
            await model.DeletePinCardAsync(card);
        }
    }
}
