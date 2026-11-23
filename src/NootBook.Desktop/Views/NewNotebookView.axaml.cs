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
        MaterialDrop.AddHandler(DragDrop.DropEvent, OnMaterialDrop);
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
        NotebookTitleLabel.Text = NotebookMediaDetailsFields.TitleLabel(model.IsAddingSource ? MediaKind.Video : model.Kind);
        AutomationProperties.SetName(NotebookTitle, NotebookTitleLabel.Text);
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
        e.Handled = true;
    }

    private void OnMaterialDrop(object? sender, DragEventArgs e)
    {
        OnMaterialDragOver(sender, e);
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
        MaterialFeedback.Text = pairing.Unsupported.Length > 0
            ? string.Format(UiStrings.Get("UiMaterialUnsupported"), string.Join(", ", pairing.Unsupported.Select(Path.GetFileName)))
            : UiStrings.Get(paths.Length > 0 ? "UiMaterialReviewPairing" : "UiMaterialNoFiles");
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
        if (ViewModel is not { IsBusy: false, HasGeneratedOriginal: false } vm)
            return;
        var originalTrack = vm.SourceTrack;
        var translationTrack = vm.TargetTrack;
        (vm.SourcePath, vm.TargetPath) = (vm.TargetPath, vm.SourcePath);
        (vm.SourceTrack, vm.TargetTrack) = (translationTrack, originalTrack);
        (vm.SourceOffsetMs, vm.TargetOffsetMs) = (vm.TargetOffsetMs, vm.SourceOffsetMs);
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

    private void OnClearGeneratedSubtitles(object? sender, RoutedEventArgs e) => ViewModel?.ClearGeneratedOriginal();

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
            MaterialFeedback.Text = UiStrings.Get("UiNewMediaMissing");
            MaterialFeedback.IsVisible = true;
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
            if (await PickTrackAsync(owner, tracks, original) is { } track && ViewModel == vm && vm.VideoPath == path)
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
        IReadOnlyList<Infrastructure.Media.EmbeddedSubtitleTrack> tracks, bool original)
    {
        var content = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(16) };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var dialog = new Window
        {
            Title = UiStrings.Get(original ? "UiMaterialEmbeddedOriginal" : "UiMaterialEmbeddedTranslation"),
            Width = 460, SizeToContent = SizeToContent.Height, MaxHeight = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = content },
        };
        if (tracks.Count == 0)
            content.Children.Add(new TextBlock { Text = UiStrings.Get("UiMaterialNoTracks") });
        Button? firstTrack = null;
        foreach (var track in tracks)
        {
            var label = NewNotebookViewModel.TrackLabel(track);
            if (!track.IsText)
            {
                content.Children.Add(new TextBlock { Text = string.Format(UiStrings.Get("UiMaterialUnsupportedTrack"), label), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
                continue;
            }
            var button = new Button { Content = label };
            button.Click += (_, _) => dialog.Close(track);
            content.Children.Add(button);
            firstTrack ??= button;
        }
        content.Children.Add(cancel);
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
