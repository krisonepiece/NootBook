using NootBook.Application.Media;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NootBook.Application.Library;
using NootBook.Application.Subtitles;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Common;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

internal sealed partial class NotebookEditorWindow : Window
{
    private readonly NotebookViewModel notebook;
    private readonly MainWindowViewModel? main;
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool opensMaterials;
    private readonly bool canImportFirstOriginal;
    private Metadata original;
    private long revision;
    private string? localVideoPath;
    private SubtitleSelection? pendingSubtitle;
    private TranslationImportDraft? translationPreview;
    private OriginalSubtitleReplacementPreview? originalPreview;
    private CancellationTokenSource? previewCancellation;
    private int materialsLoadVersion;
    private bool busy;
    private bool closing;
    private bool confirming;

    internal NotebookEditorWindow(NotebookViewModel notebook, MainWindowViewModel? main, bool opensMaterials,
        bool canManageVideo, bool canImportOriginal, bool canEditTranslationManually, bool canUseAi,
        Guid? initialSourceId = null)
    {
        this.notebook = notebook;
        this.main = main;
        this.opensMaterials = opensMaterials;
        canImportFirstOriginal = canImportOriginal;
        var snapshot = notebook.Snapshot;
        revision = snapshot.Revision;
        var entry = CurrentEntry;
        original = new(snapshot.Title, snapshot.Kind, snapshot.SourceLanguage, snapshot.TargetLanguage, entry?.Category ?? "",
            snapshot.MediaDetails);

        InitializeComponent();
        NotebookName.Text = original.Title;
        BasicTab.IsVisible = main is not null;
        EditorTabs.SelectedIndex = opensMaterials || main is null ? 1 : 0;
        if (!BasicTab.IsVisible)
        {
            EditorTabs.Classes.Add("singleTab");
            Title = Heading.Text = UiStrings.Get("UiMaterialFiles");
        }
        NotebookTitle.Text = original.Title;
        var kinds = Enum.GetValues<MediaKind>().Select(kind => new KindChoice(kind, NotebookKindLabel.For(kind))).ToArray();
        Kind.ItemsSource = kinds;
        Kind.SelectedItem = kinds.FirstOrDefault(choice => choice.Value == original.Kind);
        MediaDetailsForm.Initialize(original.Kind, original.Details, main?.GetMediaGroups(original.Kind) ?? []);
        UpdateTitleLabel(original.Kind);
        Kind.SelectionChanged += (_, _) =>
        {
            if (Kind.SelectedItem is KindChoice selected)
            {
                MediaDetailsForm.SetKind(selected.Value, main?.GetMediaGroups(selected.Value) ?? []);
                UpdateTitleLabel(selected.Value);
                KindChangeHelp.IsVisible = selected.Value != original.Kind && original.Details?.GroupId is not null;
            }
        };
        Category.ItemsSource = main?.LibraryFolders.Select(folder => folder.Category).OfType<string>().ToArray();
        Category.Text = original.Category;
        CategoryGroup.IsVisible = CoverGroup.IsVisible = entry is not null;
        ConfigureLanguage(SourceLanguage, CustomSourceLanguage, original.SourceLanguage);
        ConfigureLanguage(TargetLanguage, CustomTargetLanguage, original.TargetLanguage);
        PreviewLines.ItemTemplate = new FuncDataTemplate<SubtitlePreviewRow>((row, _) =>
            row is null ? null : BuildPreviewRow(row));
        var sources = notebook.EditorSources;
        MaterialSource.ItemsSource = sources;
        MaterialSource.ItemTemplate = new FuncDataTemplate<NotebookEditorSource>((source, _) =>
            new TextBlock { Text = source?.Title, TextWrapping = TextWrapping.Wrap });
        MaterialSource.SelectedItem = sources.FirstOrDefault(source => source.Id == initialSourceId) ?? sources.FirstOrDefault();
        SourcePicker.IsVisible = sources.Count > 1;
        EditVideo.IsVisible = canManageVideo;
        ManualTranslation.IsVisible = canEditTranslationManually;
        AiTranslation.IsVisible = canUseAi;
        ApplyCoverState();
        UpdateActions();

        SaveMetadata.Click += SaveMetadataAsync;
        CancelMetadata.Click += CloseClickedAsync;
        CloseMaterials.Click += CloseClickedAsync;
        ChooseCover.Click += ChooseCoverAsync;
        RemoveCover.Click += RemoveCoverAsync;
        EditVideo.Click += async (_, _) => await TryCloseAsync(NotebookEditorAction.Video);
        RecutAudio.Click += async (_, _) => await RecutAudioAsync();
        ImportOriginal.Click += async (_, _) =>
        {
            if (CanReplaceOriginal)
                await PickSubtitleAsync(original: true);
            else
                await TryCloseAsync(NotebookEditorAction.Original);
        };
        ManualTranslation.Click += async (_, _) => await TryCloseAsync(NotebookEditorAction.ManualTranslation);
        AiTranslation.Click += async (_, _) => await TryCloseAsync(NotebookEditorAction.AiTranslation);
        PickTranslation.Click += async (_, _) => await PickSubtitleAsync(original: false);
        ClearOriginal.Click += async (_, _) => await ClearSubtitleSelectionAsync();
        ClearTranslation.Click += async (_, _) => await ClearSubtitleSelectionAsync();
        MaterialSource.SelectionChanged += async (_, _) =>
        {
            if (closing || pendingSubtitle is not null)
                return;
            localVideoPath = null;
            InvalidatePreview();
            await RefreshMaterialsAsync();
        };
        OriginalOffset.ValueChanged += (_, _) => InvalidatePreview();
        TranslationOffset.ValueChanged += (_, _) => InvalidatePreview();
        FillOnly.IsCheckedChanged += (_, _) => InvalidatePreview();
        OnlyNeedsReview.IsCheckedChanged += (_, _) => RefreshPreviewRows();
        PreviewImport.Click += PreviewAsync;
        ApplyImport.Click += ApplyAsync;
        CancelPreview.Click += (_, _) => previewCancellation?.Cancel();
        BackToMaterials.Click += (_, _) =>
        {
            InvalidatePreview();
            PreviewImport.Focus();
        };
        Opened += LoadAsync;
        Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
    }

    private LibraryEntry? CurrentEntry => main?.Notebooks.FirstOrDefault(entry =>
        entry.NotebookId == notebook.Snapshot.NotebookId &&
        string.Equals(entry.Directory, notebook.Directory, StringComparison.OrdinalIgnoreCase));

    private NotebookEditorSource? CurrentSource => MaterialSource.SelectedItem as NotebookEditorSource;

    internal Guid? SelectedSourceId => CurrentSource?.Id;

    private bool CanReplaceOriginal => CurrentSource?.CanReplaceOriginal ?? notebook.HasDialogues;

    private bool CanImportTranslation => CurrentSource?.CanImportTranslation ?? notebook.CanImportTranslationFile;

    private bool HasPreview => translationPreview is not null || originalPreview is not null;

    private void ConfigureLanguage(ComboBox selector, TextBox custom, string current)
    {
        var choices = NewNotebookViewModel.AvailableLanguages;
        selector.ItemsSource = choices;
        selector.ItemTemplate = new FuncDataTemplate<NotebookLanguageOption>((item, _) =>
            new TextBlock { Text = item?.Label, TextWrapping = TextWrapping.Wrap });
        selector.SelectedItem = choices.FirstOrDefault(choice => string.Equals(choice.Tag, current, StringComparison.OrdinalIgnoreCase))
            ?? choices[^1];
        custom.Text = current;
        custom.IsVisible = selector.SelectedItem is NotebookLanguageOption { Tag: null };
        selector.SelectionChanged += (_, _) =>
        {
            custom.IsVisible = selector.SelectedItem is NotebookLanguageOption { Tag: null };
            UpdateLanguageHelp();
        };
        custom.TextChanged += (_, _) => UpdateLanguageHelp();
    }

    private void UpdateLanguageHelp()
    {
        LanguageChangeHelp.IsVisible = ReadLanguage(SourceLanguage, CustomSourceLanguage) != original.SourceLanguage ||
            ReadLanguage(TargetLanguage, CustomTargetLanguage) != original.TargetLanguage;
    }

    private void UpdateTitleLabel(MediaKind kind)
    {
        NotebookTitleLabel.Text = NotebookMediaDetailsFields.TitleLabel(kind);
        AutomationProperties.SetName(NotebookTitle, NotebookTitleLabel.Text);
    }

    private Metadata ReadMetadata(NotebookMediaDetails? details) => new(NotebookTitle.Text?.Trim() ?? "", (Kind.SelectedItem as KindChoice)?.Value ?? original.Kind,
        ReadLanguage(SourceLanguage, CustomSourceLanguage), ReadLanguage(TargetLanguage, CustomTargetLanguage),
        Category.Text?.Trim() ?? "", details);

    private bool HasMetadataChanges() =>
        !MediaDetailsForm.TryGetDetails(out var details, showErrors: false) || ReadMetadata(details) != original;

    private static string ReadLanguage(ComboBox selector, TextBox custom) =>
        (selector.SelectedItem as NotebookLanguageOption)?.Tag ?? custom.Text?.Trim() ?? "";

    private async void LoadAsync(object? sender, EventArgs e)
    {
        if (opensMaterials || main is null)
        {
            if (PickTranslation.IsEnabled) PickTranslation.Focus();
            else if (ImportOriginal.IsVisible) ImportOriginal.Focus();
            else CloseMaterials.Focus();
        }
        else
        {
            NotebookTitle.Focus();
            NotebookTitle.SelectAll();
        }
        await RefreshMaterialsAsync();
    }

    private async Task RefreshMaterialsAsync()
    {
        var version = ++materialsLoadVersion;
        try
        {
            var materials = await notebook.LoadEditorMaterialsAsync(SelectedSourceId, lifetime.Token);
            if (closing || version != materialsLoadVersion)
                return;
            localVideoPath = materials.VideoPath is { } linkedPath && File.Exists(linkedPath) ? linkedPath : null;
            VideoStatus.Text = materials.VideoPath is { } video
                ? Path.GetFileName(video) + (localVideoPath is null ? $" · {UiStrings.Get("UiNotebookMaterialMissing")}" : "")
                : UiStrings.Get(notebook.Snapshot.Media is not null ? "UiNotebookMaterialMissing" : "UiNotebookMaterialEmpty");
            var hasVideo = materials.VideoPath is not null || notebook.Snapshot.Media is not null;
            EditVideo.Content = UiStrings.Get(hasVideo ? "UiVideoRelink" : "UiVideoChoose");
            OriginalStatus.Text = pendingSubtitle is { IsOriginal: true } original ? Path.GetFileName(original.Path)
                : materials.OriginalPath is { } path ? Path.GetFileName(path)
                : UiStrings.Get(CanReplaceOriginal ? "UiNotebookMaterialPresent" : "UiNotebookMaterialEmpty");
            TranslationStatus.Text = pendingSubtitle is { IsOriginal: false } translation ? Path.GetFileName(translation.Path)
                : materials.TranslationPath is { } translated ? Path.GetFileName(translated)
                : UiStrings.Get(materials.HasTranslation ? "UiNotebookMaterialPresent" : "UiNotebookMaterialEmpty");
            ImportOriginal.Content = UiStrings.Get(CanReplaceOriginal ? "UiNotebookEditorReplaceOriginal" : "UiNotebookAddOriginal");
            PickTranslation.Content = UiStrings.Get(materials.HasTranslation ? "UiNotebookChooseTranslation" : "UiNotebookAddTranslation");
            UpdateActions();
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception exception)
        {
            if (version == materialsLoadVersion)
                ReportFailure(MaterialsStatus, "UiNotebookMaterialsFailed", exception);
        }
    }

    private async void SaveMetadataAsync(object? sender, RoutedEventArgs e)
    {
        if (busy || main is null)
            return;
        if (string.IsNullOrWhiteSpace(NotebookTitle.Text))
        {
            MetadataStatus.Text = UiStrings.Get("UiNotebookNameRequired");
            NotebookTitle.Focus();
            return;
        }
        if (!TryLanguage(ReadLanguage(SourceLanguage, CustomSourceLanguage), CustomSourceLanguage, out var source) ||
            !TryLanguage(ReadLanguage(TargetLanguage, CustomTargetLanguage), CustomTargetLanguage, out var target) ||
            !MediaDetailsForm.TryGetDetails(out var details))
            return;
        var candidate = ReadMetadata(details);
        SetBusy(true);
        try
        {
            await main.SaveNotebookMetadataAsync(notebook, revision, candidate.Title, source, target, candidate.Kind, candidate.Category,
                candidate.Details);
            revision = notebook.Snapshot.Revision;
            original = candidate with { SourceLanguage = source, TargetLanguage = target, Details = notebook.Snapshot.MediaDetails };
            NotebookTitle.Text = original.Title;
            Category.Text = original.Category;
            CustomSourceLanguage.Text = source;
            CustomTargetLanguage.Text = target;
            NotebookName.Text = original.Title;
            MediaDetailsForm.AcceptDetails(original.Details, main.GetMediaGroups(original.Kind));
            KindChangeHelp.IsVisible = false;
            MetadataStatus.Text = UiStrings.Get("UiNotebookChangesSaved");
            if (HasPreview)
                InvalidatePreview();
        }
        catch (UiException exception) when (exception.Key == "UiMediaDuplicatePosition")
        {
            MetadataStatus.Text = null;
            Dispatcher.UIThread.Post(() => MediaDetailsForm.ShowDuplicatePosition(exception.LocalizedMessage));
        }
        catch (Exception exception)
        {
            var snapshot = notebook.Snapshot;
            if (snapshot.Revision > revision && snapshot.Title == candidate.Title && snapshot.Kind == candidate.Kind &&
                snapshot.SourceLanguage == source && snapshot.TargetLanguage == target && snapshot.MediaDetails == candidate.Details)
            {
                revision = snapshot.Revision;
                original = candidate with { SourceLanguage = source, TargetLanguage = target, Category = original.Category };
                InvalidatePreview();
                ReportFailure(MetadataStatus, "UiNotebookShelfUpdateFailed", exception);
            }
            else
                ReportFailure(MetadataStatus, "UiNotebookSaveFailed", exception);
        }
        finally { SetBusy(false); }
    }

    private bool TryLanguage(string value, TextBox field, out string normalized)
    {
        try
        {
            normalized = LanguageTag.Normalize(value);
            return true;
        }
        catch (ArgumentException)
        {
            normalized = "";
            MetadataStatus.Text = UiStrings.Get("UiNotebookLanguageInvalid");
            field.Focus();
            return false;
        }
    }

    private void ApplyCoverState()
    {
        var path = CurrentEntry?.CoverPath;
        RemoveCover.IsEnabled = path is not null;
        CoverStatus.Text = path is not null ? UiStrings.Get("UiNotebookMaterialPresent") : UiStrings.Get("UiNotebookDefaultCover");
    }

    private async void ChooseCoverAsync(object? sender, RoutedEventArgs e)
    {
        if (busy) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get("UiChooseCover"),
                FileTypeFilter = [new FilePickerFileType(UiStrings.Get("UiCoverImage")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }],
            });
            if (files is [var file] && file.TryGetLocalPath() is { } path)
                await UpdateCoverAsync(path);
        }
        catch (Exception exception)
        {
            ReportFailure(MetadataStatus, "UiNotebookSaveFailed", exception);
        }
    }

    private async void RemoveCoverAsync(object? sender, RoutedEventArgs e) => await UpdateCoverAsync(null);

    private async Task UpdateCoverAsync(string? path)
    {
        if (busy || main is null || CurrentEntry is not { } entry)
            return;
        SetBusy(true);
        try
        {
            await main.SaveNotebookCoverForEditorAsync(entry, path);
            ApplyCoverState();
            MetadataStatus.Text = main.StatusMessage;
        }
        catch (Exception exception)
        {
            ReportFailure(MetadataStatus, "UiNotebookSaveFailed", exception);
        }
        finally { SetBusy(false); }
    }

    private async Task PickSubtitleAsync(bool original)
    {
        if (busy || (original ? !CanReplaceOriginal : !CanImportTranslation))
            return;
        try
        {
            var sourceId = SelectedSourceId;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get(original ? "UiNotebookEditorReplaceOriginal" : "UiNotebookChooseTranslation"),
                FileTypeFilter = [new FilePickerFileType(UiStrings.Get("UiSrtFileType")) { Patterns = MaterialPairing.SubtitlePatterns }],
            });
            if (!closing && SelectedSourceId == sourceId && files is [var file] && file.TryGetLocalPath() is { } path)
            {
                pendingSubtitle = new(path, original, sourceId);
                InvalidatePreview();
                await RefreshMaterialsAsync();
                if (!closing)
                    (original ? OriginalOffset : TranslationOffset).Focus();
            }
        }
        catch (Exception exception)
        {
            ReportFailure(MaterialsStatus, "UiNotebookMaterialsFailed", exception);
        }
    }

    private async Task ClearSubtitleSelectionAsync()
    {
        if (busy || pendingSubtitle is not { } selection)
            return;
        pendingSubtitle = null;
        InvalidatePreview();
        await RefreshMaterialsAsync();
        if (!closing)
            (selection.IsOriginal ? ImportOriginal : PickTranslation).Focus();
    }

    private async Task RecutAudioAsync()
    {
        if (busy || localVideoPath is not { } path || !CanImportTranslation)
            return;
        SetBusy(true);
        try
        {
            await NotebookSourceAudioDialog.ShowAsync(this, notebook, SelectedSourceId, path);
            if (revision != notebook.Snapshot.Revision)
            {
                revision = notebook.Snapshot.Revision;
                InvalidatePreview();
                await RefreshMaterialsAsync();
            }
        }
        catch (Exception exception)
        {
            ReportFailure(MaterialsStatus, "UiNotebookMaterialsFailed", exception);
        }
        finally
        {
            SetBusy(false);
            if (!closing)
                RecutAudio.Focus();
        }
    }

    private async void PreviewAsync(object? sender, RoutedEventArgs e)
    {
        if (busy || pendingSubtitle is not { } input)
            return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        previewCancellation = cancellation;
        SetBusy(true);
        MaterialsStatus.Text = UiStrings.Get(input.IsOriginal ? "UiNotebookEditorReadingOriginal" : "UiNotebookReadingTranslation");
        CancelPreview.Focus();
        try
        {
            if (input.IsOriginal)
            {
                var preview = await notebook.PreviewOriginalSubtitleReplacementAsync(input.Path,
                    (int)(OriginalOffset.Value ?? 0), input.SourceId, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                originalPreview = preview;
                PreviewTitle.Text = UiStrings.Get("UiNotebookEditorOriginalPreviewTitle");
                PreviewBeforeLabel.Text = UiStrings.Get("UiNotebookEditorOriginalBefore");
                PreviewAfterLabel.Text = UiStrings.Get("UiNotebookEditorOriginalAfter");
                PreviewSummary.Text = string.Format(UiStrings.Get("UiNotebookEditorOriginalPreviewSummary"),
                    preview.RetainedCount, preview.AddedCount, preview.RemovedCount, preview.AffectedCardCount);
                OnlyNeedsReview.Content = UiStrings.Get("UiNotebookEditorOriginalPreviewOnlyRemoved");
                OnlyNeedsReview.IsVisible = preview.RemovedCount > 0;
                MaterialsStatus.Text = null;
            }
            else
            {
                var preview = await notebook.PreviewTranslationImportAsync(input.Path,
                    (int)(TranslationOffset.Value ?? 0), FillOnly.IsChecked == true, cancellation.Token, input.SourceId);
                cancellation.Token.ThrowIfCancellationRequested();
                translationPreview = preview;
                PreviewTitle.Text = UiStrings.Get("UiPreviewAlignment");
                PreviewBeforeLabel.Text = UiStrings.Get("UiNotebookOriginalSubtitles");
                PreviewAfterLabel.Text = UiStrings.Get("UiNotebookPreviewTranslation");
                PreviewSummary.Text = string.Format(UiStrings.Get("UiNotebookTranslationPreviewSummary"),
                    preview.Changes.Count, preview.PreservedCount, preview.ReviewCount);
                OnlyNeedsReview.Content = UiStrings.Get("UiNotebookPreviewOnlyReview");
                OnlyNeedsReview.IsVisible = preview.ReviewCount > 0;
                MaterialsStatus.Text = preview.Changes.Count > 0 ? null : UiStrings.Get(preview.CanSaveCandidates
                    ? "UiNotebookTranslationCandidatesOnly" : "UiNotebookTranslationNoChanges");
            }
            OnlyNeedsReview.IsChecked = false;
            RefreshPreviewRows();
            UpdateActions();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            MaterialsStatus.Text = UiStrings.Get(input.IsOriginal ? "UiNotebookEditorOriginalPreviewCancelled" : "UiNotebookTranslationPreviewCancelled");
        }
        catch (Exception exception)
        {
            ReportFailure(MaterialsStatus, "UiNotebookMaterialsFailed", exception);
        }
        finally
        {
            previewCancellation = null;
            SetBusy(false);
            if (!closing)
                _ = HasPreview ? PreviewTitle.Focus() : PreviewImport.Focus();
        }
    }

    private async void ApplyAsync(object? sender, RoutedEventArgs e)
    {
        if (busy || !HasPreview || pendingSubtitle is not { } input)
            return;
        SetBusy(true);
        MaterialsStatus.Text = UiStrings.Get("UiNewImportingSubtitles");
        try
        {
            var applied = originalPreview is { } original
                ? await notebook.ApplyOriginalSubtitleReplacementAsync(original, input.Path)
                : translationPreview is { } translation && await notebook.ApplyTranslationImportAsync(translation);
            if (applied)
            {
                revision = notebook.Snapshot.Revision;
                pendingSubtitle = null;
                InvalidatePreview();
                await RefreshMaterialsAsync();
                MaterialsStatus.Text = UiStrings.Get("UiSubtitleImportReady");
            }
            else
            {
                InvalidatePreview();
                MaterialsStatus.Text = notebook.Message ?? UiStrings.Get("UiSubtitleImportStale");
            }
        }
        catch (Exception exception)
        {
            InvalidatePreview();
            ReportFailure(MaterialsStatus, "UiNotebookMaterialsFailed", exception);
        }
        finally
        {
            SetBusy(false);
            if (!HasPreview)
                (input.IsOriginal ? ImportOriginal : PickTranslation).Focus();
        }
    }

    private void InvalidatePreview()
    {
        translationPreview = null;
        originalPreview = null;
        PreviewLines.ItemsSource = null;
        MaterialsStatus.Text = null;
        UpdateActions();
    }

    private void RefreshPreviewRows()
    {
        if (originalPreview is { } original)
        {
            PreviewLines.ItemsSource = original.Changes
                .Where(change => OnlyNeedsReview.IsChecked != true || change.After is null)
                .Select(change => new SubtitlePreviewRow((change.After ?? change.Before)!.Start,
                    change.Before?.OriginalText ?? "—", change.After?.OriginalText ?? "—",
                    UiStrings.Get(change.Before is null ? "UiNotebookEditorOriginalAdded"
                        : change.After is null ? "UiNotebookEditorOriginalRemoved" : "UiNotebookEditorOriginalRetained")))
                .OrderBy(row => row.Time).ToArray();
            return;
        }
        if (translationPreview is not { } preview)
            return;
        var reviewRows = preview.ReviewLines.Select(line => new SubtitlePreviewRow(line.Start, line.OriginalText,
            line.Translation ?? "—", UiStrings.Get("UiNotebookPreviewNeedsReview")));
        var changeRows = preview.Changes.Select(change => new SubtitlePreviewRow(change.Before.Start,
            change.Before.OriginalText, change.After.Translation ?? "",
            UiStrings.Get(string.IsNullOrWhiteSpace(change.Before.Translation)
                ? "UiNotebookNewTranslation" : "UiNotebookUpdatedTranslation")));
        PreviewLines.ItemsSource = (OnlyNeedsReview.IsChecked == true ? reviewRows : changeRows.Concat(reviewRows))
            .OrderBy(row => row.Time).ToArray();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        MetadataFields.IsEnabled = !value;
        UpdateActions();
    }

    private void UpdateActions()
    {
        var previewing = HasPreview;
        MaterialScroll.IsVisible = !previewing;
        PreviewPanel.IsVisible = previewing;
        OriginalOptions.IsVisible = pendingSubtitle is { IsOriginal: true };
        TranslationOptions.IsVisible = pendingSubtitle is { IsOriginal: false };
        MaterialSource.IsEnabled = !busy && pendingSubtitle is null;
        SaveMetadata.IsEnabled = !busy;
        ImportOriginal.IsVisible = CanReplaceOriginal || canImportFirstOriginal;
        ImportOriginal.IsEnabled = !busy && pendingSubtitle is not { IsOriginal: false };
        PickTranslation.IsEnabled = !busy && CanImportTranslation && pendingSubtitle is not { IsOriginal: true };
        MaterialsHelp.Text = !CanImportTranslation ? UiStrings.Get("UiNotebookTranslationNeedsOriginal") : null;
        MaterialsHelp.IsVisible = MaterialsHelp.Text is not null;
        PreviewImport.IsVisible = !previewing && (CanImportTranslation || CanReplaceOriginal) && pendingSubtitle is not null;
        PreviewImport.IsEnabled = !busy && pendingSubtitle is not null;
        ApplyImport.IsVisible = originalPreview?.Changes.Count > 0 || translationPreview?.CanApply == true;
        ApplyImport.IsEnabled = !busy;
        BackToMaterials.IsVisible = previewing;
        BackToMaterials.IsEnabled = !busy;
        RecutAudio.IsVisible = localVideoPath is not null && CanImportTranslation;
        EditVideo.IsEnabled = RecutAudio.IsEnabled = ManualTranslation.IsEnabled = AiTranslation.IsEnabled = !busy;
        OriginalOptions.IsEnabled = TranslationOptions.IsEnabled = !busy;
        CloseMaterials.IsEnabled = CancelMetadata.IsEnabled = !busy;
        CancelPreview.IsVisible = previewCancellation is not null;
    }

    private static Grid BuildPreviewRow(SubtitlePreviewRow row)
    {
        var panel = new Grid { ColumnDefinitions = new("88,*,*,112"), ColumnSpacing = 10 };
        var values = new[] { row.Time.ToString(@"hh\:mm\:ss"), row.Before, row.After, row.Result };
        for (var index = 0; index < values.Length; index++)
        {
            var cell = new TextBlock { Text = values[index], TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(cell, index);
            panel.Children.Add(cell);
        }
        return panel;
    }

    private static void ReportFailure(TextBlock status, string messageKey, Exception exception)
    {
        status.Text = string.Format(UiStrings.Get(messageKey), UiStrings.ErrorDetail(exception));
        DesktopDiagnostics.Failure(status.Text, exception);
    }

    private async void CloseClickedAsync(object? sender, RoutedEventArgs e) => await TryCloseAsync(NotebookEditorAction.None);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            if (previewCancellation is { } cancellation)
                cancellation.Cancel();
            else
                _ = TryCloseAsync(NotebookEditorAction.None);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closing) return;
        e.Cancel = true;
        Dispatcher.UIThread.Post(async () => await TryCloseAsync(NotebookEditorAction.None));
    }

    private async Task TryCloseAsync(NotebookEditorAction action)
    {
        if (busy || confirming || closing)
            return;
        if ((main is not null && HasMetadataChanges()) || pendingSubtitle is not null)
        {
            confirming = true;
            try
            {
                if (!await ConfirmDiscardAsync())
                    return;
            }
            finally { confirming = false; }
        }
        closing = true;
        Close(action);
    }

    private Task<bool> ConfirmDiscardAsync()
    {
        var keep = new Button { Content = UiStrings.Get("UiNotebookContinueEditing"), IsCancel = true };
        var discard = new Button { Content = UiStrings.Get("UiNotebookDiscardChanges") };
        var confirmation = new Window
        {
            Title = UiStrings.Get("UiNotebookUnsavedTitle"),
            Width = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = UiStrings.Get("UiNotebookUnsavedMessage"), TextWrapping = TextWrapping.Wrap },
                    new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { keep, discard } },
                },
            },
        };
        keep.Click += (_, _) => confirmation.Close(false);
        discard.Click += (_, _) => confirmation.Close(true);
        confirmation.Opened += (_, _) => keep.Focus();
        return confirmation.ShowDialog<bool>(this);
    }

    private sealed record Metadata(string Title, MediaKind Kind, string SourceLanguage, string TargetLanguage, string Category,
        NotebookMediaDetails? Details);

    private sealed record KindChoice(MediaKind Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record SubtitlePreviewRow(TimeSpan Time, string Before, string After, string Result);

    private sealed record SubtitleSelection(string Path, bool IsOriginal, Guid? SourceId);
}

internal enum NotebookEditorAction
{
    None,
    Video,
    Original,
    ManualTranslation,
    AiTranslation,
}
