using NootBook.Application.Subtitles;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>
/// Batch subtitle text edits with a live before/after preview: cleanup of annotations and speaker labels,
/// or plain find and replace. Applying commits one undoable edit.
/// </summary>
internal static class SubtitleBatchEditDialog
{
    private const int PreviewLimit = 60;

    internal static async Task ShowAsync(Window owner, NotebookViewModel notebook, bool cleanup)
    {
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(20, 16) };
        content.Children.Add(new TextBlock
        {
            Text = UiStrings.Get(cleanup ? "UiSubtitleCleanupHelp" : "UiSubtitleReplaceHelp"),
            TextWrapping = TextWrapping.Wrap, Classes = { "pageDescription" },
        });

        Func<string, string> transform;
        var changed = new List<Action>();
        if (cleanup)
        {
            CheckBox Option(string key, bool on)
            {
                var box = new CheckBox { Content = UiStrings.Get(key), IsChecked = on };
                box.IsCheckedChanged += (_, _) => changed.ForEach(refresh => refresh());
                content.Children.Add(box);
                return box;
            }
            var annotations = Option("UiCleanupAnnotations", true);
            var speakers = Option("UiCleanupSpeakers", true);
            var music = Option("UiCleanupMusic", true);
            var tags = Option("UiCleanupTags", true);
            var dashes = Option("UiCleanupDashes", false);
            transform = text => SubtitleCleanup.Clean(text, new(annotations.IsChecked == true, speakers.IsChecked == true,
                music.IsChecked == true, dashes.IsChecked == true, tags.IsChecked == true));
        }
        else
        {
            var find = new TextBox { PlaceholderText = UiStrings.Get("UiReplaceFind") };
            var replacement = new TextBox { PlaceholderText = UiStrings.Get("UiReplaceWith") };
            var matchCase = new CheckBox { Content = UiStrings.Get("UiReplaceMatchCase") };
            Avalonia.Automation.AutomationProperties.SetName(find, UiStrings.Get("UiReplaceFind"));
            Avalonia.Automation.AutomationProperties.SetName(replacement, UiStrings.Get("UiReplaceWith"));
            var fields = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10 };
            fields.Children.Add(find);
            Grid.SetColumn(replacement, 1);
            fields.Children.Add(replacement);
            content.Children.Add(fields);
            content.Children.Add(matchCase);
            find.TextChanged += (_, _) => changed.ForEach(refresh => refresh());
            replacement.TextChanged += (_, _) => changed.ForEach(refresh => refresh());
            matchCase.IsCheckedChanged += (_, _) => changed.ForEach(refresh => refresh());
            transform = text => SubtitleCleanup.Replace(text, find.Text ?? "", replacement.Text ?? "", matchCase.IsChecked == true);
        }

        var scope = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 180 };
        scope.Items.Add(UiStrings.Get("UiTextScopeBoth"));
        scope.Items.Add(UiStrings.Get("UiTextScopeOriginal"));
        scope.Items.Add(UiStrings.Get("UiTextScopeTranslation"));
        scope.SelectedIndex = 0;
        Avalonia.Automation.AutomationProperties.SetName(scope, UiStrings.Get("UiTextScope"));
        scope.SelectionChanged += (_, _) => changed.ForEach(refresh => refresh());
        var scopeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        scopeRow.Children.Add(new TextBlock { Text = UiStrings.Get("UiTextScope"), VerticalAlignment = VerticalAlignment.Center });
        scopeRow.Children.Add(scope);
        content.Children.Add(scopeRow);

        var summary = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(summary, Avalonia.Automation.AutomationLiveSetting.Polite);
        var list = new StackPanel { Spacing = 8 };
        var preview = new Border
        {
            Classes = { "studySection" }, Padding = new Thickness(12, 10),
            Child = new ScrollViewer { MaxHeight = 300, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list },
        };
        content.Children.Add(summary);
        content.Children.Add(preview);

        var apply = new Button { Classes = { "accent" }, IsEnabled = false };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        content.Children.Add(footer);

        IReadOnlyList<SubtitleTextChange> pending = [];
        void Refresh()
        {
            pending = notebook.PreviewTextEdit(transform, (SubtitleTextScope)Math.Max(0, scope.SelectedIndex));
            var removed = pending.Count(change => change.RemovesLine);
            summary.Text = pending.Count == 0 ? UiStrings.Get("UiSubtitleBatchNothing")
                : string.Format(UiStrings.Get("UiSubtitleBatchSummary"), pending.Count - removed, removed);
            apply.Content = string.Format(UiStrings.Get("UiSubtitleBatchApply"), pending.Count);
            apply.IsEnabled = pending.Count > 0;
            preview.IsVisible = pending.Count > 0;
            list.Children.Clear();
            foreach (var change in pending.Take(PreviewLimit))
                list.Children.Add(PreviewRow(change));
            if (pending.Count > PreviewLimit)
                list.Children.Add(new TextBlock { Text = string.Format(UiStrings.Get("UiSubtitleBatchMore"), pending.Count - PreviewLimit), Classes = { "cardHint" } });
        }
        changed.Add(Refresh);
        Refresh();

        var dialog = new Window
        {
            Title = UiStrings.Get(cleanup ? "UiSubtitleCleanup" : "UiSubtitleReplace"),
            Width = 620, SizeToContent = SizeToContent.Height, MaxHeight = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = content },
        };
        cancel.Click += (_, _) => dialog.Close();
        apply.Click += async (_, _) =>
        {
            apply.IsEnabled = cancel.IsEnabled = false;
            if (await notebook.ApplyTextEditAsync(pending))
                dialog.Close();
            else
            {
                summary.Text = notebook.Message;
                apply.IsEnabled = cancel.IsEnabled = true;
            }
        };
        await dialog.ShowDialog(owner);
    }

    private static Control PreviewRow(SubtitleTextChange change)
    {
        var row = new StackPanel { Spacing = 2 };
        void Pair(string before, string? after)
        {
            row.Children.Add(new TextBlock
            {
                Text = before, TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Strikethrough, Classes = { "cardHint" },
            });
            if (!string.IsNullOrEmpty(after))
                row.Children.Add(new TextBlock { Text = after, TextWrapping = TextWrapping.Wrap });
        }
        if (change.RemovesLine)
        {
            Pair(change.BeforeOriginal, UiStrings.Get("UiSubtitleBatchRemoved"));
            return row;
        }
        if (change.Original != change.BeforeOriginal)
            Pair(change.BeforeOriginal, change.Original);
        if (change.Translation != change.BeforeTranslation && change.BeforeTranslation is not null)
            Pair(change.BeforeTranslation, change.Translation ?? UiStrings.Get("UiSubtitleBatchRemoved"));
        return row;
    }
}
