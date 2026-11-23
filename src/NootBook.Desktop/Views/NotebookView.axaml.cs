using Avalonia.Controls;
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

    /// <summary>Displays part of speech for word cards only.</summary>
    public static IValueConverter SavedCardPartOfSpeech { get; } = new FuncValueConverter<PinCard, string?>(
        card => card?.Kind == "word" ? card.Vocabulary?.PartOfSpeech?.Trim() : null);

    /// <summary>Creates the view.</summary>
    public NotebookView()
    {
        InitializeComponent();
        Loaded += (_, _) => { UpdateSuggestionActions(); UpdateDialogueActions(); BindAnalysisConfirmation(); BindAfterBuild(); };
        DataContextChanged += (_, _) => { BindAnalysisConfirmation(); BindAfterBuild(); };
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
        SuggestionSelection.Text = selected.Length > 1 ? string.Format(UiStrings.Get("UiSuggestionSelectionCount"), selected.Length)
            : selected is [{ IsSaved: true }] ? UiStrings.Get("UiSuggestionSavedMark") : null;
        SuggestionSelection.IsVisible = SuggestionSelection.Text is not null;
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
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "cardHint" } };
        var preview = new Button { Content = UiStrings.Get("UiAudioPreview") };
        var apply = new Button { Content = UiStrings.Get("UiAudioSaveExtract"), Classes = { "accent" } };
        var reset = new Button { Content = UiStrings.Get("UiAudioResetRange") };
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
        var close = new Button { Content = UiStrings.Get("UiAudioAdjustDone") };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20, 16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = UiStrings.Get("UiAudioAdjustHelp"), TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "pageDescription" } });
        panel.Children.Add(range);
        panel.Children.Add(status);
        var actions = new Grid { ColumnDefinitions = new("Auto,Auto,*,Auto,Auto"), ColumnSpacing = 8 };
        actions.Children.Add(preview);
        Grid.SetColumn(reset, 1);
        actions.Children.Add(reset);
        Grid.SetColumn(apply, 3);
        actions.Children.Add(apply);
        Grid.SetColumn(close, 4);
        actions.Children.Add(close);
        var footer = new Border { BorderThickness = new Avalonia.Thickness(0, 1, 0, 0), Padding = new Avalonia.Thickness(0, 12, 0, 0), Child = actions };
        footer.Bind(Border.BorderBrushProperty, footer.GetResourceObservable("OutlineBrush"));
        panel.Children.Add(footer);
        var dialog = new Window { Title = UiStrings.Get("UiAdjustAudio"), Width = 520, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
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
        }
    }

    private void OnRevealSubtitleEditRequest(object? sender, RoutedEventArgs e) =>
        SubtitleEditorScroll.Offset = default;

    private void OnDialogueSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateDialogueActions();

    private void UpdateDialogueActions()
    {
        if (DialogueList is null || DialogueSelectionActions is null || DialogueSelectionCount is null || ConfirmSelectedDialogues is null)
            return;
        var count = DialogueList.SelectedItems?.Count ?? 0;
        DialogueSelectionCount.Text = count > 0 ? string.Format(UiStrings.Get("UiSubtitleSelectionCount"), count) : null;
        ConfirmSelectedDialogues.IsVisible = count > 1;
        DialogueSelectionActions.IsVisible = count > 0;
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
        var next = new Button { Content = UiStrings.Get("UiExportLocation") };
        var cancel = new Button { Content = UiStrings.Get("UiExportCancel") };
        var preview = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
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
            Spacing = 16,
            Children = { new TextBlock { Text = UiStrings.Get("UiExportScope"), FontWeight = Avalonia.Media.FontWeight.SemiBold },
                scope, audio, source, rights },
        };
        var summary = new StackPanel
        {
            Spacing = 18,
            Children = { new TextBlock { Text = UiStrings.Get("UiExportPreview"), FontSize = 20, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                preview, new TextBlock { Text = UiStrings.Get("UiExportPrivateData"), TextWrapping = Avalonia.Media.TextWrapping.Wrap } },
        };
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 20 };
        var formBorder = new Border { Child = form };
        formBorder.Classes.Add("studySection");
        var previewBorder = new Border { Child = summary };
        previewBorder.Classes.Add("studySection");
        Grid.SetColumn(previewBorder, 1);
        columns.Children.Add(formBorder);
        columns.Children.Add(previewBorder);
        next.Classes.Add("accent");
        var dialog = new Window
        {
            Title = UiStrings.Get("UiExportPack"),
            Width = 860,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(20),
                Spacing = 10,
                Children = { new TextBlock { Text = notebook.Title, FontSize = 24, FontWeight = Avalonia.Media.FontWeight.SemiBold }, columns, new StackPanel
                    { Orientation = Orientation.Horizontal, Spacing = 8, Children = { next, cancel } } },
            },
        };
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
            notebook.Message = string.Format(UiStrings.Get("UiExportSaved"), path);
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
        var extract = new Button { Content = UiStrings.Get("UiExtractAudio"), Classes = { "accent" }, IsDefault = true };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(status, Avalonia.Automation.AutomationLiveSetting.Polite);
        var dialog = new Window { Title = UiStrings.Get("UiExtractAudio"), Width = 430, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(20), Spacing = 10, Children =
                {
                    new TextBlock { Text = Path.GetFileName(path), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new TextBlock { Text = label, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    input,
                    new TextBlock { Text = help, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, status,
                    new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { extract, cancel } },
                },
            },
        };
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
