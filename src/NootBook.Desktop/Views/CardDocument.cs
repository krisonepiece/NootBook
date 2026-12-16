using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

/// <summary>
/// The body of a study card read as one continuous document (design §8): 例句 → 用法 → 句型 → 詞彙 → 文法, each a
/// divider-separated <see cref="DocRow"/>. Sections without content are left out entirely.
/// </summary>
public sealed class CardDocument : StackPanel
{
    /// <summary>Card to render.</summary>
    public static readonly StyledProperty<PinCard?> CardProperty =
        AvaloniaProperty.Register<CardDocument, PinCard?>(nameof(Card));

    /// <summary>Reads examples and synonyms aloud.</summary>
    public static readonly StyledProperty<ISpeechPlaybackModel?> ModelProperty =
        AvaloniaProperty.Register<CardDocument, ISpeechPlaybackModel?>(nameof(Model));

    /// <summary>Card to render.</summary>
    public PinCard? Card { get => GetValue(CardProperty); set => SetValue(CardProperty, value); }

    /// <summary>Reads examples and synonyms aloud.</summary>
    public ISpeechPlaybackModel? Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CardProperty || change.Property == ModelProperty)
            Rebuild();
    }

    /// <summary>Localized part of speech for one of the 12 known ids; other values are shown as written.</summary>
    internal static string? PartOfSpeechLabel(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        var id = VocabularyDetails.PartOfSpeechOptions.FirstOrDefault(option => string.Equals(option, value, StringComparison.OrdinalIgnoreCase));
        return id is null ? value : UiStrings.Get("UiPos" + char.ToUpperInvariant(id[0]) + id[1..]);
    }

    /// <summary>List meta suffix: · and the localized part of speech, or nothing.</summary>
    public static IValueConverter ListPartOfSpeech { get; } = new FuncValueConverter<PinCard?, string?>(card =>
        PartOfSpeechLabel(card?.Vocabulary?.PartOfSpeech) is { } label ? "· " + label : null);

    /// <summary>Localized part of speech for a raw value.</summary>
    public static IValueConverter PartOfSpeechText { get; } = new FuncValueConverter<string?, string?>(PartOfSpeechLabel);

    /// <summary>Localized card type.</summary>
    internal static string KindLabel(string? kind) =>
        UiStrings.Get(kind switch { "word" => "UiWord", "sentence" => "UiSentence", _ => "UiPhrase" });

    /// <summary>Dictionary form, only when it differs from the original text.</summary>
    internal static string? DistinctDictionaryForm(PinCard card) =>
        string.IsNullOrWhiteSpace(card.DictionaryForm) ||
        string.Equals(card.DictionaryForm.Trim(), card.Text.Trim(), StringComparison.OrdinalIgnoreCase) ? null : card.DictionaryForm.Trim();

    /// <summary>Splits a synonym or antonym list into single words.</summary>
    internal static IReadOnlyList<string> Words(string value) =>
        value.Split([',', '，', '、', ';', '；', '/', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void Rebuild()
    {
        Children.Clear();
        if (Card is not { } card)
            return;

        if (Text(card.Example) is { } example)
        {
            var speak = new SpeechPlaybackControl { Model = Model, Text = example, VerticalAlignment = VerticalAlignment.Top };
            speak.Bind(SpeechPlaybackControl.LabelProperty, speak.GetResourceObservable("UiSpeakExample"));
            Add("UiExample", Body(example), speak);
        }
        if (Text(card.Usage) is { } usage)
            Add("UiUsage", Body(usage));
        if (Text(card.Pattern) is { } pattern)
        {
            var body = Body(pattern);
            body.Bind(TextBlock.FontFamilyProperty, body.GetResourceObservable("MonoFontFamily"));
            body.FontSize = 15;
            Add("UiPattern", body);
        }
        if (Vocabulary(card.Vocabulary) is { } vocabulary)
            Add("UiCardVocabulary", vocabulary);
        if (Text(card.Vocabulary?.Grammar) is { } grammar)
            Add("UiGrammar", Body(grammar));
    }

    private Control? Vocabulary(VocabularyDetails? details)
    {
        if (details is null)
            return null;
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, RowSpacing = 8 };
        foreach (var (label, value, words) in new[]
        {
            ("UiShortInflections", details.Inflections, false),
            ("UiShortCollocations", details.Collocations, false),
            ("UiShortSynonyms", details.Synonyms, true),
            ("UiShortAntonyms", details.Antonyms, true),
        })
        {
            if (Text(value) is not { } text)
                continue;
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var heading = new TextBlock { FontSize = 13, MinWidth = 40, Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            heading.Bind(TextBlock.TextProperty, heading.GetResourceObservable(label));
            heading.Bind(TextBlock.ForegroundProperty, heading.GetResourceObservable("TertiaryTextBrush"));
            Control content = words ? Pills(text) : Body(text);
            Grid.SetRow(heading, row);
            Grid.SetRow(content, row);
            Grid.SetColumn(content, 1);
            grid.Children.Add(heading);
            grid.Children.Add(content);
        }
        return grid.RowDefinitions.Count == 0 ? null : grid;
    }

    private WrapPanel Pills(string value)
    {
        var panel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var word in Words(value))
        {
            var pill = new Button { Content = word, Classes = { "pill" } };
            var tip = UiStrings.Get("UiSpeakWord");
            ToolTip.SetTip(pill, tip);
            AutomationProperties.SetName(pill, word);
            AutomationProperties.SetHelpText(pill, tip);
            pill.Click += (_, _) =>
            {
                if (Model?.ReadAloudCommand is { } read && read.CanExecute(word))
                    read.Execute(word);
            };
            panel.Children.Add(pill);
        }
        return panel;
    }

    private void Add(string label, Control content, Control? actions = null)
    {
        var heading = new TextBlock { Classes = { "sectionLabel" }, TextWrapping = TextWrapping.Wrap };
        heading.Bind(TextBlock.TextProperty, heading.GetResourceObservable(label));
        var row = new DocRow { Children = { heading, content } };
        if (actions is not null)
            row.Children.Add(actions);
        Children.Add(new Border { Classes = { "studySection" }, Child = row });
    }

    private static SelectableTextBlock Body(string text) => new()
    {
        Text = text, FontSize = 16, LineHeight = 25, TextWrapping = TextWrapping.Wrap,
    };

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
