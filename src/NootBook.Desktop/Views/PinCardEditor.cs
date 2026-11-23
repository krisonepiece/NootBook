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
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(20, 16) };
        var details = new StackPanel { Spacing = 12 };
        StackPanel Group(Panel parent, string resource, Control input)
        {
            var label = UiStrings.Get(resource);
            AutomationProperties.SetName(input, label);
            var group = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label }, input } };
            parent.Children.Add(group);
            return group;
        }

        TextBox Field(Panel parent, string resource, string? value, string hintKey, bool multiline = false)
        {
            var input = new TextBox { Text = value, MaxLength = 8000, AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
            var group = Group(parent, resource, input);
            if (manuallyEntered)
                group.Children.Add(Hint(UiStrings.Get(hintKey)));
            return input;
        }

        var originalGroup = new StackPanel { Spacing = 8 };
        content.Children.Add(originalGroup);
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
        content.Children.Add(aiModels);
        content.Children.Add(draftButton);
        content.Children.Add(aiStatus);
        content.Children.Add(details);

        var kind = Choice(draft.Kind, [("word", "UiWord"), ("phrase", "UiPhrase"), ("sentence", "UiSentence")]);
        Group(details, "UiCardKindRequired", kind);
        var dictionary = Field(details, "UiHeadword", draft.DictionaryForm, "UiCardHintHeadword");
        var meaning = Field(details, "UiMeaning", draft.Meaning, "UiCardHintMeaning", true);
        var usage = Field(details, "UiUsage", draft.Usage, "UiCardHintUsage", true);
        var pattern = Field(details, "UiPattern", draft.Pattern, "UiCardHintPattern");
        var example = Field(details, "UiExample", draft.Example, "UiCardHintExample", true);
        var level = Choice(draft.Level, LearningCard.CefrLevels.Select(value => (value, value)), "UiUnratedLevel");
        Group(details, "UiCefr", level);
        var partOfSpeech = Choice(draft.Vocabulary?.PartOfSpeech, VocabularyDetails.PartOfSpeechOptions
            .Select(value => (value, "UiPos" + char.ToUpperInvariant(value[0]) + value[1..])), "UiCardUnspecified");
        Group(details, "UiPartOfSpeech", partOfSpeech);
        var inflections = Field(details, "UiInflections", draft.Vocabulary?.Inflections, "UiCardHintInflections");
        var collocations = Field(details, "UiCollocations", draft.Vocabulary?.Collocations, "UiCardHintCollocations", true);
        var synonyms = Field(details, "UiSynonyms", draft.Vocabulary?.Synonyms, "UiCardHintSynonyms");
        var antonyms = Field(details, "UiAntonyms", draft.Vocabulary?.Antonyms, "UiCardHintAntonyms");
        var grammar = Field(details, "UiGrammar", draft.Vocabulary?.Grammar, "UiCardHintGrammar", true);
        var sourceText = draft.SourceIds.Count == 0 ? null : string.Join(" ", draft.SourceIds.Select(id =>
            notebook.Snapshot.Dialogues.FirstOrDefault(dialogue => dialogue.Id == id)?.OriginalText));
        var link = new CheckBox { Content = UiStrings.Get("UiCardKeepSource"), IsChecked = draft.SourceIds.Count > 0,
            IsVisible = draft.SourceIds.Count > 0 };
        details.Children.Add(link);
        if (!string.IsNullOrWhiteSpace(sourceText))
        {
            var source = new TextBox { Text = sourceText, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
            var useSelection = new Button { Content = UiStrings.Get("UiCardUseSelection") };
            useSelection.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(source.SelectedText))
                    text.Text = source.SelectedText;
            };
            details.Children.Add(source);
            details.Children.Add(useSelection);
        }

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var save = new Button { Content = UiStrings.Get("UiCardSave"), Classes = { "accent" } };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var footer = new StackPanel { Margin = new Thickness(20, 8, 20, 16), Spacing = 8, Children =
        {
            status,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel } },
        } };
        DockPanel.SetDock(footer, Dock.Bottom);
        var layout = new DockPanel { Children = { footer, new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } } };
        var dialog = new Window { Title = UiStrings.Get(manuallyEntered ? "UiNewCard" : "UiCardEditor"), Width = 600, Height = 690,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout };
        var generating = false;
        var saving = false;
        var kindEdited = false;
        using var audioEditor = audio is null ? null : new CardAudioEditor(dialog, audio, draft.Audio, token);
        if (audioEditor is not null)
        {
            content.Children.Insert(1, audioEditor.Panel);
            audioEditor.PreviewStateChanged += UpdateButtons;
        }
        kind.SelectionChanged += (_, _) => kindEdited = true;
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

    internal static Task<bool> ConfirmDeleteAsync(Window owner)
    {
        var delete = new Button { Content = UiStrings.Get("UiDeleteCard") };
        var cancel = new Button { Content = UiStrings.Get("UiCancel") };
        var dialog = new Window { Title = UiStrings.Get("UiDeleteCard"), Width = 350, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
            {
                new TextBlock { Text = UiStrings.Get("UiDeleteCardPrompt"), TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { delete, cancel } },
            } } };
        delete.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        return dialog.ShowDialog<bool>(owner);
    }
}
