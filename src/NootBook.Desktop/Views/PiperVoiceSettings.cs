using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal static class PiperVoiceSettings
{
    private sealed record VoiceRow(string Id, PiperVoice? CatalogVoice, bool Downloaded, bool Active)
    {
        // Piper IDs begin with a locale such as en_US, followed by the speaker and quality.
        public string? Language => CatalogVoice?.Language ??
            (Id.IndexOf('-') is > 0 and var separator ? Id[..separator].Replace('_', '-') : null);

        public override string ToString()
        {
            var state = UiStrings.Get(Downloaded ? "UiVoiceDownloaded" : "UiVoiceNotDownloaded");
            var active = Active ? $" · {UiStrings.Get("UiVoiceInUse")}" : "";
            var size = CatalogVoice is { } voice ? $" · {voice.ModelBytes / 1048576d:F0} MB" : "";
            return $"{Id} · {state}{active}{size}";
        }
    }

    // Japanese and Thai voices need extra Python packages that the app does not install, so they are not offered;
    // one that was already downloaded stays listed so it can be replaced.
    private static readonly string[] UnsupportedLanguages = ["ja", "th"];

    private static bool IsChinese(string? language) => language?.Split('-')[0].Equals("zh", StringComparison.OrdinalIgnoreCase) == true;

    // Each voice: name on the first line, state, language and size in 12px underneath; the voice in use is tagged.
    // Avalonia can build the template with null data (for example while the list is being refilled).
    private static Avalonia.Controls.Templates.FuncDataTemplate<VoiceRow> VoiceTemplate() => new((row, _) =>
    {
        if (row is null)
            return null;
        var details = new List<string> { UiStrings.Get(row.Downloaded ? "UiVoiceDownloaded" : "UiVoiceNotDownloaded") };
        if (row.Language is { } language)
            details.Add(language);
        if (row.CatalogVoice is { } voice)
            details.Add($"{voice.ModelBytes / 1048576d:F0} MB");
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new TextBlock { Text = row.Id, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center } } };
        if (row.Active)
            name.Children.Add(new Border { Classes = { "tag", "ok" }, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = UiStrings.Get("UiVoiceInUse") } });
        var panel = new StackPanel { Spacing = 2, Children = { name, new TextBlock { Text = string.Join(" · ", details), Classes = { "muted" }, FontSize = 12 } } };
        AutomationProperties.SetName(panel, row.ToString());
        return panel;
    }, supportsRecycling: false);

    internal static async Task ShowAsync(Window owner)
    {
        var settings = new LocalSpeechSettings();
        using var lifetime = new CancellationTokenSource();
        using var player = new FfplayAudioPlayer();
        var allLanguages = UiStrings.Get("UiAllVoiceLanguages");
        var languages = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = UiStrings.Get("UiChooseLanguage") };
        AutomationProperties.SetName(languages, UiStrings.Get("UiChooseLanguage"));
        var voices = new ListBox { Height = 280, ItemTemplate = VoiceTemplate() };
        AutomationProperties.SetName(voices, UiStrings.Get("UiChooseVoice"));
        var installedOnly = new CheckBox { Content = UiStrings.Get("UiShowDownloadedVoices") };
        // The voice list's own action (download and use) is the dialog's one primary button.
        var download = new Button { Content = UiStrings.Get("UiDownloadUse"), Classes = { "accent" } };
        var preview = new Button { Content = UiStrings.Get("UiListen") };
        var refresh = new Button { Content = UiStrings.Get("UiReloadVoices"), Classes = { "secondary" } };
        var manual = DialogShell.Secondary(UiStrings.Get("UiManualVoice"));
        manual.Classes.Add("secondary");
        var close = DialogShell.Cancel(UiStrings.Get("UiClose"));
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
        // Stops only the running download; Close (Esc) leaves the dialog.
        var cancelDownload = new Button { Content = UiStrings.Get("UiVoiceCancelDownload"), Classes = { "small" }, IsVisible = false };
        Grid.SetColumn(cancelDownload, 1);
        var progressRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, IsVisible = false,
            Children = { progress, cancelDownload } };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var empty = new TextBlock { Text = UiStrings.Get("UiNoMatchingVoices"), TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        languages.MinWidth = 220;
        languages.HorizontalAlignment = HorizontalAlignment.Left;
        installedOnly.VerticalAlignment = VerticalAlignment.Center;
        var dialog = DialogShell.Create(UiStrings.Get("UiVoiceTitle"), new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = UiStrings.Get("UiVoiceIntro"), TextWrapping = TextWrapping.Wrap, Classes = { "muted" } },
            new WrapPanel { ItemSpacing = 16, LineSpacing = 8, Children = { languages, installedOnly } },
            voices, empty, progressRow, status,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { download, preview, refresh } },
        } }, [manual, close], wide: true);
        PiperVoice[] catalog = [];
        string[] downloaded = [];
        SpeechSettings? saved = null;
        Task operation = Task.CompletedTask;
        CancellationTokenSource? transfer = null;
        bool busy = false;
        bool updatingLanguages = false;
        var failure = "UiVoiceDownloadFailed";

        void UpdateActions()
        {
            refresh.IsEnabled = manual.IsEnabled = !busy;
            var selected = voices.SelectedItem as VoiceRow;
            download.Content = UiStrings.Get(selected?.Downloaded == true ? "UiUseVoice" : "UiDownloadUse");
            download.IsEnabled = !busy && selected is { Language: not null } && !(selected.Active && selected.Downloaded) &&
                (selected.Downloaded || selected.CatalogVoice is not null);
            preview.IsEnabled = !busy && selected?.Downloaded == true;
        }

        bool IsActive(VoiceRow row)
        {
            var model = PiperVoiceCatalog.ModelFile(row.Id);
            return saved?.Voices?.Any(pair => pair.Key.Equals(row.Language, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(pair.Value?.Trim(), model, StringComparison.OrdinalIgnoreCase)) == true;
        }

        string LanguageLabel(VoiceRow row) => row.CatalogVoice is { } voice
            ? $"{voice.LanguageName} ({voice.Language})"
            : catalog.FirstOrDefault(item => item.Language.Equals(row.Language, StringComparison.OrdinalIgnoreCase)) is { } match
                ? $"{match.LanguageName} ({match.Language})" : row.Language ?? UiStrings.Get("UiUnknownVoiceLanguage");

        void ShowVoices(string? selectedId = null)
        {
            selectedId ??= (voices.SelectedItem as VoiceRow)?.Id;
            var localIds = downloaded.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var available = catalog.ToDictionary(voice => voice.Id, StringComparer.OrdinalIgnoreCase);
            var rows = available.Keys.Union(localIds, StringComparer.OrdinalIgnoreCase)
                .Select(id => new VoiceRow(id, available.GetValueOrDefault(id), localIds.Contains(id), Active: false))
                .Select(row => row with { Active = IsActive(row) })
                .Where(row => row.Downloaded || !UnsupportedLanguages.Contains(row.Language?.Split('-')[0], StringComparer.OrdinalIgnoreCase))
                .ToArray();
            var language = languages.SelectedItem as string;
            updatingLanguages = true;
            var labels = rows.Select(LanguageLabel).Distinct().Order().Prepend(allLanguages).ToArray();
            languages.ItemsSource = labels;
            languages.SelectedItem = labels.Contains(language) ? language : allLanguages;
            updatingLanguages = false;
            var visible = rows.Where(row => (languages.SelectedIndex == 0 || LanguageLabel(row) == language) &&
                    (installedOnly.IsChecked != true || row.Downloaded))
                .OrderByDescending(row => row.Active).ThenByDescending(row => row.Downloaded)
                .ThenBy(row => row.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            voices.ItemsSource = visible;
            voices.SelectedItem = visible.FirstOrDefault(row => row.Id == selectedId) ?? visible.FirstOrDefault();
            voices.IsVisible = visible.Length > 0;
            empty.IsVisible = visible.Length == 0;
            UpdateActions();
        }

        // failureKey names the step for error messages; a step may narrow it while it runs.
        async Task RunAsync(Func<Task> action, string failureKey = "UiVoiceDownloadFailed")
        {
            if (busy)
                return;
            busy = true;
            failure = failureKey;
            var cancelled = false;
            UpdateActions();
            try { await action(); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (OperationCanceledException exception) when (exception.InnerException is not TimeoutException)
            {
                status.Text = UiStrings.Get("UiVoiceDownloadCancelled");
                cancelled = true;
            }
            catch (Exception exception)
            {
                var message = UiStrings.Get(failure);
                DesktopDiagnostics.Failure(message, exception);
                status.Text = string.Format(message, failure == "UiVoicePreviewFailed"
                    ? UiStrings.ErrorDetail(exception) : UiStrings.DownloadFailureReason(exception));
            }
            finally { busy = false; progressRow.IsVisible = false; progress.IsIndeterminate = false; UpdateActions(); }
            // The Cancel button that had the focus is gone; continue on the button that retries.
            if (cancelled)
                (download.IsEnabled ? download : preview).Focus();
        }

        // Runs a download that the Cancel button can stop without closing the dialog.
        async Task TransferAsync(Func<CancellationToken, Task> action)
        {
            using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            transfer = source;
            progress.Value = 0;
            progressRow.IsVisible = cancelDownload.IsVisible = true;
            try { await action(source.Token); }
            finally
            {
                transfer = null;
                cancelDownload.IsVisible = false;
            }
        }

        // Chinese voices need a one-time download on the app-managed runtime; ask first because it is larger than a voice.
        async Task<bool> EnsureChineseAsync(VoiceRow row)
        {
            if (!IsChinese(row.Language) || !await settings.NeedsChineseSupportAsync(lifetime.Token))
                return true;
            var size = $"{PiperRuntimeInstaller.ChineseDownloadBytes / 1048576d:F0}";
            if (!await DialogShell.ConfirmAsync(dialog, UiStrings.Get("UiChineseSupportTitle"),
                    string.Format(UiStrings.Get("UiChineseSupportMessage"), size), UiStrings.Get("UiChineseSupportConfirm")))
            {
                status.Text = UiStrings.Get("UiChineseSupportDeclined");
                return false;
            }

            var previous = failure;
            failure = "UiChineseSupportFailed";
            status.Text = UiStrings.Get("UiChineseSupportInstalling");
            progress.IsIndeterminate = true;
            await TransferAsync(token => LocalSpeechSettings.InstallChineseSupportAsync(new Progress<RuntimeInstallProgress>(step =>
            {
                progress.IsIndeterminate = step.Fraction is null;
                if (step.Fraction is { } fraction)
                    progress.Value = fraction * 100;
            }), token));
            progress.IsIndeterminate = false;
            progressRow.IsVisible = false;
            failure = previous;
            return true;
        }

        async Task RefreshLocalAsync(string? selectedId = null)
        {
            downloaded = PiperVoiceCatalog.ListDownloaded();
            ShowVoices(selectedId);
            saved = await settings.LoadAsync(lifetime.Token);
            ShowVoices(selectedId);
        }

        Task LoadAsync() => RunAsync(async () =>
        {
            await RefreshLocalAsync();
            status.Text = UiStrings.Get("UiVoiceLoading");
            try
            {
                using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                request.CancelAfter(TimeSpan.FromSeconds(12));
                catalog = await PiperVoiceCatalog.LoadAsync(request.Token);
                ShowVoices();
                status.Text = string.Format(UiStrings.Get("UiVoiceCount"), catalog.Length);
            }
            catch (Exception exception) when (!lifetime.IsCancellationRequested)
            {
                DesktopDiagnostics.Failure("Could not load the Piper voice catalog.", exception);
                status.Text = UiStrings.Get("UiVoiceCatalogUnavailable");
            }
        });

        languages.SelectionChanged += (_, _) => { if (!updatingLanguages) ShowVoices(); };
        installedOnly.IsCheckedChanged += (_, _) => ShowVoices();
        voices.SelectionChanged += (_, _) => UpdateActions();
        refresh.Click += (_, _) => operation = LoadAsync();
        close.Click += (_, _) => dialog.Close();
        cancelDownload.Click += (_, _) => transfer?.Cancel();
        manual.Click += (_, _) => operation = RunAsync(async () =>
        {
            await MainWindow.ShowManualSpeechSettingsAsync(dialog);
            await RefreshLocalAsync();
        });
        download.Click += (_, _) => operation = RunAsync(async () =>
        {
            if (voices.SelectedItem is not VoiceRow { Language: { } language } row)
                return;

            if (!await EnsureChineseAsync(row))
                return;
            var model = PiperVoiceCatalog.ModelFile(row.Id);
            if (!row.Downloaded && row.CatalogVoice is { } voice)
            {
                status.Text = string.Format(UiStrings.Get("UiVoiceDownloading"), row.Id);
                await TransferAsync(async token =>
                    model = await PiperVoiceCatalog.InstallAsync(voice, new Progress<double>(value => progress.Value = value), token));
                downloaded = PiperVoiceCatalog.ListDownloaded();
                ShowVoices(row.Id);
            }

            await settings.SelectVoiceAsync(language, model, lifetime.Token);
            await RefreshLocalAsync(row.Id);
            status.Text = string.Format(UiStrings.Get("UiVoiceSelected"), row.Id);
        });
        preview.Click += (_, _) => operation = RunAsync(async () =>
        {
            if (voices.SelectedItem is not VoiceRow { Downloaded: true } row || !await EnsureChineseAsync(row))
                return;
            status.Text = UiStrings.Get("UiVoiceSynthesizing");
            var language = row.Language ?? "en";
            var samples = new Dictionary<string, string> { ["zh"] = "你好，這是一段語音測試。", ["ja"] = "こんにちは。音声のテストです。",
                ["fr"] = "Bonjour, ceci est un test.", ["de"] = "Hallo, das ist ein Test.", ["es"] = "Hola, esta es una prueba." };
            var sample = samples.GetValueOrDefault(language.Split('-')[0], "Hello. This is a voice test.");
            var path = await settings.PreviewAsync(PiperVoiceCatalog.ModelFile(row.Id), sample, language, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            player.Play(path);
            status.Text = string.Format(UiStrings.Get("UiVoicePlaying"), row.Id);
        }, "UiVoicePreviewFailed");
        dialog.Opened += (_, _) => operation = LoadAsync();
        dialog.Closing += (_, _) => lifetime.Cancel();
        ShowVoices();
        await dialog.ShowDialog(owner);
        await operation;
    }
}
