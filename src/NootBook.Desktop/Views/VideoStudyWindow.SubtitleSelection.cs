using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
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
            IsRecordingLine || pickingSubtitleLoop)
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
        selectionPanel.ShowQuote(quote, wholeLine: string.Equals(quote, line.Original.Trim(), StringComparison.Ordinal));
        UpdateSubtitleSelectionTools();
    }

    private void OnOriginalSelectionCompleted(object? sender, EventArgs e)
    {
        if (sender is not SubtitleTextBlock { DataContext: VideoDialogue line } text || closing || IsRecordingLine)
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
            panel.Hide();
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
        // The explanation sits above the list, so scrolling only drops a selection that has not been explained yet.
        if (e.OffsetDelta != default && selectionPanel is not { Explanation: not null } && explanationOperation is null)
            ClearSubtitleSelection();
    }

    private void UpdateSubtitleSelectionTools()
    {
        if (selectionPanel is not { } panel)
            return;
        panel.IsEnabled = !IsRecordingLine && !videoActionInProgress && !pickingSubtitleLoop;
        if (editor is null)
            panel.CreateCard.IsVisible = false;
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
            !ShowsSelectionPanel || IsRecordingLine || pickingSubtitleLoop || videoActionInProgress)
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
        var panel = new SubtitleSelectionPanel((Geometry?)this.FindResource("IconGenerate"), (Geometry?)this.FindResource("IconClose"));
        ExplainHost.Child = panel;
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

        var index = Array.FindIndex(timeline, item => item.Dialogue.Id == line.Dialogue.Id);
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
            ShowWindowToast(notebook.Message);
    });

    private async void OnExplainLine(object? sender, RoutedEventArgs e) => await ExplainCurrentLineAsync();

    /// <summary>Selects the whole current line and explains it.</summary>
    private async Task ExplainCurrentLineAsync()
    {
        if (IsRecordingLine || pickingSubtitleLoop || videoActionInProgress ||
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
        var close = DialogShell.Primary(UiStrings.Get("UiClose"));
        close.IsCancel = true;
        var dialog = DialogShell.Create(UiStrings.Get("UiAiSettings"), new AiSettingsView { DataContext = settings }, [close], wide: true);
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
    /// The AI explanation panel: slides in above the subtitle list with the selected wording (or the whole line), then a
    /// loading state, then 意思／用法／句型／新例句／整句 and 「存成學習卡」.
    /// </summary>
    private sealed class SubtitleSelectionPanel : Border
    {
        protected override Type StyleKeyOverride => typeof(Border);

        internal Button Explain { get; } = Button("UiVideoExplain");
        internal Button ExplainAgain { get; } = Button("UiVideoExplainAgain");
        internal Button CreateCard { get; } = Button("UiVideoQuickSelection");
        internal Button Dismiss { get; } = new() { Classes = { "toolIcon", "small" } };
        internal Button EditCard { get; } = Button("UiVideoEditCard");
        internal Button UndoSelectionCard { get; } = Button("UiUndo");
        internal Button AiSettings { get; } = Button("UiAiSettings");
        internal Button CancelRequest { get; } = Button("UiCancel");
        internal Button SaveExplanation { get; } = Button("UiVideoExplainSave");
        internal TextBlock Quote { get; } = new()
        {
            FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        internal TextBlock CardFeedback { get; } = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        internal TextBlock RequestStatus { get; } = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        internal SubtitleExplanation? Explanation { get; private set; }
        private readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly Grid fields = new() { ColumnDefinitions = new ColumnDefinitions("64,*"), ColumnSpacing = 12, RowSpacing = 6 };
        private readonly TextBlock note = new() { Classes = { "caption" }, TextWrapping = TextWrapping.Wrap };
        private readonly ScrollViewer details;
        private bool wholeLine;

        internal SubtitleSelectionPanel(Geometry? sparkle, Geometry? close)
        {
            IsVisible = false;
            BorderThickness = new Thickness(0, 0, 0, 1);
            this.Bind(BackgroundProperty, this.GetResourceObservable("Surface2Brush"));
            this.Bind(BorderBrushProperty, this.GetResourceObservable("LineBrush"));
            AutomationProperties.SetName(this, UiStrings.Get("UiVideoExplainPanel"));
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220) }];
            RenderTransform = new TranslateTransform();
            ((TranslateTransform)RenderTransform).Transitions =
                [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }];

            Explain.Classes.Add("accent");
            SaveExplanation.Classes.Add("accent");
            foreach (var button in new[] { ExplainAgain, CreateCard, EditCard, UndoSelectionCard, AiSettings, CancelRequest })
                button.Classes.Add("ghost");
            foreach (var button in new[] { Explain, ExplainAgain, CreateCard, EditCard, UndoSelectionCard, AiSettings, CancelRequest, SaveExplanation })
                button.Classes.Add("small");
            Dismiss.Content = new PathIcon { Data = close };
            AutomationProperties.SetName(Dismiss, UiStrings.Get("UiVideoExplainClose"));
            ToolTip.SetTip(Dismiss, UiStrings.Get("UiVideoExplainClose"));
            note.Text = UiStrings.Get("UiVideoExplainPrivacy");
            var icon = new PathIcon { Data = sparkle, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
            icon.Bind(PathIcon.ForegroundProperty, icon.GetResourceObservable("AccentTextBrush"));
            var header = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(16, 8, 8, 0),
                Children = { icon, title, Dismiss },
            };
            Grid.SetColumn(title, 1);
            Grid.SetColumn(Dismiss, 2);
            var actions = new WrapPanel
            {
                ItemSpacing = 6, LineSpacing = 6,
                Children = { Explain, SaveExplanation, CreateCard, ExplainAgain, AiSettings, CancelRequest, CardFeedback, EditCard, UndoSelectionCard },
            };
            details = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new StackPanel
                {
                    Spacing = 12, Margin = new Thickness(16, 6, 16, 16),
                    Children = { Quote, RequestStatus, fields, actions, note },
                },
            };
            Grid.SetRow(details, 1);
            Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { header, details } };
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

        internal void ShowQuote(string quote, bool wholeLine)
        {
            Quote.Text = quote;
            this.wholeLine = wholeLine;
            CreateCard.IsVisible = !wholeLine && !EditCard.IsVisible;
            title.Text = UiStrings.Get(wholeLine ? "UiVideoExplainLine" : "UiVideoExplainWords");
            if (IsVisible)
                return;
            // Slide in from above: start transparent and nudged up, then let the transitions settle it.
            Opacity = 0;
            ((TranslateTransform)RenderTransform!).Y = -8;
            IsVisible = true;
            Dispatcher.UIThread.Post(() =>
            {
                Opacity = 1;
                ((TranslateTransform)RenderTransform!).Y = 0;
            }, DispatcherPriority.Render);
        }

        internal void Hide() => IsVisible = false;

        internal void Reset()
        {
            Explanation = null;
            fields.Children.Clear();
            fields.RowDefinitions.Clear();
            fields.IsVisible = false;
            CardFeedback.Text = RequestStatus.Text = null;
            CardFeedback.IsVisible = RequestStatus.IsVisible = false;
            Explain.IsVisible = true;
            // A whole-line selection is the line itself; its card button sits in the line tools.
            CreateCard.IsVisible = !wholeLine;
            Explain.Content = UiStrings.Get("UiVideoExplain");
            SetPrimary(AiSettings, false);
            AiSettings.IsVisible = CancelRequest.IsVisible = SaveExplanation.IsVisible = ExplainAgain.IsVisible = false;
            EditCard.IsVisible = UndoSelectionCard.IsVisible = false;
            details.MaxHeight = double.PositiveInfinity;
        }

        internal void ShowIdle()
        {
            RequestStatus.Text = null;
            CancelRequest.IsVisible = false;
            Explain.IsVisible = Explanation is null;
            CreateCard.IsVisible = Explanation is null && !EditCard.IsVisible && !wholeLine;
        }

        internal void ShowWorking()
        {
            Reset();
            Explain.IsVisible = CreateCard.IsVisible = false;
            CancelRequest.IsVisible = true;
            RequestStatus.Text = string.Format(UiStrings.Get("UiVideoExplainWorkingQuote"), Quote.Text);
        }

        internal void ShowNeedsAi()
        {
            ShowIdle();
            RequestStatus.Text = UiStrings.Get("UiVideoExplainNoModel");
            // Without a model, AI 設定 is the only way forward.
            Explain.IsVisible = false;
            AiSettings.IsVisible = true;
            SetPrimary(AiSettings, true);
        }

        internal void ShowFailure(string message)
        {
            ShowIdle();
            RequestStatus.Text = message;
            Explain.Content = UiStrings.Get("UiVideoExplainRetry");
            AiSettings.IsVisible = true;
        }

        internal void ShowExplanation(SubtitleExplanation explanation, bool wholeSentence)
        {
            ShowIdle();
            Explanation = explanation;
            Explain.IsVisible = CreateCard.IsVisible = false;
            SaveExplanation.IsVisible = ExplainAgain.IsVisible = true;
            fields.Children.Clear();
            fields.RowDefinitions.Clear();
            Add("UiHeadword", explanation.DictionaryForm);
            Add("UiPartOfSpeech", explanation.PartOfSpeech);
            Add("UiMeaning", explanation.Meaning);
            Add("UiUsage", explanation.Usage);
            Add("UiPattern", explanation.Pattern);
            Add("UiVideoExplainNewExample", explanation.Example);
            if (!wholeSentence)
                Add("UiVideoExplainSentence", explanation.SentenceMeaning);
            fields.IsVisible = fields.Children.Count > 0;
            details.Offset = default;
            // Keep enough of the list visible under a long explanation.
            details.MaxHeight = Parent is Control host && host.Parent is Control pane && pane.Bounds.Height > 0
                ? Math.Max(180, pane.Bounds.Height * 0.46) : double.PositiveInfinity;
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
            CreateCard.IsVisible = Explanation is null && !wholeLine;
            SaveExplanation.IsVisible = Explanation is not null;
        }

        private void Add(string labelKey, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            var row = fields.RowDefinitions.Count;
            fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = UiStrings.Get(labelKey), FontSize = 13, TextWrapping = TextWrapping.Wrap };
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("SecondaryTextBrush"));
            var text = new SelectableTextBlock { Text = value, FontSize = 14, TextWrapping = TextWrapping.Wrap };
            if (labelKey == "UiPattern")
                text.Classes.Add("mono");
            Grid.SetRow(label, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            fields.Children.Add(label);
            fields.Children.Add(text);
        }

        private static void SetPrimary(Button button, bool primary)
        {
            button.Classes.Set("accent", primary);
            button.Classes.Set("ghost", !primary);
        }

        private static Button Button(string label) => new() { Content = UiStrings.Get(label) };
    }
}
