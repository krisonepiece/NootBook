using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NootBook.Domain.Dialogues;

namespace NootBook.Desktop.Views;

/// <summary>Displays populated vocabulary fields on a card.</summary>
public sealed class VocabularyPreview : StackPanel
{
    /// <summary>Vocabulary information to render.</summary>
    public static readonly StyledProperty<VocabularyDetails?> DetailsProperty =
        AvaloniaProperty.Register<VocabularyPreview, VocabularyDetails?>(nameof(Details));

    /// <summary>Vocabulary information to render.</summary>
    public VocabularyDetails? Details { get => GetValue(DetailsProperty); set => SetValue(DetailsProperty, value); }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != DetailsProperty)
            return;
        Children.Clear();
        if (Details is not { } details)
            return;

        var fields = new StackPanel { Spacing = 10 };
        foreach (var (label, value) in new[]
        {
            ("UiInflections", details.Inflections),
            ("UiCollocations", details.Collocations),
            ("UiSynonyms", details.Synonyms),
            ("UiAntonyms", details.Antonyms),
            ("UiGrammar", details.Grammar),
        })
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            if (fields.Children.Count > 0)
                fields.Children.Add(new Separator { Margin = new Thickness(0) });

            var heading = new TextBlock { Classes = { "sectionLabel" } };
            heading.Bind(TextBlock.TextProperty, heading.GetResourceObservable(label));
            var content = new SelectableTextBlock
            {
                Text = value.Trim(),
                FontSize = 14,
                LineHeight = 22,
                TextWrapping = TextWrapping.Wrap,
            };
            fields.Children.Add(new StackPanel { Spacing = 4, Children = { heading, content } });
        }

        if (fields.Children.Count > 0)
            Children.Add(new Border { Classes = { "studySection" }, Child = fields });
    }
}
