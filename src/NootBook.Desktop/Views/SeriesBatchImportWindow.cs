using NootBook.Application.Media;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Common;

namespace NootBook.Desktop.Views;

internal sealed class SeriesBatchImportWindow : Window
{
    private readonly MainWindowViewModel main;
    private readonly NotebookGroupViewModel group;
    private readonly TextBox sourceLanguage = new();
    private readonly TextBox targetLanguage = new();
    private readonly StackPanel preview = new() { Spacing = 10 };
    private readonly List<EpisodeRow> rows = [];
    private readonly Button choose = new() { Content = UiStrings.Get("UiMaterialChooseFiles") };
    private readonly Button import = new() { Content = UiStrings.Get("UiSeriesBatchImportSelected"), Classes = { "accent" }, IsEnabled = false };
    private readonly Button close = new() { Content = UiStrings.Get("UiClose"), IsCancel = true };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? importCancellation;
    private bool choosing;

    internal SeriesBatchImportWindow(MainWindowViewModel main, NotebookGroupViewModel group)
    {
        this.main = main;
        this.group = group;
        Title = UiStrings.Get("UiSeriesBatchImport");
        Width = 820;
        Height = 720;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        sourceLanguage.Text = group.Members[0].Entry.SourceLanguage;
        targetLanguage.Text = group.Members[0].Entry.TargetLanguage;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var languages = TwoColumns(
            Field("UiSourceLanguage", sourceLanguage),
            Field("UiTargetLanguage", targetLanguage));
        var header = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(0, 0, 0, 14),
            Children =
            {
                new TextBlock { Text = Title, Classes = { "pageTitle" }, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = group.Title, Classes = { "pageDescription" } },
                languages,
                new TextBlock { Text = UiStrings.Get("UiSeriesBatchHint"), Classes = { "pageDescription" } },
                new WrapPanel { ItemSpacing = 8, Children = { choose } },
            },
        };
        var footer = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { new Separator(), status, new WrapPanel { ItemSpacing = 8, Children = { import, close } } },
        };
        var content = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(header);
        content.Children.Add(footer);
        var scroll = new ScrollViewer { Content = preview, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        content.Children.Add(scroll);
        Content = content;
        choose.Click += ChooseFilesAsync;
        import.Click += ImportAsync;
        close.Click += (_, _) =>
        {
            if (importCancellation is { } active)
                active.Cancel();
            else if (!choosing)
                Close();
        };
        Closing += (_, args) =>
        {
            args.Cancel = choosing || importCancellation is not null;
            importCancellation?.Cancel();
        };
        Opened += (_, _) => choose.Focus();
    }

    private async void ChooseFilesAsync(object? sender, RoutedEventArgs e)
    {
        if (choosing || importCancellation is not null || !TryGetLanguages(out var source, out var target))
            return;
        choosing = true;
        SetBusy(true);
        try
        {
            var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get("UiSeriesBatchChoose"),
                AllowMultiple = true,
                FileTypeFilter = [new(UiStrings.Get("UiMaterialFiles"))
                    { Patterns = [.. MaterialPairing.VideoPatterns, .. MaterialPairing.SubtitlePatterns] }],
            });
            if (selected.Count == 0)
                return;
            var paths = selected.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
            var candidates = SeriesBatchPairing.Create(paths, source, target);
            rows.Clear();
            preview.Children.Clear();
            foreach (var candidate in candidates)
            {
                var row = new EpisodeRow(candidate, UpdateImportButton);
                rows.Add(row);
                preview.Children.Add(row.Control);
            }
            status.Text = candidates.Count == 0 ? UiStrings.Get("UiMaterialNoFiles")
                : string.Format(UiStrings.Get("UiSeriesBatchPreviewCount"), candidates.Count);
        }
        catch (Exception error)
        {
            status.Text = UiStrings.ErrorDetail(error);
            DesktopDiagnostics.Failure(status.Text, error);
        }
        finally
        {
            choosing = false;
            SetBusy(false);
        }
    }

    private async void ImportAsync(object? sender, RoutedEventArgs e)
    {
        if (choosing || importCancellation is not null || !TryGetLanguages(out var source, out var target))
            return;
        var selected = rows.Where(row => row.IsPending).ToArray();
        var items = new List<SeriesBatchItem>(selected.Length);
        foreach (var row in selected)
        {
            var item = row.Read();
            if (item is null)
            {
                status.Text = UiStrings.Get("UiSeriesBatchCorrectPreview");
                return;
            }
            items.Add(item);
        }
        if (items.Count == 0)
            return;

        using var cancellation = new CancellationTokenSource();
        importCancellation = cancellation;
        SetBusy(true);
        status.Text = UiStrings.Get("UiSeriesBatchImporting");
        var finished = 0;
        try
        {
            await main.ImportSeriesBatchAsync(group, items, source, target, result =>
            {
                selected[result.Index].Complete(result);
                if (result.Imported)
                    finished++;
            }, cancellation.Token);
            status.Text = string.Format(UiStrings.Get("UiSeriesBatchFinished"), finished, items.Count);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = string.Format(UiStrings.Get("UiSeriesBatchCancelled"), finished);
        }
        catch (Exception error)
        {
            status.Text = UiStrings.ErrorDetail(error);
            DesktopDiagnostics.Failure(status.Text, error);
        }
        finally
        {
            importCancellation = null;
            SetBusy(false);
        }
    }

    private bool TryGetLanguages(out string source, out string target)
    {
        source = target = "";
        try
        {
            source = LanguageTag.Normalize(sourceLanguage.Text?.Trim() ?? "");
            target = LanguageTag.Normalize(targetLanguage.Text?.Trim() ?? "");
            return true;
        }
        catch (ArgumentException)
        {
            status.Text = UiStrings.Get("UiNotebookLanguageInvalid");
            (source.Length == 0 ? sourceLanguage : targetLanguage).Focus();
            return false;
        }
    }

    private void SetBusy(bool busy)
    {
        choose.IsEnabled = preview.IsEnabled = sourceLanguage.IsEnabled = targetLanguage.IsEnabled = !busy;
        close.Content = UiStrings.Get(importCancellation is null ? "UiClose" : "UiCancel");
        UpdateImportButton();
    }

    private void UpdateImportButton() =>
        import.IsEnabled = !choosing && importCancellation is null && rows.Any(row => row.IsPending);

    private static StackPanel Field(string labelKey, Control input)
    {
        var label = UiStrings.Get(labelKey);
        AutomationProperties.SetName(input, label);
        return new StackPanel { Spacing = 6, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, input } };
    }

    private static Grid TwoColumns(Control first, Control second)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
        Grid.SetColumn(second, 1);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private sealed class EpisodeRow
    {
        private readonly CheckBox include = new() { IsChecked = true, Content = UiStrings.Get("UiSeriesBatchInclude") };
        private readonly TextBox title = new();
        private readonly TextBox season = new();
        private readonly TextBox episode = new();
        private readonly ComboBox video;
        private readonly ComboBox original;
        private readonly ComboBox translation;
        private readonly TextBlock result = new() { TextWrapping = TextWrapping.Wrap, Classes = { "pageDescription" } };
        private readonly StackPanel fields = new() { Spacing = 8 };
        private bool imported;

        internal EpisodeRow(SeriesBatchCandidate candidate, Action changed)
        {
            title.Text = candidate.Title;
            season.Text = candidate.Season?.ToString(System.Globalization.CultureInfo.CurrentCulture);
            episode.Text = candidate.Episode?.ToString(System.Globalization.CultureInfo.CurrentCulture);
            video = FileChoice(candidate.Materials.Videos, candidate.Materials.Video);
            original = FileChoice(candidate.Subtitles, candidate.Materials.Original);
            translation = FileChoice(candidate.Subtitles, candidate.Materials.Translation);
            fields.Children.Add(Field("UiSeriesBatchEpisodeTitle", title));
            fields.Children.Add(TwoColumns(Field("UiSeriesBatchSeasonNumber", season), Field("UiSeriesBatchEpisodeNumber", episode)));
            if (candidate.Materials.Videos.Length > 0)
                fields.Children.Add(Field("UiNotebookLocalVideo", video));
            if (candidate.Subtitles.Length > 0)
                fields.Children.Add(TwoColumns(Field("UiNotebookOriginalSubtitles", original), Field("UiTranslationSubtitles", translation)));
            AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
            Control = new Border
            {
                Padding = new Thickness(14),
                Classes = { "studySection" },
                Child = new StackPanel { Spacing = 8, Children = { include, fields, result } },
            };
            include.IsCheckedChanged += (_, _) =>
            {
                fields.IsEnabled = IsPending;
                changed();
            };
        }

        internal Border Control { get; }
        internal bool IsPending => !imported && include.IsChecked == true;

        internal SeriesBatchItem? Read()
        {
            result.Text = "";
            if (string.IsNullOrWhiteSpace(title.Text))
                return Invalid("UiNotebookNameRequired", title);
            if (!TryReadNumber(season.Text, 0, out var seasonNumber))
                return Invalid("UiSeriesBatchInvalidSeason", season);
            if (!TryReadNumber(episode.Text, 1, out var episodeNumber))
                return Invalid("UiSeriesBatchInvalidEpisode", episode);
            var source = (original.SelectedItem as FileOption)?.Path;
            var target = (translation.SelectedItem as FileOption)?.Path;
            var media = (video.SelectedItem as FileOption)?.Path;
            if (source is not null && source == target)
                return Invalid("UiMaterialDistinctSubtitles", translation);
            if (source is null && target is not null)
                return Invalid("UiNotebookTranslationNeedsOriginal", original);
            if (source is null && media is null)
                return Invalid("UiSeriesBatchNeedsMaterial", original);
            return new(title.Text.Trim(), seasonNumber, episodeNumber, media, source, target);
        }

        internal void Complete(SeriesBatchResult update)
        {
            result.Text = update.Message;
            if (!update.Imported)
                return;
            imported = true;
            fields.IsEnabled = include.IsEnabled = false;
        }

        private SeriesBatchItem? Invalid(string key, Control invalid)
        {
            result.Text = UiStrings.Get(key);
            invalid.BringIntoView();
            invalid.Focus();
            return null;
        }

        private static bool TryReadNumber(string? value, int minimum, out int? number)
        {
            number = null;
            if (string.IsNullOrWhiteSpace(value))
                return true;
            if (!int.TryParse(value, out var parsed) || parsed < minimum)
                return false;
            number = parsed;
            return true;
        }

        private static ComboBox FileChoice(IEnumerable<string> paths, string? selected)
        {
            FileOption[] choices = [new(null), .. paths.Select(path => new FileOption(path))];
            return new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = choices,
                SelectedItem = choices.FirstOrDefault(choice => choice.Path == selected) ?? choices[0],
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<FileOption>((choice, _) =>
                    new TextBlock { Text = choice?.ToString(), TextTrimming = TextTrimming.CharacterEllipsis }),
            };
        }

        private sealed record FileOption(string? Path)
        {
            public override string ToString() => Path is { } path ? System.IO.Path.GetFileName(path) : UiStrings.Get("UiSeriesBatchNoFile");
        }
    }
}
