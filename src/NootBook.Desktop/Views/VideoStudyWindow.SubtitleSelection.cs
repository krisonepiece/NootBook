using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private SubtitleTextBlock? selectedSubtitle;
    private VideoDialogue? selectedSubtitleLine;
    private SubtitleSelectionPanel? selectionPanel;
    private CancellationTokenSource? explanationOperation;

    private bool ShowsSelectionPanel => editor?.Analysis is not null;

    private void OnOriginalSelectionChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != SelectableTextBlock.SelectionStartProperty && e.Property != SelectableTextBlock.SelectionEndProperty ||
            sender is not SubtitleTextBlock { DataContext: VideoDialogue line, IsFocused: true, IsSelectingWithPointer: false } text ||
            !ShowOriginal || IsRecordingLine || pickingSubtitleLoop)
            return;

        ApplyOriginalSelection(text, line);
    }

    private void ApplyOriginalSelection(SubtitleTextBlock text, VideoDialogue line)
    {
        var quote = text.SelectedText.Trim();
        if (quote == CardQuote && ReferenceEquals(text, selectedSubtitle))
            return;
        if (quote.Length == 0)
        {
            ClearSubtitleSelection(clearHighlight: false);
            return;
        }
        if (!ReferenceEquals(text, selectedSubtitle))
            ClearSubtitleSelection();
        else
        {
            ResetSubtitleExplanation();
            selectionPanel?.Reset();
        }

        selectedQuote = quote;
        selectedSubtitle = text;
        selectedSubtitleLine = line;
        text.KeepSelection = true;
        if (!ShowsSelectionPanel)
        {
            UpdateCardActions();
            return;
        }
        selectionPanel ??= CreateSubtitleSelectionPanel();
        selectionPanel.Reset();
        selectionPanel.Quote.Text = quote;
        selectionPanel.IsVisible = true;
        UpdateSubtitleSelectionTools();
        PositionSelectionPanel();
    }

    private void OnOriginalSelectionCompleted(object? sender, EventArgs e)
    {
        if (sender is not SubtitleTextBlock { DataContext: VideoDialogue line } text || closing || !ShowOriginal || IsRecordingLine)
            return;

        if (pickingSubtitleLoop || string.IsNullOrWhiteSpace(text.SelectedText))
        {
            text.ClearSelection();
            Transcript.SelectedItem = line;
            ClearSubtitleSelection();
            return;
        }

        ApplyOriginalSelection(text, line);
    }

    private void ClearSubtitleSelection(bool clearHighlight = true)
    {
        var text = selectedSubtitle;
        selectedSubtitle = null;
        selectedSubtitleLine = null;
        selectedQuote = null;
        ResetSubtitleExplanation();
        if (selectionPanel is { IsVisible: true } panel)
        {
            panel.IsVisible = false;
            panel.Reset();
        }
        if (text is not null)
        {
            text.KeepSelection = false;
            if (clearHighlight)
                text.ClearSelection();
            if (!ShowsSelectionPanel)
                UpdateCardActions();
        }
    }

    private void ResetSubtitleExplanation()
    {
        explanationOperation?.Cancel();
        explanationOperation = null;
    }

    private void OnStudyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (selectedSubtitle is null || e.Source is not Visual target || target == selectedSubtitle)
            return;
        if (selectionPanel is { IsVisible: true } panel && (target == panel || panel.IsVisualAncestorOf(target)))
            return;
        if (!ShowsSelectionPanel && (target == CreateCard || CreateCard.IsVisualAncestorOf(target)))
            return;
        ClearSubtitleSelection();
    }

    private void OnSubtitleViewportScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta != default)
            ClearSubtitleSelection();
    }

    private void OnSubtitleSelectionLayerSizeChanged(object? sender, SizeChangedEventArgs e) => PositionSelectionPanel();

    private void PositionSelectionPanel()
    {
        if (selectionPanel is not { IsVisible: true } panel || selectedSubtitle is not { } text ||
            text.TranslatePoint(default, SubtitleSelectionLayer) is not { } anchor)
            return;
        const double gap = 6;
        var viewport = SubtitleSelectionLayer.Bounds.Size;
        if (viewport.Width <= gap * 2 || viewport.Height <= gap * 2)
            return;
        // Docked at the top of the subtitle pane, or at the bottom when the selected line is near the top.
        panel.Width = viewport.Width - gap * 2;
        panel.MaxHeight = Math.Max(160, viewport.Height * 0.55);
        panel.Measure(new Size(panel.Width, panel.MaxHeight));
        var atBottom = anchor.Y < panel.DesiredSize.Height + gap * 2;
        Canvas.SetLeft(panel, gap);
        Canvas.SetTop(panel, atBottom ? Math.Max(gap, viewport.Height - panel.DesiredSize.Height - gap) : gap);
    }

    private void UpdateSubtitleSelectionTools()
    {
        if (selectionPanel is not { } panel)
            return;
        panel.IsEnabled = !IsRecordingLine && !videoActionInProgress && !pickingSubtitleLoop;
        panel.CreateCard.IsVisible = editor is not null;
        panel.CreateCard.IsEnabled = selectedSubtitleLine is not null && !savingCard;
        panel.UndoSelectionCard.IsEnabled = panel.EditCard.IsEnabled = panel.CreateCard.IsEnabled;
        panel.Explain.IsEnabled = panel.ExplainAgain.IsEnabled = explanationOperation is null;
        panel.SaveExplanation.IsEnabled = panel.CreateCard.IsEnabled;
    }

    private bool HandleSubtitleSelectionShortcut(KeyEventArgs e)
    {
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None } && selectedSubtitle is { } text)
        {
            text.Focus();
            ClearSubtitleSelection();
            e.Handled = true;
            return true;
        }
        if (e is not { Key: Key.L, KeyModifiers: KeyModifiers.Control } || e.Source is TextBox or NumericUpDown or ComboBox ||
            !ShowsSelectionPanel || !ShowOriginal || IsRecordingLine || pickingSubtitleLoop || videoActionInProgress)
            return false;

        e.Handled = true;
        if (selectionPanel is { IsVisible: true } panel)
            _ = ExplainSelectionAsync(panel);
        else
            _ = ExplainCurrentLineAsync();
        return true;
    }

    private SubtitleSelectionPanel CreateSubtitleSelectionPanel()
    {
        var panel = new SubtitleSelectionPanel { IsVisible = false };
        SubtitleSelectionLayer.Children.Add(panel);
        panel.SizeChanged += (_, _) => Dispatcher.UIThread.Post(PositionSelectionPanel, DispatcherPriority.Loaded);
        panel.Dismiss.Classes.Add("actionIcon");
        panel.Dismiss.Content = new PathIcon { Data = (Geometry?)this.FindResource("IconClearRange"), Width = 14, Height = 14 };
        AutomationProperties.SetName(panel.Dismiss, UiStrings.Get("UiClose"));
        ToolTip.SetTip(panel.Dismiss, UiStrings.Get("UiClose"));
        ToolTip.SetTip(panel.CreateCard, ShortcutLabel("UiVideoQuickSelection", "Ctrl+K"));
        panel.CreateCard.Click += async (_, _) => await CreateCurrentCardAsync(useSelection: true);
        panel.UndoSelectionCard.Click += async (_, _) =>
        {
            if (selectedSubtitleLine is { } line && CardQuote is { } quote && FindQuickCard(line, quote) is { } card &&
                await UndoQuickCardAsync(card) && selectedSubtitleLine == line && CardQuote == quote)
            {
                panel.ShowCardRemoved();
                panel.CreateCard.Focus();
            }
        };
        panel.EditCard.Click += async (_, _) =>
        {
            if (selectedSubtitleLine is { } line && CardQuote is { } quote && FindQuickCard(line, quote) is { } card)
                await RunCardActionAsync(() => EditQuickCardAsync(card));
        };
        panel.Explain.Click += async (_, _) => await ExplainSelectionAsync(panel);
        panel.ExplainAgain.Click += async (_, _) => await ExplainSelectionAsync(panel, refresh: true);
        panel.AiSettings.Click += async (_, _) => await ShowExplanationSettingsAsync();
        panel.CancelRequest.Click += (_, _) => explanationOperation?.Cancel();
        panel.SaveExplanation.Click += async (_, _) => await SaveExplanationCardAsync(panel);
        panel.Dismiss.Click += (_, _) =>
        {
            selectedSubtitle?.Focus();
            ClearSubtitleSelection();
        };
        return panel;
    }

    private async Task ExplainSelectionAsync(SubtitleSelectionPanel panel, bool refresh = false)
    {
        if (explanationOperation is not null || editor is not { Analysis: { } analysis } notebook ||
            selectedSubtitleLine is not { } line || CardQuote is not { } quote)
            return;

        var index = Array.IndexOf(timeline, line);
        var request = new SubtitleExplanationRequest(notebook.Snapshot.SourceLanguage, notebook.Snapshot.TargetLanguage, quote, line.Original,
            index > 0 ? timeline[index - 1].Original : null, index >= 0 && index + 1 < timeline.Length ? timeline[index + 1].Original : null);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        explanationOperation = operation;
        panel.ShowWorking();
        UpdateSubtitleSelectionTools();
        try
        {
            StopComparison();
            await PauseForRecordingAsync();
            var result = await analysis.ExplainSubtitleAsync(request, new JsonSubtitleExplanationCache(notebook.Directory), refresh,
                operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            if (explanationOperation != operation)
                return;
            if (result is null)
                panel.ShowNeedsAi();
            else
                panel.ShowExplanation(result, request.IsWholeSentence);
        }
        catch (Exception) when (operation.IsCancellationRequested)
        {
            if (explanationOperation == operation)
                panel.ShowIdle();
        }
        catch (Exception exception)
        {
            if (explanationOperation == operation)
                panel.ShowFailure(string.Format(UiStrings.Get("UiVideoExplainFailed"), UiStrings.ErrorDetail(exception)));
        }
        finally
        {
            if (explanationOperation == operation)
            {
                explanationOperation = null;
                UpdateSubtitleSelectionTools();
            }
        }
    }

    private Task SaveExplanationCardAsync(SubtitleSelectionPanel panel) => RunCardActionAsync(async () =>
    {
        if (editor is not { } notebook || selectedSubtitleLine is not { } line || CardQuote is not { } quote ||
            panel.Explanation is not { } explanation)
            return;
        if (FindQuickCard(line, quote) is { } existing)
        {
            await EditQuickCardAsync(existing);
            return;
        }
        var card = DraftForLine(line, quote) with
        {
            DictionaryForm = explanation.DictionaryForm,
            Meaning = explanation.Meaning,
            Usage = explanation.Usage,
            Pattern = explanation.Pattern,
            Example = explanation.Example,
        };
        if (await notebook.SavePinCardAsync(card, verifySource: true))
        {
            undoCard = card.Id;
            if (selectedSubtitleLine == line && CardQuote == quote)
                panel.ShowCardSaved();
        }
        else
            Status.Text = notebook.Message;
    });

    private async void OnExplainLine(object? sender, RoutedEventArgs e) => await ExplainCurrentLineAsync();

    /// <summary>Selects the whole current line and explains it.</summary>
    private async Task ExplainCurrentLineAsync()
    {
        if (!ShowOriginal || IsRecordingLine || pickingSubtitleLoop || videoActionInProgress ||
            Transcript.SelectedItem is not VideoDialogue line ||
            Transcript.ContainerFromItem(line)?.GetVisualDescendants().OfType<SubtitleTextBlock>().FirstOrDefault() is not { } original)
            return;
        original.Focus();
        original.SelectAll();
        ApplyOriginalSelection(original, line);
        if (selectionPanel is { } panel)
            await ExplainSelectionAsync(panel);
    }
    private async Task ShowExplanationSettingsAsync()
    {
        if (editor?.Analysis is not { } analysis)
            return;
        var settings = analysis.CreateSettings();
        var close = new Button { Content = UiStrings.Get("UiClose"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(close, Dock.Bottom);
        var dialog = new Window
        {
            Title = UiStrings.Get("UiAiSettings"), Width = 660, Height = 670, MinWidth = 410, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel
            {
                Margin = new Thickness(16), Children = { close, new AiSettingsView { DataContext = settings } },
            },
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Opened += async (_, _) => await settings.LoadAsync();
        dialog.Closed += (_, _) =>
        {
            settings.TestConnectionCancelCommand.Execute(null);
            settings.TestBasicChatCancelCommand.Execute(null);
            settings.ApiKey = "";
        };
        await dialog.ShowDialog(this);
    }

    /// <summary>
    /// The selection panel: actions for the selected wording and, once requested, its explanation.
    /// It sits at the top of the subtitle pane so it never covers the line being studied.
    /// </summary>
    private sealed class SubtitleSelectionPanel : Border
    {
        protected override Type StyleKeyOverride => typeof(Border);

        internal Button Explain { get; } = Button("UiVideoExplain");
        internal Button ExplainAgain { get; } = Button("UiVideoExplainAgain");
        internal Button CreateCard { get; } = Button("UiVideoQuickSelection");
        internal Button Dismiss { get; } = Button("UiClose");
        internal Button EditCard { get; } = Button("UiVideoEditCard");
        internal Button UndoSelectionCard { get; } = Button("UiUndo");
        internal Button AiSettings { get; } = Button("UiAiSettings");
        internal Button CancelRequest { get; } = Button("UiCancel");
        internal Button SaveExplanation { get; } = Button("UiVideoExplainSave");
        internal TextBlock Quote { get; } = new()
        {
            FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        internal TextBlock CardFeedback { get; } = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        internal TextBlock RequestStatus { get; } = new() { TextWrapping = TextWrapping.Wrap };
        internal SubtitleExplanation? Explanation { get; private set; }
        private readonly StackPanel fields = new() { Spacing = 8 };
        private readonly ScrollViewer details;

        internal SubtitleSelectionPanel()
        {
            Classes.Add("studySection");
            Padding = new Thickness(12);
            BoxShadow = BoxShadows.Parse("0 4 14 #45000000");
            Explain.Classes.Add("accent");
            SaveExplanation.Classes.Add("accent");
            var header = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6,
                Children = { Quote, Dismiss },
            };
            Grid.SetColumn(Dismiss, 1);
            var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { Explain, CreateCard } };
            details = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new StackPanel { Spacing = 8, Children = { RequestStatus, fields } },
            };
            var footer = new WrapPanel
            {
                ItemSpacing = 6, LineSpacing = 4,
                Children = { AiSettings, CancelRequest, SaveExplanation, ExplainAgain, CardFeedback, EditCard, UndoSelectionCard },
            };
            Grid.SetRow(actions, 1);
            Grid.SetRow(details, 2);
            Grid.SetRow(footer, 3);
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8,
                Children = { header, actions, details, footer },
            };
            foreach (var message in new[] { CardFeedback, RequestStatus })
            {
                AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
                message.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBlock.TextProperty)
                        message.IsVisible = !string.IsNullOrEmpty(message.Text);
                };
            }
            Reset();
        }

        internal void Reset()
        {
            Explanation = null;
            fields.Children.Clear();
            CardFeedback.Text = RequestStatus.Text = null;
            CardFeedback.IsVisible = RequestStatus.IsVisible = false;
            Explain.IsVisible = CreateCard.IsVisible = true;
            AiSettings.IsVisible = CancelRequest.IsVisible = SaveExplanation.IsVisible = ExplainAgain.IsVisible = false;
            EditCard.IsVisible = UndoSelectionCard.IsVisible = false;
        }

        internal void ShowIdle()
        {
            RequestStatus.Text = null;
            CancelRequest.IsVisible = false;
            Explain.IsVisible = Explanation is null;
        }

        internal void ShowWorking()
        {
            Reset();
            Explain.IsVisible = false;
            CancelRequest.IsVisible = true;
            RequestStatus.Text = UiStrings.Get("UiVideoExplainWorking");
        }

        internal void ShowNeedsAi()
        {
            ShowIdle();
            RequestStatus.Text = UiStrings.Get("UiVideoExplainNoModel");
            AiSettings.IsVisible = true;
        }

        internal void ShowFailure(string message)
        {
            ShowIdle();
            RequestStatus.Text = message;
            Explain.Content = UiStrings.Get("UiVideoExplainRetry");
        }

        internal void ShowExplanation(SubtitleExplanation explanation, bool wholeSentence)
        {
            ShowIdle();
            Explanation = explanation;
            Explain.IsVisible = false;
            SaveExplanation.IsVisible = ExplainAgain.IsVisible = true;
            fields.Children.Clear();
            Add("UiMeaning", explanation.Meaning);
            Add("UiHeadword", explanation.DictionaryForm);
            Add("UiPartOfSpeech", explanation.PartOfSpeech);
            Add("UiUsage", explanation.Usage);
            Add("UiPattern", explanation.Pattern);
            Add("UiExample", explanation.Example);
            if (!wholeSentence)
                Add("UiVideoExplainSentence", explanation.SentenceMeaning);
            details.Offset = default;
        }

        internal void ShowCardSaved()
        {
            SaveExplanation.IsVisible = CreateCard.IsVisible = false;
            CardFeedback.Text = UiStrings.Get("UiVideoCardSaved");
            EditCard.IsVisible = UndoSelectionCard.IsVisible = true;
        }

        internal void ShowCardRemoved()
        {
            CardFeedback.Text = null;
            EditCard.IsVisible = UndoSelectionCard.IsVisible = false;
            CreateCard.IsVisible = true;
            SaveExplanation.IsVisible = Explanation is not null;
        }

        private void Add(string labelKey, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            fields.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = UiStrings.Get(labelKey), Classes = { "sectionLabel" } },
                    new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap },
                },
            });
        }

        private static Button Button(string label) => new() { Content = UiStrings.Get(label) };
    }
}