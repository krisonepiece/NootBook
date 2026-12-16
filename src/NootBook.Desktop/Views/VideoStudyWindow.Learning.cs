using NootBook.Application.Media;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

    private VideoDialogue[] searchHits = [];
    private int searchHitIndex = -1;

    private bool SearchOpen => SubtitleHeadSearch.IsVisible;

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
                UpdateChooseVideoButton();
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

    /// <summary>At 900px and narrower the video sits on top and the subtitles below (design §5.3).</summary>
    private void OnStudyLayoutSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width <= 900 && e.NewSize.Height >= 480;
        if (compact == compactStudyLayout)
            return;
        compactStudyLayout = compact;
        UpdateStudyColumns();
        StudyLayout.RowDefinitions = new(compact ? "5*,6*" : "*");
        Grid.SetColumn(SubtitleColumn, compact ? 0 : 1);
        Grid.SetRow(SubtitleColumn, compact ? 1 : 0);
        SubtitleColumn.Classes.Set("stacked", compact);
    }

    private void UpdateStudyColumns()
    {
        var fullscreen = WindowState == WindowState.FullScreen;
        StudyLayout.ColumnDefinitions = new(compactStudyLayout ? "*" : fullscreen ? "7*,3*" : "3*,2*");
        if (fullscreen && !compactStudyLayout)
            StudyLayout.ColumnDefinitions[1].MinWidth = 340;
    }

    /// <summary>Search is an icon that expands in place of the pane title (Ctrl+F).</summary>
    private void OnOpenSearch(object? sender, RoutedEventArgs e) => ShowSearch();

    private void ShowSearch()
    {
        if (IsRecordingLine || timeline.Length == 0)
            return;
        SubtitleHeadNormal.IsVisible = false;
        SubtitleHeadSearch.IsVisible = true;
        SubtitleSearch.Focus();
        SubtitleSearch.SelectAll();
        if (!string.IsNullOrWhiteSpace(SubtitleSearch.Text))
            RefreshTranscript();
    }

    private void OnCloseSearch(object? sender, RoutedEventArgs e) => HideSearch();

    private void HideSearch()
    {
        SubtitleHeadSearch.IsVisible = false;
        SubtitleHeadNormal.IsVisible = true;
        SubtitleSearch.Text = "";
        RefreshTranscript();
        ScrollToPlayback();
        OpenSearch.Focus();
    }

    private void OnSubtitleSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (Transcript is null)
            return;
        RefreshTranscript();
        if (searchHits.Length > 0)
            Transcript.ScrollIntoView(searchHits[0]);
    }

    private void OnSubtitleSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            HideSearch();
        }
        else if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = true;
            MoveSearchHit(e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
        }
        else if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None && Transcript.ItemCount > 0)
        {
            e.Handled = true;
            if (Transcript.SelectedItem is null)
                Transcript.SelectedIndex = 0;
            Transcript.Focus();
        }
    }

    private void OnSearchPrevious(object? sender, RoutedEventArgs e) => MoveSearchHit(-1);

    private void OnSearchNext(object? sender, RoutedEventArgs e) => MoveSearchHit(1);

    /// <summary>Scrolls to the previous or next hit without moving playback.</summary>
    private void MoveSearchHit(int direction)
    {
        if (searchHits.Length == 0)
            return;
        searchHitIndex = (searchHitIndex + direction + searchHits.Length) % searchHits.Length;
        Transcript.ScrollIntoView(searchHits[searchHitIndex]);
        UpdateSearchCount();
    }

    private void UpdateSearchCount()
    {
        var searching = !string.IsNullOrWhiteSpace(SubtitleSearch.Text);
        SearchCount.Text = !searching ? null : searchHitIndex >= 0
            ? string.Format(UiStrings.Get("UiVideoSearchHitPosition"), searchHitIndex + 1, searchHits.Length)
            : string.Format(UiStrings.Get("UiVideoSearchHits"), searchHits.Length);
        SearchPrevious.IsEnabled = SearchNext.IsEnabled = searchHits.Length > 0;
    }

    /// <summary>Rebuilds the rows with their markings: loop range, loop pick and search hits (design §2.3).</summary>
    private void RefreshTranscript()
    {
        ClearSubtitleSelection();
        var selected = (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id;
        var query = SearchOpen ? SubtitleSearch.Text?.Trim() ?? "" : "";
        var looping = lastLoopCue is not null;
        var items = timeline.Select(line =>
        {
            var id = line.Dialogue.Id;
            var hit = IsSearchHit(line.Original, line.Translation, query);
            var inLoop = looping && loopCueIds.Contains(id);
            var edge = pickingSubtitleLoop && firstLoopCue?.Dialogue.Id == id;
            var marker = LoopCueLabel(line);
            return hit || inLoop || edge || marker is not null
                ? line with { LoopMarker = marker, InLoop = inLoop, IsLoopEdge = edge, IsHit = hit, Query = hit ? query : null }
                : line;
        }).ToArray();
        searchHits = items.Where(line => line.IsHit).ToArray();
        searchHitIndex = -1;
        followingPlayback = true;
        Transcript.ItemsSource = items;
        SelectLine(selected, scroll: !SearchOpen);
        SubtitleCount.Text = string.Format(UiStrings.Get("UiVideoSubtitleCount"), timeline.Length);
        OpenSearch.IsEnabled = timeline.Length > 0;
        UpdateSearchCount();
        UpdatePracticedProgress();
        Dispatcher.UIThread.Post(PlaceLineTools, DispatcherPriority.Loaded);
    }

    /// <summary>Search matches the original or the translation, ignoring case.</summary>
    internal static bool IsSearchHit(string? original, string? translation, string query) =>
        query.Length > 0 && (original?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
            translation?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);

    private void SelectLine(Guid? id, bool scroll = true)
    {
        followingPlayback = true;
        try
        {
            var line = Transcript.ItemsSource?.OfType<VideoDialogue>().FirstOrDefault(item => item.Dialogue.Id == id);
            Transcript.SelectedItem = line;
            if (line is not null && scroll)
                Transcript.ScrollIntoView(line);
        }
        finally { followingPlayback = false; }
        PlaceLineTools();
    }

    private void OnReturnToPlayback(object? sender, RoutedEventArgs e) => ScrollToPlayback();

    /// <summary>「回到播放位置」: scrolls back to the playing line; the search stays open.</summary>
    private void ScrollToPlayback()
    {
        var position = currentTime ?? -1;
        var line = Array.FindLast(timeline, item => item.Dialogue.Start.TotalSeconds <= position);
        if (line is not null && (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id != line.Dialogue.Id)
            SelectLine(line.Dialogue.Id);
        else if (Transcript.SelectedItem is { } selected)
            Transcript.ScrollIntoView(selected);
    }

    /// <summary>
    /// The current line's tools sit directly under the highlighted line. The single tool strip moves into the selected
    /// row's host; while no row is selected (or the row is recycled) it waits in a hidden parking host.
    /// </summary>
    private void PlaceLineTools()
    {
        Decorator host = LineToolsParking;
        if (Transcript.SelectedItem is { } item && Transcript.ContainerFromItem(item) is { } container)
            host = container.GetVisualDescendants().OfType<Decorator>().FirstOrDefault(decorator => decorator.Classes.Contains("lineToolsHost"))
                ?? LineToolsParking;
        if (ReferenceEquals(LineTools.Parent, host))
            return;
        var focused = FocusManager?.GetFocusedElement() as Control;
        var restoreFocus = focused is not null && (focused == LineTools || LineTools.IsVisualAncestorOf(focused));
        if (LineTools.Parent is Decorator previous)
            previous.Child = null;
        host.Child = LineTools;
        if (restoreFocus && !ReferenceEquals(host, LineToolsParking))
            Dispatcher.UIThread.Post(() => focused!.Focus(), DispatcherPriority.Loaded);
    }

    private void OnTranscriptContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        Dispatcher.UIThread.Post(PlaceLineTools, DispatcherPriority.Loaded);

    private void OnTranscriptContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container.IsVisualAncestorOf(LineTools) && LineTools.Parent is Decorator previous)
        {
            previous.Child = null;
            LineToolsParking.Child = LineTools;
        }
    }

    private string? CardQuote => string.IsNullOrWhiteSpace(selectedQuote) ? null : selectedQuote;

    private void UpdateCardActions()
    {
        var line = Transcript.SelectedItem as VideoDialogue;
        currentCard = line is null ? null : FindQuickCard(line, line.Original.Trim());
        CreateCard.IsVisible = editor is not null && (currentCard is null || IsRecordingLine);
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
            ShowWindowToast(editor.Message);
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
        var track = selectedAudioTrack;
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
                ShowWindowToast(UiStrings.Get("UiCardDeleted"));
            }
            else
                ShowWindowToast(editor.Message);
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
        // 待練 keeps a short text label; the tooltip explains what it does.
        MarkDifficultLabel.Text = UiStrings.Get(marked ? "UiVideoFlagShortActive" : "UiVideoFlagShort");
        Avalonia.Automation.AutomationProperties.SetName(MarkDifficult, UiStrings.Get(marked ? "UiVideoDifficultActive" : "UiVideoPracticeLater"));
        ToolTip.SetTip(MarkDifficult, UiStrings.Get(marked ? "UiVideoRemoveDifficult" : "UiVideoPracticeLater"));
        MarkDifficult.Classes.Set("flagged", marked);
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
                ShowWindowToast(UiStrings.Get(remove ? "UiVideoDifficultRemoved" : "UiVideoDifficultSaved"));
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
        if (e.Handled || closing || HandleSubtitleSelectionShortcut(e) || HandleFullscreenShortcut(e))
            return;
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None } && SearchOpen)
        {
            e.Handled = true;
            HideSearch();
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None || e.KeySymbol == "?")
        {
            await HandleSingleKeyShortcutAsync(e);
            return;
        }
        if (e.KeyModifiers != KeyModifiers.Control)
            return;
        if (e.Key == Key.F && !IsRecordingLine)
        {
            e.Handled = true;
            ShowSearch();
            return;
        }
        if (e.Source is TextBox or NumericUpDown or ComboBox)
            return;
        // The Ctrl shortcuts of earlier versions keep working next to the single-key ones.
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

    /// <summary>Space, ←/→, R, L, F, M and ? work while focus is not in a text field or slider.</summary>
    private async Task HandleSingleKeyShortcutAsync(KeyEventArgs e)
    {
        if (e.Source is TextBox or NumericUpDown or ComboBox or Slider)
            return;
        if (e.KeySymbol == "?")
        {
            e.Handled = true;
            await ShowShortcutHelpAsync();
            return;
        }
        if (IsRecordingLine && e.Key != Key.M)
            return;
        switch (e.Key)
        {
            case Key.Space when player is not null:
                e.Handled = true;
                await TogglePauseAsync();
                break;
            case Key.Left or Key.Right when player is not null:
                e.Handled = true;
                await MoveLineAsync(e.Key == Key.Right);
                break;
            case Key.R when PlayOriginal.IsEnabled:
                e.Handled = true;
                await ReplayOriginalAsync();
                break;
            case Key.L when LoopLine.IsEnabled:
                e.Handled = true;
                await ToggleLineLoopAsync();
                break;
            case Key.F when FollowLine.IsEnabled:
                e.Handled = true;
                await ToggleFollowLineAsync();
                break;
            case Key.M when RecordButton.IsEnabled:
                e.Handled = true;
                await ToggleRecordingAsync();
                break;
        }
    }

    private async void OnShortcutHelp(object? sender, RoutedEventArgs e) => await ShowShortcutHelpAsync();

    private async Task ShowShortcutHelpAsync()
    {
        var rows = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16, RowSpacing = 10 };
        var shortcuts = new List<(string Keys, string Label)>
        {
            (UiStrings.Get("UiKeySpace"), "UiVideoShortcutPlay"), ("← / →", "UiVideoShortcutLines"), ("R", "UiPlayOriginal"),
            ("L", "UiVideoLoopLine"), ("F", "UiVideoShortcutFollow"), ("M", "UiVideoRecordShortcut"),
        };
        if (editor is not null)
            shortcuts.Add(("Ctrl + K", "UiVideoQuickCard"));
        if (ShowsSelectionPanel)
            shortcuts.Add(("Ctrl + L", "UiVideoShortcutExplain"));
        shortcuts.AddRange([("Ctrl + F", "UiVideoSearch"), ("F11", "UiVideoFullscreen"), ("Esc", "UiVideoShortcutEscape"),
            ("?", "UiVideoShortcuts")]);
        foreach (var (keys, label) in shortcuts)
        {
            rows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var key = new Border
            {
                Classes = { "tag", "outline" }, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = keys, Classes = { "mono" } },
            };
            var text = new TextBlock { Text = UiStrings.Get(label), TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(key, rows.RowDefinitions.Count - 1);
            Grid.SetRow(text, rows.RowDefinitions.Count - 1);
            Grid.SetColumn(text, 1);
            rows.Children.Add(key);
            rows.Children.Add(text);
        }
        var close = DialogShell.Primary(UiStrings.Get("UiVideoShortcutsDone"));
        var dialog = DialogShell.Create(UiStrings.Get("UiVideoShortcuts"), rows, [close]);
        close.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => close.Focus();
        await dialog.ShowDialog(this);
        if (!closing)
            ShortcutHelp.Focus();
    }

    private static string ShortcutLabel(string label, string shortcut) => $"{UiStrings.Get(label)} ({shortcut})";
}
