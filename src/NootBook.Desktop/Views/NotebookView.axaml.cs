using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Package.Manifests;
using NootBook.Package.Writers;

namespace NootBook.Desktop.Views;

/// <summary>Notebook editor view.</summary>
public partial class NotebookView : UserControl
{
    /// <summary>Displays the localized kind of a saved study card.</summary>
    public static IValueConverter SavedCardKindLabel { get; } = new FuncValueConverter<string, string>(
        kind => UiStrings.Get(kind switch { "word" => "UiWord", "sentence" => "UiSentence", _ => "UiPhrase" }));

    /// <summary>Displays the CEFR level or a label for an unrated card.</summary>
    public static IValueConverter SavedCardLevelLabel { get; } = new FuncValueConverter<string, string>(
        level => NotebookViewModel.SavedCardLevel(level) ?? UiStrings.Get("UiUnratedLevel"));

    /// <summary>Accessible name of a saved study card: its text and meaning.</summary>
    public static IValueConverter SavedCardName { get; } = new FuncValueConverter<PinCard, string?>(
        card => string.IsNullOrWhiteSpace(card?.Meaning) ? card?.Text : $"{card.Text} · {card.Meaning}");

    /// <summary>Displays part of speech for word cards only.</summary>
    public static IValueConverter SavedCardPartOfSpeech { get; } = new FuncValueConverter<PinCard, string?>(
        card => card?.Kind == "word" ? card.Vocabulary?.PartOfSpeech?.Trim() : null);

    /// <summary>Editor heading such as 「第 3 句」.</summary>
    public static IValueConverter DialogueNumberLabel { get; } = new FuncValueConverter<int, string>(
        number => string.Format(UiStrings.Get("UiDialogueNumber"), number));

    /// <summary>Window width at or below which list + detail become one column (design §5.3).</summary>
    private const double NarrowWidth = 900;

    private bool narrowLayout;
    private bool subtitleDetailShown;
    private bool suggestionDetailShown;

    /// <summary>Creates the view.</summary>
    public NotebookView()
    {
        InitializeComponent();
        Loaded += (_, _) => { UpdateSuggestionActions(); UpdateDialogueActions(); BindAnalysisConfirmation(); BindAfterBuild(); UpdateNarrowLayout(); };
        DataContextChanged += (_, _) => { BindAnalysisConfirmation(); BindAfterBuild(); };
        SizeChanged += (_, _) => UpdateNarrowLayout();
        // Tunnel so Enter opens the detail even when the list item handles the key itself.
        DialogueList.AddHandler(KeyDownEvent, OnDetailListKeyDown, RoutingStrategies.Tunnel);
        SuggestionList.AddHandler(KeyDownEvent, OnDetailListKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnSuggestionSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateSuggestionActions();

    private void UpdateSuggestionActions()
    {
        if (SuggestionList is null || QuickAdoptSuggestion is null)
            return;
        var selected = SuggestionList.SelectedItems?.OfType<LearningCardItemViewModel>().ToArray() ?? [];
        var singleUnsaved = selected is [{ IsSaved: false }];
        QuickAdoptSuggestion.IsVisible = AdoptSuggestion.IsVisible = IgnoreSuggestion.IsVisible = singleUnsaved;
        AdoptSelected.IsVisible = selected.Length > 1;
        AdoptSelected.IsEnabled = selected.Any(item => !item.IsSaved);
        AdoptAllSuggestions.IsVisible = (DataContext as NotebookViewModel)?.VisibleLearningCards.Any(item => !item.IsSaved) == true;
        SuggestionSelection.Text = selected.Length > 1 ? string.Format(UiStrings.Get("UiSuggestionSelectionCount"), selected.Length)
            : selected is [{ IsSaved: true }] ? UiStrings.Get("UiSuggestionSavedMark") : null;
        SuggestionSelection.IsVisible = SuggestionSelection.Text is not null;
        UpdateNarrowLayout();
    }

    /// <summary>
    /// List + detail side by side; at ≤900px only one shows: the list first, the detail after choosing an item (with a
    /// back button).
    /// </summary>
    private void UpdateNarrowLayout()
    {
        if (SubtitleSplit is null || SuggestionSplit is null)
            return;
        var narrow = (TopLevel.GetTopLevel(this)?.Bounds.Width ?? Bounds.Width) <= NarrowWidth;
        if (narrow != narrowLayout)
        {
            narrowLayout = narrow;
            subtitleDetailShown = suggestionDetailShown = false;
        }
        ApplySplit(SubtitleListPane, SubtitleDetailPane, SubtitleBack, subtitleDetailShown, hasDetail: true);
        ApplySplit(SuggestionListPane, SuggestionDetailPane, SuggestionBack, suggestionDetailShown,
            hasDetail: (DataContext as NotebookViewModel)?.SelectedLearningCard is not null);
    }

    private void ApplySplit(Control list, Control detail, Control back, bool showDetail, bool hasDetail)
    {
        Grid.SetColumnSpan(list, narrowLayout ? 2 : 1);
        Grid.SetColumn(detail, narrowLayout ? 0 : 1);
        Grid.SetColumnSpan(detail, narrowLayout ? 2 : 1);
        list.IsVisible = !narrowLayout || !showDetail;
        detail.IsVisible = hasDetail && (!narrowLayout || showDetail);
        back.IsVisible = narrowLayout;
    }

    private void OnDialogueListTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (narrowLayout && (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
            ShowDetail(sender);
    }

    private void OnSuggestionListTapped(object? sender, Avalonia.Input.TappedEventArgs e) => OnDialogueListTapped(sender, e);

    private void OnDetailListKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (narrowLayout && e.Key == Avalonia.Input.Key.Enter && sender is ListBox { SelectedItem: not null })
        {
            ShowDetail(sender);
            e.Handled = true;
        }
    }

    private void ShowDetail(object? list)
    {
        if (ReferenceEquals(list, SuggestionList))
            suggestionDetailShown = true;
        else
            subtitleDetailShown = true;
        UpdateNarrowLayout();
    }

    private void OnDetailBack(object? sender, RoutedEventArgs e)
    {
        var suggestions = ReferenceEquals(sender, SuggestionBack);
        if (suggestions)
            suggestionDetailShown = false;
        else
            subtitleDetailShown = false;
        UpdateNarrowLayout();
        (suggestions ? SuggestionList : DialogueList).Focus();
    }

    /// <summary>Whether this platform can host native video.</summary>
    public bool SupportsVideoStudy => OperatingSystem.IsWindows();

    private async void OnVideoStudy(object? sender, RoutedEventArgs e)
    {
        if (SupportsVideoStudy && DataContext is NotebookViewModel { IsBusy: false } notebook &&
            TopLevel.GetTopLevel(this) is Window owner)
        {
            await VideoStudyWindow.ShowForNotebookAsync(owner, notebook);
        }
    }

    private void OnAddSubtitleSource(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { CanAddSubtitleSource: true, IsBusy: false } notebook)
            notebook.AddSubtitleSource?.Invoke();
    }

    private async void OnNewCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { IsBusy: false } notebook && TopLevel.GetTopLevel(this) is Window owner)
            await PinCardEditor.ShowAsync(owner, notebook, new PinCard(Guid.NewGuid(), ""), manuallyEntered: true);
    }

    private void OnOpenSubtitlesForCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { HasDialogues: true, IsBusy: false } notebook)
        {
            notebook.SelectedTab = NotebookViewModel.SubtitlesTabIndex;
        }
    }

    private void OnOpenSuggestionsForCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { HasAiSuggestions: true, IsBusy: false } notebook)
        {
            notebook.SelectedTab = NotebookViewModel.AiSuggestionsTabIndex;
        }
    }

    private async void OnNewCardFromDialogue(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { Selected: { } item } notebook && TopLevel.GetTopLevel(this) is Window owner)
            await PinCardEditor.ShowDialogueAsync(owner, notebook, item.Dialogue);
    }

    private async void OnAdoptCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { SelectedLearningCard: { IsSaved: false } suggestion } notebook &&
            TopLevel.GetTopLevel(this) is Window owner)
            await PinCardEditor.ShowAsync(owner, notebook, notebook.DraftFromSuggestion(suggestion), fromSuggestion: true);
    }

    private async void OnQuickAdoptCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { SelectedLearningCard: { IsSaved: false } suggestion } notebook)
            await notebook.AdoptSuggestionsAsync([suggestion]);
    }

    private async void OnAdjustAudio(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NotebookViewModel notebook || notebook.IsBusy || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var tag = (sender as Control)?.Tag as string;
        var suggestion = tag == "suggestion" ? notebook.SelectedLearningCard : null;
        var saved = tag == "saved" ? notebook.SelectedSavedCard : null;
        if (saved is not null && !notebook.HasCurrentSource(saved)) return;
        if (saved?.Audio is not null)
        {
            await VideoStudyWindow.ShowForNotebookAsync(owner, notebook, dialogueId: saved.SourceIds[0]);
            return;
        }
        var id = suggestion?.SourceId ?? (saved is not null ? saved.SourceIds.FirstOrDefault() : notebook.Selected?.Dialogue.Id);
        if (id is null || id == Guid.Empty) return;
        var source = notebook.Snapshot.Dialogues.FirstOrDefault(d => d.Id == id);
        if (source is null) return;
        var count = suggestion?.Card.FollowingCues ?? (saved is not null ? saved.SourceIds.Count - 1 : 0);
        var audio = suggestion?.Audio ?? (count == 0 ? source.Audio : source.Analysis?.Cards?.FirstOrDefault(c => c.FollowingCues == count)?.Audio);
        if (audio is null)
        {
            notebook.Message = UiStrings.Get("UiAudioAdjustNeedsMedia");
            return;
        }
        var range = new AudioRangeEditor(audio.StartMs, audio.EndMs, notebook.Snapshot.Media?.DurationMs ?? 0);
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "muted" } };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(status, Avalonia.Automation.AutomationLiveSetting.Polite);
        var preview = new Button { Content = UiStrings.Get("UiAudioPreview"), Classes = { "small" } };
        var apply = DialogShell.Primary(UiStrings.Get("UiAudioSaveExtract"));
        var reset = new Button { Content = UiStrings.Get("UiAudioResetRange"), Classes = { "small", "secondary" } };
        int padding;
        try { padding = await notebook.AudioPaddingForNotebookAsync(); }
        catch (Exception exception)
        {
            notebook.Message = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(exception));
            return;
        }
        var sourceIndex = notebook.Snapshot.Dialogues.ToList().FindIndex(d => d.Id == id);
        var originalStart = Math.Max(0, (long)source.Start.TotalMilliseconds - padding);
        var originalEnd = Math.Min(notebook.Snapshot.Media?.DurationMs ?? long.MaxValue,
            (long)notebook.Snapshot.Dialogues.Skip(sourceIndex).Take(count + 1).Max(d => d.End).TotalMilliseconds + padding);
        var close = DialogShell.Cancel(UiStrings.Get("UiAudioAdjustDone"));
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = UiStrings.Get("UiAudioAdjustHelp"), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "muted" } });
        panel.Children.Add(range);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { preview, reset } });
        panel.Children.Add(status);
        var dialog = DialogShell.Create(UiStrings.Get("UiAdjustAudio"), panel, [close, apply]);
        async Task RunAsync(bool previewOnly)
        {
            var a = range.StartMs;
            var b = range.EndMs;
            if (a >= b)
            {
                status.Text = UiStrings.Get("UiAudioRangeInvalid");
                return;
            }
            preview.IsEnabled = apply.IsEnabled = reset.IsEnabled = close.IsEnabled = range.IsEnabled = false;
            try
            {
                if (previewOnly)
                    await notebook.PreviewAdjustedAudioAsync(id.Value, count, a, b);
                else
                    await notebook.AdjustAudioAsync(id.Value, count, a, b);
                status.Text = notebook.Message;
            }
            finally { preview.IsEnabled = apply.IsEnabled = reset.IsEnabled = close.IsEnabled = range.IsEnabled = true; }
        }
        preview.Click += async (_, _) => await RunAsync(true);
        apply.Click += async (_, _) => await RunAsync(false);
        reset.Click += (_, _) =>
        {
            notebook.ClearAudioPreview();
            range.SetRange(originalStart, originalEnd);
            status.Text = UiStrings.Get("UiAudioRangeReset");
        };
        range.RangeChanged += (_, _) => { notebook.ClearAudioPreview(); status.Text = ""; };
        close.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, args) => { if (!apply.IsEnabled) args.Cancel = true; };
        try { await dialog.ShowDialog(owner); }
        finally { notebook.ClearAudioPreview(); }
    }

    private async void OnAdoptSelectedCards(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook)
            await notebook.AdoptSuggestionsAsync(SuggestionList.SelectedItems?.OfType<LearningCardItemViewModel>().ToArray() ?? []);
    }

    private async void OnAdoptAllCards(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { IsBusy: false } notebook)
            await notebook.AdoptSuggestionsAsync(notebook.VisibleLearningCards.Where(item => !item.IsSaved).ToArray());
    }

    private async void OnIgnoreCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { SelectedLearningCard: { } suggestion } notebook)
            await notebook.IgnoreSuggestionAsync(suggestion);
    }

    private void OnClearSubtitleFilters(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook)
        {
            notebook.OnlyNeedsReview = false;
            notebook.OnlyFavorites = false;
            notebook.SubtitleSearch = "";
        }
    }

    private void OnRevealSubtitleEditRequest(object? sender, RoutedEventArgs e) =>
        SubtitleEditorScroll.Offset = default;

    /// <summary>Deletes the line right away; the toast offers 復原 instead of asking first (design principle 5).</summary>
    private async void OnDeleteDialogue(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook && notebook.DeleteCommand.CanExecute(null))
            await notebook.DeleteCommand.ExecuteAsync(() => ReferenceEquals(DataContext, notebook) && TopLevel.GetTopLevel(this) is not null);
    }

    private void OnDialogueSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateDialogueActions();

    /// <summary>The bulk bar appears only for a multi-line selection; a single line is handled by the editor.</summary>
    private void UpdateDialogueActions()
    {
        if (DialogueList is null || DialogueSelectionActions is null || DialogueSelectionCount is null || ConfirmSelectedDialogues is null)
            return;
        var count = DialogueList.SelectedItems?.Count ?? 0;
        DialogueSelectionCount.Text = count > 1 ? string.Format(UiStrings.Get("UiSubtitleSelectionCount"), count) : null;
        DialogueSelectionActions.IsVisible = count > 1;
    }

    /// <summary>Builds the ⋯ menu when it opens (an empty MenuFlyout never opens, so it is filled before showing).</summary>
    private void OnMoreMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        if (ReferenceEquals(button, NotebookMore))
            OnNotebookMoreOpening(menu, EventArgs.Empty);
        else
            OnSubtitleMoreOpening(menu, EventArgs.Empty);
        if (menu.Items.Count > 0)
            menu.ShowAt(button);
    }

    private void OnSubtitleMoreOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout menu || DataContext is not NotebookViewModel notebook)
            return;
        menu.Items.Clear();
        if (notebook.HasTranslation && notebook.Selected is not null)
        {
            var align = MenuItems.Create(this, UiStrings.Get("UiSubtitleAlign"), UiStrings.Get("UiSubtitleAlignHelp"), "IconSubtitles");
            align.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                ShowDetail(DialogueList);
                FlyoutBase.ShowAttachedFlyout(EditTranslationBox);
            });
            menu.Items.Add(align);
        }
        if (notebook.CanImportTranslationFile)
        {
            var repair = MenuItems.Create(this, UiStrings.Get("UiSubtitleRepairAction"), UiStrings.Get("UiSubtitleRepairMenuHelp"), "IconGenerate");
            repair.Click += OnOpenTranslationRepair;
            menu.Items.Add(repair);
        }
        var copy = MenuItems.Create(this, UiStrings.Get("UiSaveLinesAsNotebook"), UiStrings.Get("UiSaveLinesAsNotebookHelp"), "IconCopy");
        copy.IsEnabled = notebook.CreateThemedCopy is not null && DialogueList.SelectedItems?.Count > 0;
        copy.Click += OnCreateThemedCopy;
        menu.Items.Add(copy);
    }

    private async void OnConfirmSelectedDialogues(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook)
            await notebook.ConfirmDialoguesAsync(DialogueList.SelectedItems?.OfType<DialogueItemViewModel>()
                .Select(item => item.Dialogue.Id).ToArray() ?? []);
    }

    private async void OnAnalyzeSelectedDialogues(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook)
            await notebook.GenerateSelectedSuggestionsAsync(DialogueList.SelectedItems?.OfType<DialogueItemViewModel>().ToArray() ?? []);
    }

    private async void OnAnalyzeCurrentDialogue(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel { Selected: { } selected } notebook)
            await notebook.GenerateSelectedSuggestionsAsync([selected]);
    }

    private async void OnExportPackage(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NotebookViewModel notebook || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var audio = new CheckBox { Content = UiStrings.Get("UiExportAudio"), IsChecked = true };
        var selectedIds = DialogueList.SelectedItems?.OfType<DialogueItemViewModel>().Select(item => item.Dialogue.Id).ToArray() ?? [];
        var snapshot = notebook.Snapshot;
        var scope = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        scope.Items.Add(UiStrings.Get("UiEntireNotebook"));
        if (selectedIds.Length > 0)
            scope.Items.Add(string.Format(UiStrings.Get("UiExportSelectedLines"), selectedIds.Length));
        var selectedCard = notebook.SelectedSavedCard;
        var cardIndex = -1;
        if (selectedCard is not null && PinCardsTab.IsSelected)
        {
            cardIndex = scope.Items.Count;
            scope.Items.Add(UiStrings.Get("UiExportFocusedCard"));
        }
        var firstSourceIndex = scope.Items.Count;
        foreach (var item in snapshot.Sources)
            scope.Items.Add(item.Title);
        scope.SelectedIndex = 0;
        var rights = new CheckBox { Content = UiStrings.Get("UiExportRights") };
        var source = new TextBox { PlaceholderText = UiStrings.Get("UiExportSource") };
        Avalonia.Automation.AutomationProperties.SetName(source, UiStrings.Get("UiExportSource"));
        Avalonia.Automation.AutomationProperties.SetName(scope, UiStrings.Get("UiExportScope"));
        var next = DialogShell.Primary(UiStrings.Get("UiExportLocation"));
        var cancel = DialogShell.Cancel(UiStrings.Get("UiExportCancel"));
        var preview = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "tabular" } };
        void RefreshPreview()
        {
            var selectedSource = scope.SelectedIndex >= firstSourceIndex
                ? snapshot.Sources[scope.SelectedIndex - firstSourceIndex] : null;
            var ids = scope.SelectedIndex == cardIndex && selectedCard is not null ? selectedCard.SourceIds.ToHashSet()
                : selectedSource?.DialogueOrigins.Keys.ToHashSet()
                    ?? (scope.SelectedIndex == 1 && selectedIds.Length > 0 ? selectedIds.ToHashSet() : null);
            var lines = snapshot.Dialogues.Where(line => ids is null || ids.Contains(line.Id)).ToArray();
            preview.Text = string.Format(UiStrings.Get("UiExportPreviewDetails"), lines.Length,
                audio.IsChecked == true ? lines.Count(line => line.Audio is not null) : 0);
        }
        scope.SelectionChanged += (_, _) => RefreshPreview();
        audio.IsCheckedChanged += (_, _) => RefreshPreview();
        RefreshPreview();
        var form = new StackPanel
        {
            Spacing = 12,
            Children = { new TextBlock { Text = UiStrings.Get("UiExportScope"), Classes = { "fieldLabel" } }, scope, audio, source, rights },
        };
        var summary = new StackPanel
        {
            Spacing = 8,
            Children = { new TextBlock { Text = UiStrings.Get("UiExportPreview"), Classes = { "fieldLabel" } },
                preview, new TextBlock { Text = UiStrings.Get("UiExportPrivateData"), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "muted" } } },
        };
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 32 };
        Grid.SetColumn(summary, 1);
        columns.Children.Add(form);
        columns.Children.Add(summary);
        var body = new StackPanel
        {
            Spacing = 16,
            Children = { new TextBlock { Text = notebook.Title, Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, columns },
        };
        var dialog = DialogShell.Create(UiStrings.Get("UiExportPack"), body, [cancel, next], wide: true);
        next.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        if (!await dialog.ShowDialog<bool>(owner))
            return;

        var output = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiStrings.Get("UiExportPack"),
            SuggestedFileName = notebook.Title,
            DefaultExtension = PinPackManifest.FileExtension[1..],
            FileTypeChoices = [new FilePickerFileType(UiStrings.Get("UiStudyPackageFile")) { Patterns = ["*" + PinPackManifest.FileExtension] }],
        });
        if (output?.TryGetLocalPath() is not { } path)
            return;

        try
        {
            var sourceSelection = scope.SelectedIndex >= firstSourceIndex ? snapshot.Sources[scope.SelectedIndex - firstSourceIndex] : null;
            var cardIds = scope.SelectedIndex == cardIndex && selectedCard is not null ? new[] { selectedCard.Id } : null;
            var options = new PinPackExportOptions(audio.IsChecked == true,
                cardIds is null && sourceSelection is null && scope.SelectedIndex == 1 ? selectedIds : null,
                rights.IsChecked == true ? "confirmed-by-exporter" : "unknown", source.Text, sourceSelection?.Id, cardIds)
            {
                CoverPath = TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main } ? main.CoverFor(notebook.Directory) : null,
            };
            notebook.Message = UiStrings.Get("UiExportSaving");
            await Task.Run(() => new PinPackWriter().WriteAsync(snapshot, path, notebook.Directory, options));
            notebook.Message = string.Format(UiStrings.Get("UiExportSaved"), Path.GetFileName(path));
        }
        catch (Exception exception)
        {
            notebook.Message = string.Format(UiStrings.Get("UiExportFailed"), UiStrings.ErrorDetail(exception));
        }
    }

    private async void OnCreateThemedCopy(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NotebookViewModel { CreateThemedCopy: { } create } notebook || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var ids = DialogueList.SelectedItems?.OfType<DialogueItemViewModel>().Select(item => item.Dialogue.Id).ToArray() ?? [];
        if (ids.Length == 0)
        {
            notebook.Message = UiStrings.Get("UiSelectThemedLines");
            return;
        }
        if (await MainWindow.AskThemedTitleAsync(owner, notebook.Title, UiStrings.Get("UiSaveLinesAsNotebook")) is not { } title)
            return;
        try { await create(title, ids); }
        catch (Exception exception) { notebook.Message = string.Format(UiStrings.Get("UiThemeCreateFailed"), UiStrings.ErrorDetail(exception)); }
    }

    private async void OnAttachMedia(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NotebookViewModel notebook || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        try
        {
            if (await MediaFilePicker.PickAsync(this) is not { } path || !ReferenceEquals(DataContext, notebook) ||
                !notebook.AttachMediaCommand.CanExecute(path))
                return;

            var defaultPadding = await notebook.AudioPaddingForNotebookAsync();
            if (await ChooseAudioPaddingAsync(owner, path, defaultPadding) is { } padding &&
                ReferenceEquals(DataContext, notebook) &&
                await MediaRuntimeView.EnsureAudioExtractionAsync(owner) && ReferenceEquals(DataContext, notebook))
                await notebook.AttachMediaWithPaddingAsync(path, padding);
        }
        catch (Exception exception)
        {
            notebook.Message = UiStrings.Get("UiAudioExtractionOptionsFailed");
            DesktopDiagnostics.Failure(notebook.Message, exception);
        }
    }

    private static Task<int?> ChooseAudioPaddingAsync(Window owner, string path, int defaultPadding)
    {
        var label = UiStrings.Get("UiAudioPadding");
        var help = UiStrings.Get("UiAudioPaddingHelp");
        var input = new NumericUpDown { Minimum = 0, Maximum = BuildNotebookRequest.MaxPaddingMs, Increment = 50,
            Value = defaultPadding, FormatString = "0", Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(input, label);
        Avalonia.Automation.AutomationProperties.SetHelpText(input, help);
        var extract = DialogShell.Primary(UiStrings.Get("UiExtractAudio"));
        var cancel = DialogShell.Cancel();
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        status.Bind(TextBlock.ForegroundProperty, status.GetResourceObservable("DangerBrush"));
        Avalonia.Automation.AutomationProperties.SetLiveSetting(status, Avalonia.Automation.AutomationLiveSetting.Polite);
        var body = new StackPanel
        {
            Spacing = 8, Children =
            {
                new TextBlock { Text = Path.GetFileName(path), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "muted" },
                    Margin = new Avalonia.Thickness(0, 0, 0, 8) },
                new TextBlock { Text = label, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "fieldLabel" } },
                input,
                new TextBlock { Text = help, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "caption" } }, status,
            },
        };
        var dialog = DialogShell.Create(UiStrings.Get("UiExtractAudio"), body, [cancel, extract]);
        extract.Click += (_, _) =>
        {
            if (SettingsView.TryReadWholeNumber(input, out var value))
                dialog.Close(value);
            else
                status.Text = UiStrings.Get("UiAudioPaddingInputError");
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => input.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
        return dialog.ShowDialog<int?>(owner);
    }
}
