using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Dialogues;

namespace NootBook.Desktop.Views;

internal static class PinCardEditor
{
    internal static Task<bool> ShowDialogueAsync(Window owner, NotebookViewModel notebook, Dialogue dialogue) =>
        ShowAsync(owner, notebook, new PinCard(Guid.NewGuid(), dialogue.OriginalText)
        {
            Kind = "sentence", Meaning = dialogue.Translation ?? "", SourceIds = [dialogue.Id],
        });

    internal static async Task<bool> ShowAsync(Window owner, NotebookViewModel notebook, PinCard draft,
        bool fromSuggestion = false, bool manuallyEntered = false, bool allowAiFill = false, CardAudioSource? audio = null)
    {
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        // Design §8: type, level, original, meaning, usage, pattern and example stay visible; the vocabulary fields sit in
        // 詞彙細節 (§7), which opens for word cards or when any of its fields has a value.
        var content = new StackPanel { Spacing = 16 };
        var details = new StackPanel { Spacing = 16 };
        var vocabularyFields = new StackPanel { Spacing = 16, Margin = new Thickness(0, 8, 0, 0) };
        StackPanel Group(Panel parent, string resource, Control input)
        {
            var label = UiStrings.Get(resource);
            AutomationProperties.SetName(input, label);
            var group = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = label, Classes = { "fieldLabel" } }, input } };
            parent.Children.Add(group);
            return group;
        }

        TextBox Field(Panel parent, string resource, string? value, string hintKey, bool multiline = false, bool alwaysHint = false)
        {
            var input = new TextBox { Text = value, MaxLength = 8000, AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
            var group = Group(parent, resource, input);
            if (manuallyEntered || alwaysHint)
                group.Children.Add(Hint(UiStrings.Get(hintKey)));
            return input;
        }

        Grid Pair(Panel parent)
        {
            var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 16 };
            parent.Children.Add(grid);
            return grid;
        }

        T Second<T>(T control) where T : Control
        {
            Grid.SetColumn(control, 1);
            return control;
        }

        var originalGroup = new StackPanel { Spacing = 16 };
        content.Children.Add(originalGroup);
        var kindRow = Pair(originalGroup);
        var kind = Choice(draft.Kind, [("word", "UiWord"), ("phrase", "UiPhrase"), ("sentence", "UiSentence")]);
        Group(kindRow, "UiCardKindRequired", kind);
        var level = Choice(draft.Level, LearningCard.CefrLevels.Select(value => (value, value)), "UiUnratedLevel");
        Second(Group(kindRow, "UiCefr", level));
        var text = Field(originalGroup, "UiCardOriginalRequired", draft.Text, "UiCardHintOriginal", true);
        var showAiFill = manuallyEntered || allowAiFill;
        var draftButton = new Button { Content = UiStrings.Get("UiCardAiFill"), IsVisible = showAiFill };
        var analysis = notebook.Analysis;
        IReadOnlyList<AiProfile> profiles = [];
        string? profileError = null;
        if (showAiFill && analysis is not null)
        {
            try
            {
                profiles = await analysis.ListProfilesAsync(token);
            }
            catch (Exception exception)
            {
                profileError = string.Format(UiStrings.Get("UiAiProfileLoadFailed"), UiStrings.ErrorDetail(exception));
            }
        }
        var aiModels = new AiModelPicker(profiles) { IsVisible = showAiFill && profiles.Count > 0 };
        var aiStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = showAiFill, Classes = { "cardHint" },
            Text = profileError ?? UiStrings.Get(profiles.Count > 0 ? "UiCardAiScope" : "UiAnalysisNoProfiles") };
        AutomationProperties.SetLiveSetting(aiStatus, AutomationLiveSetting.Polite);
        content.Children.Add(new StackPanel { Spacing = 8, IsVisible = showAiFill, Children = { aiModels, draftButton, aiStatus } });
        content.Children.Add(details);

        var meaning = Field(details, "UiMeaning", draft.Meaning, "UiCardHintMeaning", true);
        var usage = Field(details, "UiUsage", draft.Usage, "UiCardHintUsage", true);
        var patternRow = Pair(details);
        var pattern = Field(patternRow, "UiPattern", draft.Pattern, "UiCardHintPattern");
        var example = Field(patternRow, "UiExample", draft.Example, "UiCardHintExample", true);
        Second((Control)example.Parent!);

        var headwordRow = Pair(vocabularyFields);
        var dictionary = Field(headwordRow, "UiHeadword", draft.DictionaryForm, "UiCardHintHeadword", alwaysHint: true);
        var partOfSpeech = Choice(draft.Vocabulary?.PartOfSpeech, VocabularyDetails.PartOfSpeechOptions
            .Select(value => (value, "UiPos" + char.ToUpperInvariant(value[0]) + value[1..])), "UiCardUnspecified");
        Second(Group(headwordRow, "UiPartOfSpeech", partOfSpeech));
        var formsRow = Pair(vocabularyFields);
        var inflections = Field(formsRow, "UiShortInflections", draft.Vocabulary?.Inflections, "UiCardHintInflections");
        var collocations = Field(formsRow, "UiShortCollocations", draft.Vocabulary?.Collocations, "UiCardHintCollocations", true);
        Second((Control)collocations.Parent!);
        var wordsRow = Pair(vocabularyFields);
        var synonyms = Field(wordsRow, "UiShortSynonyms", draft.Vocabulary?.Synonyms, "UiCardHintSynonyms");
        var antonyms = Field(wordsRow, "UiShortAntonyms", draft.Vocabulary?.Antonyms, "UiCardHintAntonyms");
        Second((Control)antonyms.Parent!);
        var grammar = Field(vocabularyFields, "UiGrammar", draft.Vocabulary?.Grammar, "UiCardHintGrammar", true);
        var vocabulary = new Expander
        {
            Classes = { "advanced" }, HorizontalAlignment = HorizontalAlignment.Stretch, Content = vocabularyFields,
            Header = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Children =
                {
                    new TextBlock { Text = UiStrings.Get("UiVocabularyDetails"), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = UiStrings.Get("UiVocabularyDetailsSummary"), Classes = { "muted" }, FontSize = 13,
                        FontWeight = FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        AutomationProperties.SetName(vocabulary, UiStrings.Get("UiVocabularyDetails"));
        TextBox[] vocabularyInputs = [dictionary, inflections, collocations, synonyms, antonyms, grammar];
        void ExpandVocabularyWhenRelevant()
        {
            if (ChoiceValue(kind) == "word" || ChoiceValue(partOfSpeech) is not null ||
                vocabularyInputs.Any(input => !string.IsNullOrWhiteSpace(input.Text)))
                vocabulary.IsExpanded = true;
        }
        ExpandVocabularyWhenRelevant();
        details.Children.Add(vocabulary);

        var sourceText = draft.SourceIds.Count == 0 ? null : string.Join(" ", draft.SourceIds.Select(id =>
            notebook.Snapshot.Dialogues.FirstOrDefault(dialogue => dialogue.Id == id)?.OriginalText));
        var link = new CheckBox { Content = UiStrings.Get("UiCardKeepSource"), IsChecked = draft.SourceIds.Count > 0,
            IsVisible = draft.SourceIds.Count > 0 };
        details.Children.Add(link);
        if (!string.IsNullOrWhiteSpace(sourceText))
        {
            var source = new TextBox { Text = sourceText, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(source, UiStrings.Get("UiSourceLines"));
            var useSelection = new Button { Content = UiStrings.Get("UiCardUseSelection"), Classes = { "small" } };
            useSelection.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(source.SelectedText))
                    text.Text = source.SelectedText;
            };
            details.Children.Add(new StackPanel { Spacing = 8, Children = { source, useSelection } });
        }

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        status.Bind(TextBlock.ForegroundProperty, status.GetResourceObservable("DangerBrush"));
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        content.Children.Add(status);
        var save = DialogShell.Primary(UiStrings.Get("UiCardSave"));
        var cancel = DialogShell.Cancel();
        var dialog = DialogShell.Create(UiStrings.Get(manuallyEntered ? "UiNewCard" : "UiCardEditor"), content, [cancel, save], wide: true);
        var generating = false;
        var saving = false;
        var kindEdited = false;
        using var audioEditor = audio is null ? null : new CardAudioEditor(dialog, audio, draft.Audio, token);
        if (audioEditor is not null)
        {
            content.Children.Insert(2, audioEditor.Panel);
            audioEditor.PreviewStateChanged += UpdateButtons;
        }
        kind.SelectionChanged += (_, _) =>
        {
            kindEdited = true;
            ExpandVocabularyWhenRelevant();
        };
        void UpdateButtons()
        {
            var hasText = !string.IsNullOrWhiteSpace(text.Text);
            var available = !generating && !saving && audioEditor?.IsPreviewing != true;
            draftButton.IsEnabled = hasText && available && aiModels.Model is not null;
            save.IsEnabled = hasText && available;
            if (audioEditor is not null)
                audioEditor.Panel.IsEnabled = !generating && !saving;
        }

        text.TextChanged += (_, _) => UpdateButtons();
        aiModels.SelectionChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        dialog.Closed += (_, _) => lifetime.Cancel();
        dialog.Closing += (_, args) => args.Cancel = saving;
        dialog.Opened += (_, _) => text.Focus();
        draftButton.Click += async (_, _) =>
        {
            if (!draftButton.IsEnabled || analysis is null || aiModels.Profile is not { } profile ||
                aiModels.Model is not { } model || text.Text?.Trim() is not { Length: > 0 } original)
                return;

            generating = true;
            originalGroup.IsEnabled = details.IsEnabled = aiModels.IsEnabled = false;
            aiStatus.Text = UiStrings.Get("UiCardAiFilling");
            UpdateButtons();
            try
            {
                var suggested = await analysis.DraftStudyCardAsync(profile, model, original, notebook.Snapshot.SourceLanguage,
                    notebook.Snapshot.TargetLanguage, token);
                token.ThrowIfCancellationRequested();
                if (suggested is null)
                {
                    aiStatus.Text = UiStrings.Get("UiCardAiNoDraft");
                    return;
                }

                if (!kindEdited)
                {
                    SelectChoice(kind, suggested.Kind);
                    kindEdited = false;
                }
                Fill(dictionary, suggested.DictionaryForm);
                Fill(meaning, suggested.Meaning);
                Fill(usage, suggested.Usage);
                Fill(pattern, suggested.Pattern);
                Fill(example, suggested.Example);
                if (ChoiceValue(level) is null)
                    SelectChoice(level, suggested.CefrLevel);
                if (ChoiceValue(partOfSpeech) is null)
                    SelectChoice(partOfSpeech, suggested.Vocabulary?.PartOfSpeech, addCustomValue: false);
                Fill(inflections, suggested.Vocabulary?.Inflections);
                Fill(collocations, suggested.Vocabulary?.Collocations);
                Fill(synonyms, suggested.Vocabulary?.Synonyms);
                Fill(antonyms, suggested.Vocabulary?.Antonyms);
                Fill(grammar, suggested.Vocabulary?.Grammar);
                ExpandVocabularyWhenRelevant();
                aiStatus.Text = UiStrings.Get("UiCardAiFilled");
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                aiStatus.Text = string.Format(UiStrings.Get("UiCardAiFailed"), UiStrings.ErrorDetail(exception));
                DesktopDiagnostics.Failure(aiStatus.Text, exception);
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                // The editor was closed while the request was running.
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    generating = false;
                    originalGroup.IsEnabled = details.IsEnabled = aiModels.IsEnabled = true;
                    UpdateButtons();
                }
            }
        };
        save.Click += async (_, _) =>
        {
            if (!save.IsEnabled)
                return;
            saving = true;
            cancel.IsEnabled = false;
            originalGroup.IsEnabled = details.IsEnabled = false;
            status.IsVisible = false;
            UpdateButtons();
            AudioClip? newClip = null;
            var persisted = false;
            try
            {
                if (audioEditor is { HasChanges: true })
                {
                    newClip = await audioEditor.SaveAsync(dialog, notebook.Directory, draft.Id, token);
                    if (newClip is null)
                        return;
                }
                var updated = draft with
                {
                    Text = text.Text?.Trim() ?? "", Kind = ChoiceValue(kind) ?? "phrase",
                    DictionaryForm = dictionary.Text?.Trim(), Meaning = meaning.Text?.Trim(), Usage = usage.Text?.Trim(),
                    Pattern = pattern.Text?.Trim(), Example = example.Text?.Trim(), Level = ChoiceValue(level),
                    Vocabulary = new VocabularyDetails(ChoiceValue(partOfSpeech), inflections.Text?.Trim(), collocations.Text?.Trim(),
                        synonyms.Text?.Trim(), antonyms.Text?.Trim(), grammar.Text?.Trim()),
                    SourceIds = link.IsChecked == true ? draft.SourceIds : [],
                    SourceFingerprint = link.IsChecked == true ? draft.SourceFingerprint : null,
                    Audio = newClip ?? draft.Audio,
                };
                if (await notebook.SavePinCardAsync(updated, draft.SourceFingerprint is null || updated.Text != draft.Text, fromSuggestion))
                {
                    persisted = true;
                    saving = false;
                    dialog.Close(true);
                }
                else
                {
                    status.Text = notebook.Message;
                    status.IsVisible = true;
                }
            }
            catch (Exception exception)
            {
                if (audioEditor is not null)
                    audioEditor.ReportError(exception);
                else
                {
                    status.Text = UiStrings.ErrorDetail(exception);
                    status.IsVisible = true;
                }
            }
            finally
            {
                if (!persisted && newClip is not null)
                    CardAudioEditor.Delete(Path.Combine(notebook.Directory, newClip.Path));
                if (!token.IsCancellationRequested)
                {
                    saving = false;
                    cancel.IsEnabled = originalGroup.IsEnabled = details.IsEnabled = true;
                    UpdateButtons();
                }
            }
        };
        cancel.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(owner);
    }

    private static TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Classes = { "cardHint" } };

    private static ComboBox Choice(string? selected, IEnumerable<(string Value, string Label)> options, string? emptyLabel = null)
    {
        var input = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        if (emptyLabel is not null)
            input.Items.Add(new ComboBoxItem { Content = UiStrings.Get(emptyLabel) });
        foreach (var (value, label) in options)
            input.Items.Add(new ComboBoxItem { Tag = value, Content = label == value ? label : UiStrings.Get(label) });
        SelectChoice(input, selected);
        return input;
    }

    private static void SelectChoice(ComboBox input, string? value, bool addCustomValue = true)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var match = input.Items.OfType<ComboBoxItem>().FirstOrDefault(item =>
            string.Equals(item.Tag as string, value, StringComparison.OrdinalIgnoreCase));
        if (match is null && value is not null && addCustomValue)
        {
            match = new ComboBoxItem { Tag = value, Content = value };
            input.Items.Add(match);
        }

        input.SelectedItem = match ?? input.Items[0];
    }

    private static string? ChoiceValue(ComboBox input) => (input.SelectedItem as ComboBoxItem)?.Tag as string;

    private static void Fill(TextBox field, string? value)
    {
        if (string.IsNullOrWhiteSpace(field.Text) && !string.IsNullOrWhiteSpace(value))
            field.Text = value;
    }
}
