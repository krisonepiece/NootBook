using NootBook.Application.Media;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private readonly Dictionary<(Guid Source, Guid Line), string> difficultLines = [];
    private Guid? requestedDialogue;
    private string? selectedQuote;
    private Guid? undoCard;
    private PinCard? currentCard;
    private bool openingInitialSource;
    private bool savingCard;
    private bool savingDifficult;
    private bool compactStudyLayout;
    private readonly bool unavailableSource;

    private bool IsSearching => !string.IsNullOrWhiteSpace(SubtitleSearch.Text);

    internal static async Task ShowForNotebookAsync(Window owner, NotebookViewModel notebook,
        Guid? sourceId = null, Guid? dialogueId = null, bool chooseVideo = false)
    {
        if (!OperatingSystem.IsWindows())
            return;
        // Video study shows the saved subtitles, so pending edits are saved first; a failed save keeps the user in the editor.
        if (!await notebook.FlushEditsAsync() || notebook.IsBusy)
            return;
        try
        {
            notebook.StopAudioPlayback();
            await new VideoStudyWindow(notebook.Snapshot, notebook.LearningStore, editor: notebook,
                sourceId: sourceId, dialogueId: dialogueId, chooseVideo: chooseVideo).ShowDialog(owner);
        }
        catch (Exception exception)
        {
            notebook.Message = UiStrings.Get("UiVideoFailed") + " " + UiStrings.ErrorDetail(exception);
            DesktopDiagnostics.Failure(notebook.Message, exception);
        }
    }

    private async void OnStudyOpened(object? sender, EventArgs e)
    {
        openingInitialSource = true;
        if (requestedDialogue is { } id)
            SelectLine(id);
        try
        {
            if (unavailableSource)
            {
                requestedDialogue = null;
                Status.Text = UiStrings.Get("UiVideoSourceChanged");
            }
            else if (chooseVideoOnOpen)
                await RunVideoActionAsync(ChooseVideoAsync);
            else
                await OpenLinkedSourceAsync();
            if (learning is not null && !closing)
            {
                var token = lifetime.Token;
                foreach (var line in await Task.Run(() => learning.LoadDifficultDialoguesAsync(notebookId, token), token))
                    difficultLines.TryAdd((line.SourceId, line.DialogueId), line.Fingerprint);
                if (!closing)
                    UpdateLineActions();
            }
        }
        catch (Exception exception) when (closing || exception is OperationCanceledException) { }
        catch (Exception exception) { ShowError(exception); }
        finally
        {
            openingInitialSource = false;
            if (!closing)
                UpdateDifficultAction();
        }
    }

    private async Task OpenLinkedSourceAsync()
    {
        if (Sources.SelectedItem is not VideoSource source)
            return;
        var linked = LocalVideoLinks.Find(notebookId, source.Id);
        pendingFingerprint = linked?.Sha256;
        if (linked is not null && File.Exists(linked.Path))
        {
            await RunVideoActionAsync(token => OpenVideoAsync(linked.Path, token));
            return;
        }
        if (linked is null && source.Id == Guid.Empty && editor is { HasBuildSource: true })
        {
            await RunVideoActionAsync(async token =>
            {
                var path = await editor.FindBuildVideoAsync(token);
                var videoPath = path is not null && MaterialPairing.IsVideo(path);
                UpdateRelinkLabel(videoPath);
                if (videoPath && File.Exists(path))
                    await OpenVideoAsync(path!, token);
                else if (videoPath || requestedDialogue is not null)
                    Status.Text = UiStrings.Get("UiVideoLocateSource");
            });
        }
        else if (linked is not null || requestedDialogue is not null)
            Status.Text = UiStrings.Get("UiVideoLocateSource");
    }

    private void OnStudyLayoutSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 850 && e.NewSize.Height >= 530;
        if (compact == compactStudyLayout)
            return;
        compactStudyLayout = compact;
        UpdateStudyColumns();
        StudyLayout.RowDefinitions = new(compact ? "5*,6*" : "*");
        StudyLayout.RowSpacing = compact ? 8 : 0;
        Grid.SetColumn(SubtitleColumn, compact ? 0 : 1);
        Grid.SetRow(SubtitleColumn, compact ? 1 : 0);
        Grid.SetRow(SubtitleSelectionLayer, compact ? 0 : 1);
        Grid.SetRowSpan(SubtitleSelectionLayer, compact ? 2 : 1);
    }

    private void UpdateStudyColumns()
    {
        var fullscreen = WindowState == WindowState.FullScreen;
        StudyLayout.ColumnDefinitions = new(compactStudyLayout ? "*" : fullscreen ? "7*,3*" : "3*,2*");
        if (fullscreen && !compactStudyLayout)
            StudyLayout.ColumnDefinitions[1].MinWidth = 340;
    }

    private void OnSubtitleModeChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true, Tag: string mode })
            return;
        ShowOriginal = mode is "original" or "bilingual";
        ShowTranslation = mode == "bilingual";
        if (Transcript is not null)
        {
            if (!ShowOriginal)
                ClearSubtitleSelection();
            UpdateLineActions();
        }
    }

    private void OnSubtitleSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (Transcript is not null)
            RefreshTranscript();
    }

    private async void OnSubtitleSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsSearching || e.KeyModifiers != KeyModifiers.None)
            return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnReturnToPlayback(sender, e);
        }
        else if (e.Key is Key.Down or Key.Enter && Transcript.Items.Count > 0)
        {
            e.Handled = true;
            if (Transcript.SelectedItem is VideoDialogue selected)
                await JumpAsync(selected);
            else
                Transcript.SelectedIndex = 0;
            Transcript.Focus();
        }
    }

    private void RefreshTranscript()
    {
        ClearSubtitleSelection();
        var selected = (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id;
        var query = SubtitleSearch.Text?.Trim() ?? "";
        var display = firstLoopCue is null ? timeline : timeline.Select(line => line with { LoopMarker = LoopCueLabel(line) }).ToArray();
        var items = query.Length == 0 ? display : display.Select(line =>
        {
            var matched = MatchPreview(line.Original, query) ?? MatchPreview(line.Translation, query);
            return matched is null ? null : line with { MatchPreview = matched };
        }).OfType<VideoDialogue>().ToArray();
        followingPlayback = true;
        Transcript.ItemsSource = items;
        SelectLine(selected);
        ReturnToPlayback.IsVisible = SearchCount.IsVisible = query.Length > 0;
        SearchCount.Text = query.Length > 0
            ? string.Format(UiStrings.Get(items.Length == 0 ? "UiVideoSearchEmpty" : "UiVideoSearchCount"), items.Length) : null;
    }

    internal static string? MatchPreview(string? text, string query)
    {
        if (text is null || query.Length == 0)
            return null;
        var index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;
        var start = Math.Max(0, index - 24);
        var end = Math.Min(text.Length, index + query.Length + 24);
        return (start == 0 ? "" : "…") + text[start..index] + "［" + text.Substring(index, query.Length) + "］" +
            text[(index + query.Length)..end] + (end == text.Length ? "" : "…");
    }

    private void SelectLine(Guid? id)
    {
        followingPlayback = true;
        try
        {
            var line = Transcript.ItemsSource?.OfType<VideoDialogue>().FirstOrDefault(item => item.Dialogue.Id == id);
            Transcript.SelectedItem = line;
            if (line is not null)
                Transcript.ScrollIntoView(line);
        }
        finally { followingPlayback = false; }
    }

    private void OnReturnToPlayback(object? sender, RoutedEventArgs e)
    {
        SubtitleSearch.Text = "";
        var position = currentTime ?? -1;
        var line = Array.FindLast(timeline, item => item.Dialogue.Start.TotalSeconds <= position);
        SelectLine(line?.Dialogue.Id ?? (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id);
        Transcript.Focus();
    }

    private string? CardQuote => string.IsNullOrWhiteSpace(selectedQuote) ? null : selectedQuote;

    private void UpdateCardActions()
    {
        var line = Transcript.SelectedItem as VideoDialogue;
        currentCard = line is null ? null : FindQuickCard(line, line.Original.Trim());
        CreateCard.IsVisible = editor is not null;
        ToolTip.SetTip(CreateCard, ShortcutLabel("UiVideoQuickCard", "Ctrl+K"));
        CreateCard.IsEnabled = (line is not null || !ShowsSelectionPanel && selectedSubtitleLine is not null) &&
            !savingCard && !IsRecordingLine;
        CardStatus.Text = UiStrings.Get("UiVideoCardSaved");
        CardActions.IsVisible = currentCard is not null && !IsRecordingLine;
        CardActions.IsEnabled = !savingCard;
        UndoQuickCard.IsVisible = currentCard?.Id is { } id && id == undoCard;
        UpdateSubtitleSelectionTools();
    }

    private PinCard? FindQuickCard(VideoDialogue line, string quote) => editor?.SavedCards.FirstOrDefault(card =>
        card.SourceIds.Count == 1 && card.SourceIds[0] == line.Dialogue.Id &&
        string.Equals(card.Text.Trim(), quote, StringComparison.Ordinal) && editor.HasCurrentSource(card));

    private async void OnCreateCurrentCard(object? sender, RoutedEventArgs e) =>
        await CreateCurrentCardAsync(useSelection: !ShowsSelectionPanel && CardQuote is not null);

    private Task CreateCurrentCardAsync(bool useSelection = false) => RunCardActionAsync(async () =>
    {
        var line = useSelection ? selectedSubtitleLine : Transcript.SelectedItem as VideoDialogue;
        if (line is null || editor is null)
            return;
        var quote = (useSelection ? CardQuote : null) ?? line.Original.Trim();
        if (FindQuickCard(line, quote) is { } existing)
        {
            await EditQuickCardAsync(existing);
            return;
        }

        var card = DraftForLine(line, quote);
        if (await editor.SavePinCardAsync(card, verifySource: true))
        {
            undoCard = card.Id;
            if (useSelection && selectionPanel is { IsVisible: true } panel && selectedSubtitleLine == line && CardQuote == quote)
            {
                panel.ShowCardSaved();
            }
        }
        else
            Status.Text = editor.Message;
    });

    private static PinCard DraftForLine(VideoDialogue line, string quote)
    {
        var entireLine = string.Equals(quote, line.Original.Trim(), StringComparison.Ordinal);
        return new PinCard(Guid.NewGuid(), quote)
        {
            Kind = entireLine ? "sentence" : quote.Any(char.IsWhiteSpace) ? "phrase" : "word",
            Meaning = entireLine ? line.Translation ?? "" : "",
            SourceIds = [line.Dialogue.Id],
        };
    }

    private async void OnEditQuickCard(object? sender, RoutedEventArgs e)
    {
        if (currentCard is { } card)
        {
            await RunCardActionAsync(() => EditQuickCardAsync(card));
            if (!closing && sender is Control trigger && !trigger.Focus())
                CreateCard.Focus();
        }
    }

    private async Task EditQuickCardAsync(PinCard card)
    {
        if (editor is null)
            return;
        StopComparison();
        await PauseForRecordingAsync();
        if (!closing)
            await PinCardEditor.ShowAsync(this, editor, card, allowAiFill: true, audio: FindCardAudioSource(card));
    }

    private CardAudioSource? FindCardAudioSource(PinCard card)
    {
        if (openVideo is not { } video || player is not { AudioTracks.Count: > 0 } current)
            return null;
        var lines = timeline.Where(line => card.SourceIds.Contains(line.Dialogue.Id)).ToArray();
        if (lines.Length == 0 || lines.Length != card.SourceIds.Count)
            return null;
        var track = AudioTrack.SelectedItem as MpvAudioTrack;
        var index = Array.FindIndex(current.AudioTracks.ToArray(), item => item.Id == track?.Id);
        var duration = double.IsFinite(current.Duration) && current.Duration > 0 ? (long)Math.Round(current.Duration * 1000) : 0;
        var start = lines.Min(line => line.Dialogue.Range.StartMs);
        var end = lines.Max(line => line.Dialogue.Range.EndMs);
        var clippedEnd = duration > 0 ? Math.Min(duration, end) : end;
        return start < clippedEnd ? new(video.Path, Math.Max(0, index), duration, start, clippedEnd) : null;
    }

    private async void OnUndoQuickCard(object? sender, RoutedEventArgs e)
    {
        if (currentCard is { } card && await UndoQuickCardAsync(card) && !closing)
            CreateCard.Focus();
    }

    private async Task<bool> UndoQuickCardAsync(PinCard card)
    {
        if (editor is null || card.Id != undoCard)
            return false;
        var undone = false;
        await RunCardActionAsync(async () =>
        {
            if (await editor.DeletePinCardAsync(card))
            {
                undone = true;
                undoCard = null;
                Status.Text = UiStrings.Get("UiCardDeleted");
            }
            else
                Status.Text = editor.Message;
        });
        return undone;
    }

    private async Task RunCardActionAsync(Func<Task> action)
    {
        if (editor is not { IsBusy: false } || savingCard || IsRecordingLine)
            return;
        savingCard = true;
        UpdateCardActions();
        try { await action(); }
        catch (Exception exception) { if (!closing) ShowError(exception); }
        finally
        {
            savingCard = false;
            if (!closing)
                UpdateCardActions();
        }
    }

    private void UpdateDifficultAction()
    {
        var marked = Transcript.SelectedItem is VideoDialogue line && Sources.SelectedItem is VideoSource source &&
            difficultLines.TryGetValue((source.Id, line.Dialogue.Id), out var fingerprint) &&
            fingerprint == LearningCardSources.Fingerprint([line.Dialogue]);
        var label = UiStrings.Get(marked ? "UiVideoDifficultActive" : "UiVideoPracticeLater");
        SetToolLabel(MarkDifficult, label, marked, UiStrings.Get(marked ? "UiVideoRemoveDifficult" : "UiVideoPracticeLater"));
        MarkDifficult.IsEnabled = !savingDifficult && !openingInitialSource && !IsRecordingLine;
    }

    private async void OnMarkDifficult(object? sender, RoutedEventArgs e)
    {
        if (learning is null || closing || savingDifficult || openingInitialSource ||
            Transcript.SelectedItem is not VideoDialogue line || Sources.SelectedItem is not VideoSource source)
            return;
        var key = (source.Id, line.Dialogue.Id);
        var fingerprint = LearningCardSources.Fingerprint([line.Dialogue]);
        var remove = difficultLines.GetValueOrDefault(key) == fingerprint;
        savingDifficult = true;
        UpdateDifficultAction();
        try
        {
            var token = lifetime.Token;
            if (remove)
            {
                await Task.Run(() => learning.RemoveDifficultDialogueAsync(notebookId, key.Item1, key.Item2, token), token);
                difficultLines.Remove(key);
            }
            else
            {
                await Task.Run(() => learning.SaveDifficultDialogueAsync(new(notebookId, key.Item1, key.Item2, fingerprint), token), token);
                difficultLines[key] = fingerprint;
            }
            if (!closing)
                Status.Text = UiStrings.Get(remove ? "UiVideoDifficultRemoved" : "UiVideoDifficultSaved");
        }
        catch (Exception exception) { if (!closing) ShowError(exception); }
        finally
        {
            savingDifficult = false;
            if (!closing)
                UpdateDifficultAction();
        }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || closing || HandleSubtitleSelectionShortcut(e) || HandleFullscreenShortcut(e) ||
            e.KeyModifiers != KeyModifiers.Control)
            return;
        if (e.Key == Key.F && !IsRecordingLine)
        {
            e.Handled = true;
            SubtitleSearch.Focus();
            SubtitleSearch.SelectAll();
            return;
        }
        if (e.Source is TextBox or NumericUpDown or ComboBox)
            return;
        switch (e.Key)
        {
            case Key.M when RecordButton.IsEnabled:
                e.Handled = true;
                await ToggleRecordingAsync();
                break;
            case Key.K when editor is not null && (CreateCard.IsEnabled || CardQuote is not null) && !IsRecordingLine:
                e.Handled = true;
                await CreateCurrentCardAsync(useSelection: CardQuote is not null);
                break;
            case Key.J when PlayOriginal.IsEnabled:
                e.Handled = true;
                await ReplayOriginalAsync();
                break;
            case Key.Space when player is not null && !IsRecordingLine:
                e.Handled = true;
                await TogglePauseAsync();
                break;
            case Key.Left or Key.Right when player is not null && !IsRecordingLine:
                e.Handled = true;
                await MoveLineAsync(e.Key == Key.Right);
                break;
        }
    }

    private async void OnShortcutHelp(object? sender, RoutedEventArgs e)
    {
        var close = new Button { Content = UiStrings.Get("UiClose"), IsCancel = true };
        var rows = new StackPanel { Margin = new Thickness(20), Spacing = 8 };
        foreach (var (label, shortcut) in new[]
        {
            ("UiVideoPlay", "Ctrl+Space"), ("UiVideoPreviousLine", "Ctrl+←"), ("UiVideoNextLine", "Ctrl+→"),
            ("UiVideoSearch", "Ctrl+F"), ("UiPlayOriginal", "Ctrl+J"), ("UiVideoRecordShortcut", "Ctrl+M"), ("UiVideoQuickCard", "Ctrl+K"),
            ("UiVideoFullscreen", "F11"), ("UiVideoExitFullscreen", "Esc"),
        })
            rows.Children.Add(new TextBlock { Text = ShortcutLabel(label, shortcut) });
        if (ShowsSelectionPanel)
            rows.Children.Add(new TextBlock { Text = ShortcutLabel("UiVideoSubtitleActions", "Ctrl+L") });
        rows.Children.Add(close);
        var dialog = new Window
        {
            Title = UiStrings.Get("UiVideoShortcuts"), Width = 360, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = rows,
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => close.Focus();
        await dialog.ShowDialog(this);
        ShortcutHelp.Focus();
    }

    private static string ShortcutLabel(string label, string shortcut) => $"{UiStrings.Get(label)} ({shortcut})";
}
