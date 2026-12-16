using NootBook.Application.Media;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Media;

namespace NootBook.Desktop.Views;

/// <summary>Create Notebook form. Browse buttons open native pickers and write the chosen path to the view model.</summary>
public partial class NewNotebookView : UserControl
{
    private static FilePickerFileType Subtitles => new(UiStrings.Get("UiSrtFileType")) { Patterns = MaterialPairing.SubtitlePatterns };

    /// <summary>Creates the view.</summary>
    public NewNotebookView()
    {
        InitializeComponent();
        MaterialDrop.AddHandler(DragDrop.DragOverEvent, OnMaterialDragOver);
        MaterialDrop.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropZone.Classes.Remove("dragOver"));
        MaterialDrop.AddHandler(DragDrop.DropEvent, OnMaterialDrop);
        SizeChanged += (_, _) => ApplyBreakpoints();
        MediaDetailsForm.DetailsChanged += (_, _) => UpdateMediaDetails(showErrors: false);
    }

    private NewNotebookViewModel? ViewModel => DataContext as NewNotebookViewModel;
    private NewNotebookViewModel? mediaPromptOwner;
    private bool readingTracks;

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (mediaPromptOwner is not null)
        {
            mediaPromptOwner.ConfirmAudioToolsAsync = null;
            mediaPromptOwner.ValidateMediaDetails = null;
            mediaPromptOwner.PropertyChanged -= OnNotebookMetadataChanged;
        }
        mediaPromptOwner = ViewModel;
        if (mediaPromptOwner is not null)
        {
            mediaPromptOwner.ConfirmAudioToolsAsync = ConfirmAudioToolsAsync;
            mediaPromptOwner.ValidateMediaDetails = () => UpdateMediaDetails(showErrors: true);
            mediaPromptOwner.PropertyChanged += OnNotebookMetadataChanged;
            MediaDetailsForm.Initialize(mediaPromptOwner.Kind, mediaPromptOwner.MediaDetails, mediaPromptOwner.MediaGroups);
            UpdateTitleLabel(mediaPromptOwner);
            // Design §7: a disclosure that already holds a value starts open so nothing looks lost.
            StorageExpander.IsExpanded = !string.IsNullOrWhiteSpace(mediaPromptOwner.WorkDirectory);
        }
    }

    private void OnNotebookMetadataChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not NewNotebookViewModel model || e.PropertyName != nameof(NewNotebookViewModel.Kind))
            return;
        MediaDetailsForm.SetKind(model.Kind, model.MediaGroups);
        UpdateTitleLabel(model);
        UpdateMediaDetails(showErrors: false);
    }

    private void UpdateTitleLabel(NewNotebookViewModel model)
    {
        var label = NotebookMediaDetailsFields.TitleLabel(model.IsAddingSource ? MediaKind.Video : model.Kind);
        NotebookMediaDetailsFields.SetRequiredLabel(NotebookTitleLabel, label);
        AutomationProperties.SetName(NotebookTitle, NotebookMediaDetailsFields.WithoutRequiredMark(label));
    }

    /// <summary>Design §5.3: two columns stack at ≤960px window width; two-column fields go single at ≤640px.</summary>
    private void ApplyBreakpoints()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var width = top.Bounds.Width;
        var stacked = width <= 960;
        Columns.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "1.1*,*");
        Columns.RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto" : "Auto");
        Grid.SetColumn(DetailsColumn, stacked ? 0 : 1);
        Grid.SetRow(DetailsColumn, stacked ? 1 : 0);

        var single = width <= 640;
        BasicsGrid.ColumnDefinitions = new ColumnDefinitions(single ? "*" : "*,*");
        BasicsGrid.RowDefinitions = new RowDefinitions(single ? "Auto,Auto,Auto,Auto" : "Auto,Auto");
        Place(KindField, 0, 0);
        Place(CategoryField, 0, 1);
        Place(SourceLanguageField, 1, 0);
        Place(TargetLanguageField, 1, 1);
        Grid.SetColumnSpan(AfterBuildOptions, single ? 2 : 1);
        Grid.SetColumn(FooterActions, single ? 0 : 1);
        Grid.SetRow(FooterActions, single ? 1 : 0);
        Grid.SetColumnSpan(FooterActions, single ? 2 : 1);

        void Place(Control field, int row, int column)
        {
            Grid.SetRow(field, single ? row * 2 + column : row);
            Grid.SetColumn(field, single ? 0 : column);
        }
    }

    private bool UpdateMediaDetails(bool showErrors)
    {
        if (ViewModel is not { IsAddingSource: false } model)
            return true;
        if (!MediaDetailsForm.TryGetDetails(out var details, showErrors))
            return false;
        model.MediaDetails = details;
        if (showErrors)
        {
            try
            {
                model.CheckMediaPosition?.Invoke(model.Kind, details);
            }
            catch (UiException exception) when (exception.Key == "UiMediaDuplicatePosition")
            {
                MediaDetailsForm.ShowDuplicatePosition(exception.LocalizedMessage);
                return false;
            }
        }
        return true;
    }

    private Task<bool> ConfirmAudioToolsAsync() => TopLevel.GetTopLevel(this) is Window owner
        ? MediaRuntimeView.EnsureAudioExtractionAsync(owner)
        : Task.FromResult(false);

    private async void OnBrowseMaterials(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get("UiMaterialChooseFiles"), AllowMultiple = true,
                FileTypeFilter = [new(UiStrings.Get("UiMaterialFiles"))
                { Patterns = [.. MaterialPairing.VideoPatterns, .. MaterialPairing.SubtitlePatterns] }, FilePickerFileTypes.All],
            });
            if (files.Count > 0)
                ApplyMaterials(files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray());
        }
        catch (Exception exception) { ViewModel?.ReportMaterialError(exception); }
    }

    private void OnMaterialDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = ViewModel is { IsBusy: false } && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy : DragDropEffects.None;
        DropZone.Classes.Set("dragOver", e.DragEffects == DragDropEffects.Copy);
        e.Handled = true;
    }

    private void OnMaterialDrop(object? sender, DragEventArgs e)
    {
        OnMaterialDragOver(sender, e);
        DropZone.Classes.Remove("dragOver");
        if (e.DragEffects == DragDropEffects.Copy)
            ApplyMaterials((e.DataTransfer.TryGetFiles() ?? []).Select(file => file.TryGetLocalPath()).OfType<string>().ToArray());
    }

    private void ApplyMaterials(string[] paths)
    {
        if (ViewModel is not { IsBusy: false } vm)
            return;
        var pairing = MaterialPairing.Create(paths, vm.SourceLanguage, vm.TargetLanguage, vm.VideoPath);
        if (pairing.Videos.Length > 0 || pairing.Originals.Length > 0 || pairing.Translations.Length > 0)
            vm.ImportSubtitles = true;
        if (pairing.Video is { } video)
            vm.VideoPath = video;
        if (pairing.Videos.Length <= 1)
        {
            var replacesPair = pairing.Video is not null && (pairing.Originals.Length > 0 || pairing.Translations.Length > 0);
            if (replacesPair)
            {
                vm.SourcePath = vm.TargetPath = null;
                vm.SourceTrack = vm.TargetTrack = null;
                vm.SourceOffsetMs = vm.TargetOffsetMs = 0;
            }
            if (pairing.Original is { } original)
                vm.SourcePath = original;
            if (pairing.Translation is { } translation)
                vm.TargetPath = translation;
        }

        MaterialChoices.Children.Clear();
        if (pairing.Videos.Length > 1)
            AddChoice("UiMaterialPickVideo", pairing.Videos, selected =>
                ApplyMaterials(paths.Where(path => path == selected || !pairing.Videos.Contains(path)).ToArray()));
        else
        {
            if (pairing.Original is null && pairing.Originals.Length > 0)
                AddChoice("UiMaterialPickOriginal", pairing.Originals, selected => vm.SourcePath = selected);
            if (pairing.Translation is null && pairing.Translations.Length > 0)
                AddChoice("UiMaterialPickTranslation", pairing.Translations, selected => vm.TargetPath = selected);
        }
        MaterialChoices.IsVisible = MaterialChoices.Children.Count > 0;
        ShowMaterialFeedback(pairing.Unsupported.Length > 0
            ? string.Format(UiStrings.Get("UiMaterialUnsupported"), string.Join(", ", pairing.Unsupported.Select(Path.GetFileName)))
            : UiStrings.Get(paths.Length > 0 ? "UiMaterialReviewPairing" : "UiMaterialNoFiles"),
            warning: pairing.Unsupported.Length > 0 || paths.Length == 0);
    }

    private void ShowMaterialFeedback(string text, bool warning)
    {
        MaterialFeedback.Text = text;
        MaterialFeedback.Bind(TextBlock.ForegroundProperty,
            MaterialFeedback.GetResourceObservable(warning ? "WarnBrush" : "SecondaryTextBrush"));
        MaterialFeedback.IsVisible = true;
    }

    private void AddChoice(string label, string[] paths, Action<string> select)
    {
        var message = UiStrings.Get(label);
        var choice = new ComboBox
        {
            PlaceholderText = message,
            ItemsSource = paths.Select(path => new MaterialChoice(path)).ToArray(),
        };
        AutomationProperties.SetName(choice, message);
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedItem is MaterialChoice item)
                select(item.Path);
        };
        MaterialChoices.Children.Add(choice);
    }

    private sealed record MaterialChoice(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(Path);
    }

    private void OnSwapSubtitles(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { IsBusy: false, CanSwapSubtitles: true } vm)
            return;
        var originalTrack = vm.SourceTrack;
        var translationTrack = vm.TargetTrack;
        (vm.SourcePath, vm.TargetPath) = (vm.TargetPath, vm.SourcePath);
        (vm.SourceTrack, vm.TargetTrack) = (translationTrack, originalTrack);
        (vm.SourceOffsetMs, vm.TargetOffsetMs) = (vm.TargetOffsetMs, vm.SourceOffsetMs);
        ToastService.Show(UiStrings.Get("UiMaterialSwapped"));
    }

    private async void OnGenerateSubtitles(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { IsBusy: false, VideoPath: { } path } vm ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;
        try
        {
            if (await LocalSubtitleDialog.ShowAsync(owner, path, vm.SourceLanguage) is { } subtitles &&
                ReferenceEquals(ViewModel, vm) && vm.VideoPath == path && !vm.IsBusy)
                vm.UseGeneratedOriginal(subtitles);
        }
        catch (Exception exception) { vm.ReportMaterialError(exception); }
    }

    private void OnClearOriginal(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { IsBusy: false } vm)
            return;
        vm.ClearGeneratedOriginal();
        vm.SourcePath = null;
        vm.SourceTrack = null;
        vm.SourceOffsetMs = 0;
    }

    private void OnClearVideo(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { IsBusy: false } vm)
            vm.VideoPath = null;
    }

    private void OnClearTranslation(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { IsBusy: false } vm)
        {
            vm.TargetPath = null;
            vm.TargetTrack = null;
            vm.TargetOffsetMs = 0;
        }
    }

    private async void OnBrowseEmbedded(object? sender, RoutedEventArgs e)
    {
        if (readingTracks || ViewModel is not { IsBusy: false, VideoPath: { } path } vm ||
            TopLevel.GetTopLevel(this) is not Window owner || sender is not Button button)
            return;
        if (!File.Exists(path))
        {
            ShowMaterialFeedback(UiStrings.Get("UiNewMediaMissing"), warning: true);
            return;
        }
        readingTracks = true;
        button.IsEnabled = false;
        try
        {
            if (!await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
                return;
            var tracks = await NewNotebookViewModel.EmbeddedTracks.ListAsync(path);
            if (ViewModel != vm || vm.VideoPath != path || vm.IsBusy)
                return;
            var original = Equals(button.Tag, "original");
            if (await PickTrackAsync(owner, tracks, original, path) is { } track && ViewModel == vm && vm.VideoPath == path)
                vm.SelectTrack(original, track);
        }
        catch (Exception exception) { vm.ReportMaterialError(exception); }
        finally
        {
            readingTracks = false;
            button.IsEnabled = true;
            button.Focus();
        }
    }

    private static Task<Infrastructure.Media.EmbeddedSubtitleTrack?> PickTrackAsync(Window owner,
        IReadOnlyList<Infrastructure.Media.EmbeddedSubtitleTrack> tracks, bool original, string videoPath)
    {
        var content = new StackPanel { Spacing = 8 };
        var cancel = DialogShell.Cancel();
        var dialog = DialogShell.Create(UiStrings.Get(original ? "UiMaterialEmbeddedOriginal" : "UiMaterialEmbeddedTranslation"),
            content, [cancel]);
        if (tracks.Count > 0)
            content.Children.Add(new TextBlock
            {
                Text = string.Format(UiStrings.Get("UiMaterialPickTrackHelp"), Path.GetFileName(videoPath)),
                Classes = { "muted" }, Margin = new Avalonia.Thickness(0, 0, 0, 4),
            });
        if (tracks.Count == 0)
            content.Children.Add(new TextBlock { Text = UiStrings.Get("UiMaterialNoTracks"), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        Button? firstTrack = null;
        foreach (var track in tracks)
        {
            var label = NewNotebookViewModel.TrackLabel(track);
            var detail = new TextBlock
            {
                Text = track.IsText ? track.Codec : string.Format(UiStrings.Get("UiMaterialUnsupportedTrack"), label),
                Classes = { "cardHint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
                Children = { new StackPanel { Spacing = 2, Children = { new TextBlock { Text = label, FontWeight = Avalonia.Media.FontWeight.SemiBold }, detail } } },
            };
            if (track.IsText && owner.TryFindResource("IconChevronRight", out var chevron) && chevron is Avalonia.Media.Geometry geometry)
            {
                var icon = new PathIcon { Data = geometry, Width = 16, Height = 16, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                Grid.SetColumn(icon, 1);
                row.Children.Add(icon);
            }
            var button = new Button
            {
                Content = row, IsEnabled = track.IsText, Classes = { "trackChoice" },
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                MinHeight = 52, Padding = new Avalonia.Thickness(16, 10),
            };
            AutomationProperties.SetName(button, label);
            AutomationProperties.SetHelpText(button, detail.Text);
            button.Click += (_, _) => dialog.Close(track);
            content.Children.Add(button);
            if (track.IsText)
                firstTrack ??= button;
        }
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => (firstTrack ?? cancel).Focus();
        return dialog.ShowDialog<Infrastructure.Media.EmbeddedSubtitleTrack?>(owner);
    }

    private async void OnBrowseVideo(object? sender, RoutedEventArgs e)
    {
        if (await MediaFilePicker.PickAsync(this) is { } path && ViewModel is { } vm)
        {
            vm.VideoPath = path;
        }
    }

    private async void OnBrowseSource(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync(UiStrings.Get("UiChooseSourceSubtitles"), Subtitles) is { } path && ViewModel is { } vm)
        {
            vm.SourcePath = path;
        }
    }

    private async void OnBrowseTarget(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync(UiStrings.Get("UiChooseTargetSubtitles"), Subtitles) is { } path && ViewModel is { } vm)
        {
            vm.TargetPath = path;
        }
    }

    private async void OnBrowseWork(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiStrings.Get("UiWorkFolder") });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path && ViewModel is { } vm)
        {
            vm.WorkDirectory = path;
        }
    }

    private async Task<string?> PickFileAsync(string title, FilePickerFileType type)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [type, FilePickerFileTypes.All] });
        return files is [var file] ? file.TryGetLocalPath() : null;
    }
}
