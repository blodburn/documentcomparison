using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DocumentCompare.Avalonia.Controls;
using DocumentCompare.Avalonia.Engine;
using DocumentCompare.Avalonia.Models;
using DocumentCompare.Avalonia.Localization;

namespace DocumentCompare.Avalonia.Views;

public partial class MainWindow : Window
{
    private readonly NativeComparisonEngine _engine = new();
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _exportCts;
    private ComparisonResultVm? _result;
    private readonly string?[] _selectedPaths = new string?[3];
    private readonly Dictionary<int, (string Normal, string Compact)> _searchIndex = new();
    private readonly DispatcherTimer _searchDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private string[] _lastPaths = Array.Empty<string>();
    private int _lastBaseIndex;
    private string _lastMode = "auto";
    private bool _lastIncludeAc;
    private bool _lastIncludePunctuation = true;
    private UiLanguage _language = UiLocalization.DetectSystemLanguage();


    // Named XAML controls are resolved explicitly. This intentionally avoids Avalonia's
    // Roslyn name-source-generator so the project also builds with the .NET 8 SDK.
    private MenuItem HelpMenuItem = null!;
    private MenuItem QuickGuideMenuItem = null!;
    private MenuItem LanguageMenuItem = null!;
    private MenuItem KoreanLanguageMenuItem = null!;
    private MenuItem EnglishLanguageMenuItem = null!;
    private TextBlock AppTitleText = null!;
    private Button QuickCompareModeButton = null!;
    private Button VersionHistoryModeButton = null!;
    private Grid QuickCompareWorkspace = null!;
    private ContentControl VersionHistoryHost = null!;
    private TextBlock ModeLabel = null!;
    private ComboBoxItem ModeAutoItem = null!;
    private ComboBoxItem ModeGeneralItem = null!;
    private ComboBoxItem ModeLegalItem = null!;
    private TextBlock SearchLabel = null!;
    private TextBlock ChangeHeaderText = null!;
    private Grid DocumentHeaderGrid = null!;
    private Border DropA = null!;
    private Border DropB = null!;
    private Border DropC = null!;
    private Button ChooseAButton = null!;
    private Button ChooseBButton = null!;
    private Button ChooseCButton = null!;
    private TextBlock HeaderAText = null!;
    private TextBlock HeaderBText = null!;
    private TextBlock HeaderCText = null!;
    private RadioButton BaseA = null!;
    private RadioButton BaseB = null!;
    private RadioButton BaseC = null!;
    private Button CompareButton = null!;
    private Button CancelButton = null!;
    private Button ExcelButton = null!;
    private Button WordButton = null!;
    private Button AddCButton = null!;
    private ComboBox ModeBox = null!;
    private CheckBox CompareACBox = null!;
    private CheckBox PunctuationBox = null!;
    private TextBox SearchBox = null!;
    private TextBlock StatusText = null!;
    private ProgressBar CompareProgress = null!;
    private Grid ResultBody = null!;
    private ScrollViewer DocumentScroll = null!;
    private ItemsControl RowsRepeater = null!;

    public MainWindow()
    {
        InitializeComponent();
        RegisterDropZone(DropA, 0, "A");
        RegisterDropZone(DropB, 1, "B");
        RegisterDropZone(DropC, 2, "C");
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            ApplySearch();
        };
        Opened += async (_, _) => await WarmEngineAsync();
        Closed += (_, _) => _ = _engine.DisposeAsync();
        ApplyLanguage();
        UpdateBaseRadios();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        HelpMenuItem = Require<MenuItem>("HelpMenuItem");
        QuickGuideMenuItem = Require<MenuItem>("QuickGuideMenuItem");
        LanguageMenuItem = Require<MenuItem>("LanguageMenuItem");
        KoreanLanguageMenuItem = Require<MenuItem>("KoreanLanguageMenuItem");
        EnglishLanguageMenuItem = Require<MenuItem>("EnglishLanguageMenuItem");
        AppTitleText = Require<TextBlock>("AppTitleText");
        QuickCompareModeButton = Require<Button>("QuickCompareModeButton");
        VersionHistoryModeButton = Require<Button>("VersionHistoryModeButton");
        QuickCompareWorkspace = Require<Grid>("QuickCompareWorkspace");
        VersionHistoryHost = Require<ContentControl>("VersionHistoryHost");
        VersionHistoryHost.Content = new VersionHistoryControl();
        ModeLabel = Require<TextBlock>("ModeLabel");
        ModeAutoItem = Require<ComboBoxItem>("ModeAutoItem");
        ModeGeneralItem = Require<ComboBoxItem>("ModeGeneralItem");
        ModeLegalItem = Require<ComboBoxItem>("ModeLegalItem");
        SearchLabel = Require<TextBlock>("SearchLabel");
        ChangeHeaderText = Require<TextBlock>("ChangeHeaderText");
        DocumentHeaderGrid = Require<Grid>("DocumentHeaderGrid");
        DropA = Require<Border>("DropA");
        DropB = Require<Border>("DropB");
        DropC = Require<Border>("DropC");
        ChooseAButton = Require<Button>("ChooseAButton");
        ChooseBButton = Require<Button>("ChooseBButton");
        ChooseCButton = Require<Button>("ChooseCButton");
        HeaderAText = Require<TextBlock>("HeaderAText");
        HeaderBText = Require<TextBlock>("HeaderBText");
        HeaderCText = Require<TextBlock>("HeaderCText");
        BaseA = Require<RadioButton>("BaseA");
        BaseB = Require<RadioButton>("BaseB");
        BaseC = Require<RadioButton>("BaseC");
        CompareButton = Require<Button>("CompareButton");
        CancelButton = Require<Button>("CancelButton");
        ExcelButton = Require<Button>("ExcelButton");
        WordButton = Require<Button>("WordButton");
        AddCButton = Require<Button>("AddCButton");
        ModeBox = Require<ComboBox>("ModeBox");
        CompareACBox = Require<CheckBox>("CompareACBox");
        PunctuationBox = Require<CheckBox>("PunctuationBox");
        SearchBox = Require<TextBox>("SearchBox");
        StatusText = Require<TextBlock>("StatusText");
        CompareProgress = Require<ProgressBar>("CompareProgress");
        ResultBody = Require<Grid>("ResultBody");
        DocumentScroll = Require<ScrollViewer>("DocumentScroll");
        RowsRepeater = Require<ItemsControl>("RowsRepeater");
    }

    private T Require<T>(string name) where T : Control =>
        this.FindControl<T>(name) ?? throw new InvalidOperationException($"XAML control '{name}' was not found.");

    private string L(string korean, string english) => UiLocalization.T(_language, korean, english);

    private async void QuickGuide_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new HelpDialog(_language);
        await dialog.ShowDialog(this);
    }

    private void KoreanLanguage_Click(object? sender, RoutedEventArgs e) => SetLanguage(UiLanguage.Korean);
    private void EnglishLanguage_Click(object? sender, RoutedEventArgs e) => SetLanguage(UiLanguage.English);

    private void SetLanguage(UiLanguage language)
    {
        if (_language == language) return;
        _language = language;
        ApplyLanguage();
        if (_result is not null)
            RenderResult(_result);
        StatusText.Text = L("표시 언어를 한국어로 변경했습니다.", "Display language changed to English.");
    }

    private void ApplyLanguage()
    {
        Title = L("문서 비교기 V5.21.15", "Document Compare V5.21.15");
        AppTitleText.Text = L("문서 비교기", "Document Compare");
        QuickCompareModeButton.Content = L("빠른 비교", "Quick compare");
        VersionHistoryModeButton.Content = L("버전 관리", "Version history");
        CompareButton.Content = L("비교 시작", "Compare");
        CancelButton.Content = L("취소", "Cancel");
        ExcelButton.Content = L("Excel 내보내기", "Export Excel");
        WordButton.Content = L("Word 변경추적", "Word Track Changes");
        ModeLabel.Text = L("비교 방식", "Mode");
        ModeAutoItem.Content = L("자동", "Auto");
        ModeGeneralItem.Content = L("일반 문서", "General document");
        ModeLegalItem.Content = L("법률·규정", "Legal / policy");
        CompareACBox.Content = L("A↔C 추가 비교", "Also compare A↔C");
        PunctuationBox.Content = L("특수문자 포함", "Include punctuation");
        SearchLabel.Text = L("검색", "Search");
        SearchBox.PlaceholderText = L("본문/변경사항 검색", "Search text / changes");
        BaseA.Content = BaseB.Content = BaseC.Content = L("기준", "Base");
        ChangeHeaderText.Text = L("변경사항", "Changes");
        HelpMenuItem.Header = L("도움말", "Help");
        QuickGuideMenuItem.Header = L("간단 사용설명서", "Quick Guide");
        LanguageMenuItem.Header = L("언어", "Language");
        KoreanLanguageMenuItem.Header = (_language == UiLanguage.Korean ? "✓ " : "") + "한국어 (KR)";
        EnglishLanguageMenuItem.Header = (_language == UiLanguage.English ? "✓ " : "") + "English (EN)";
        UpdateHeaderLabels();
    }

    private static string CompactError(Exception ex)
    {
        var text = (ex.Message ?? ex.GetType().Name).Replace("\r", " ").Replace("\n", " ");
        while (text.Contains("  ")) text = text.Replace("  ", " ");
        return text.Length <= 280 ? text : text[..277] + "...";
    }

    private async Task WarmEngineAsync()
    {
        try
        {
            StatusText.Text = L("비교 엔진 준비 중...", "Preparing comparison engine...");
            await _engine.PingAsync();
            StatusText.Text = L("준비됨 · A/B 문서를 선택하세요. 필요하면 C 문서를 추가할 수 있습니다.", "Ready · Choose documents A/B. Add document C if needed.");
        }
        catch (Exception ex)
        {
            StatusText.Text = L("엔진 준비 필요: ", "Engine setup required: ") + CompactError(ex);
        }
    }

    private void QuickCompareMode_Click(object? sender, RoutedEventArgs e) => SetWorkspaceMode(versionHistory: false);

    private void VersionHistoryMode_Click(object? sender, RoutedEventArgs e) => SetWorkspaceMode(versionHistory: true);

    private void SetWorkspaceMode(bool versionHistory)
    {
        QuickCompareWorkspace.IsVisible = !versionHistory;
        VersionHistoryHost.IsVisible = versionHistory;
        if (versionHistory)
        {
            VersionHistoryModeButton.Background = new SolidColorBrush(Color.Parse("#2563EB"));
            VersionHistoryModeButton.Foreground = Brushes.White;
            VersionHistoryModeButton.BorderBrush = new SolidColorBrush(Color.Parse("#1D4ED8"));
            QuickCompareModeButton.Background = Brushes.White;
            QuickCompareModeButton.Foreground = new SolidColorBrush(Color.Parse("#334155"));
            QuickCompareModeButton.BorderBrush = new SolidColorBrush(Color.Parse("#CBD5E1"));
            StatusText.Text = L("버전 관리 · 전/후 문서를 순서대로 선택하거나 지정된 문서를 다시 눌러 해제하세요.", "Version history · Select Before/After in order, or click an assigned file again to clear it.");
        }
        else
        {
            QuickCompareModeButton.Background = new SolidColorBrush(Color.Parse("#2563EB"));
            QuickCompareModeButton.Foreground = Brushes.White;
            QuickCompareModeButton.BorderBrush = new SolidColorBrush(Color.Parse("#1D4ED8"));
            VersionHistoryModeButton.Background = Brushes.White;
            VersionHistoryModeButton.Foreground = new SolidColorBrush(Color.Parse("#334155"));
            VersionHistoryModeButton.BorderBrush = new SolidColorBrush(Color.Parse("#CBD5E1"));
            if (_result is null)
                StatusText.Text = L("준비됨 · A/B 문서를 선택하세요. 필요하면 C 문서를 추가할 수 있습니다.", "Ready · Choose documents A/B. Add document C if needed.");
        }
    }

    private async Task ChooseAsync(int docIndex)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = L($"문서 {(char)('A' + docIndex)} 선택", $"Select document {(char)('A' + docIndex)}"),
            FileTypeFilter = new[]
            {
                new FilePickerFileType(L("지원 문서", "Supported documents")) { Patterns = new[] { "*.docx", "*.txt", "*.pdf" } }
            }
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path)
            SetDocumentPath(docIndex, path, L($"문서 {(char)('A' + docIndex)} 선택 완료", $"Document {(char)('A' + docIndex)} selected"));
    }

    private async void ChooseA_Click(object? sender, RoutedEventArgs e) => await ChooseAsync(0);
    private async void ChooseB_Click(object? sender, RoutedEventArgs e) => await ChooseAsync(1);
    private async void ChooseC_Click(object? sender, RoutedEventArgs e) => await ChooseAsync(2);
    private async void AddC_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_selectedPaths[2]))
        {
            InvalidateComparisonResult();
            _selectedPaths[2] = null;
            if (BaseC.IsChecked == true) BaseA.IsChecked = true;
            UpdateHeaderLabels();
            UpdateBaseRadios();
            StatusText.Text = L("문서 C를 제거했습니다. A/B 비교로 전환했습니다.", "Document C removed. Switched to A/B comparison.");
            return;
        }
        await ChooseAsync(2);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Formats.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void RegisterDropZone(Border zone, int docIndex, string label)
    {
        DragDrop.AddDragOverHandler(zone, OnDragOver);
        DragDrop.AddDropHandler(zone, (_, e) => DropInto(docIndex, label, e));
    }

    private void DropInto(int docIndex, string label, DragEventArgs e)
    {
        var path = e.DataTransfer.TryGetFiles()?
            .Select(x => x.TryGetLocalPath())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .FirstOrDefault(IsSupported);
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText.Text = L("DOCX, TXT 또는 PDF 파일만 사용할 수 있습니다.", "Only DOCX, TXT or PDF files are supported.");
            return;
        }
        SetDocumentPath(docIndex, path, L($"문서 {label} 배치 완료", $"Document {label} loaded"));
    }

    private void InvalidateComparisonResult()
    {
        _result = null;
        _lastPaths = Array.Empty<string>();
        RowsRepeater.ItemsSource = null;
        _searchIndex.Clear();
        ResultBody.IsVisible = false;
        ExcelButton.IsEnabled = false;
        WordButton.IsEnabled = false;
    }

    private void SetDocumentPath(int docIndex, string path, string statusPrefix)
    {
        if (!IsSupported(path))
        {
            StatusText.Text = L("DOCX, TXT 또는 PDF 파일만 사용할 수 있습니다.", "Only DOCX, TXT or PDF files are supported.");
            return;
        }
        if (!string.Equals(_selectedPaths[docIndex], path, StringComparison.OrdinalIgnoreCase))
            InvalidateComparisonResult();
        _selectedPaths[docIndex] = path;
        UpdateHeaderLabels();
        UpdateBaseRadios();
        var count = SelectedDocumentCount();
        StatusText.Text = count >= 2 && !string.IsNullOrWhiteSpace(_selectedPaths[0]) && !string.IsNullOrWhiteSpace(_selectedPaths[1])
            ? L($"{statusPrefix} · 비교 준비됨 ({count}개)", $"{statusPrefix} · Ready to compare ({count} documents)")
            : L($"{statusPrefix} · 문서 A와 B를 채워주세요.", $"{statusPrefix} · Please load documents A and B.");
    }

    private void UpdateHeaderLabels()
    {
        HeaderAText.Text = HeaderLabel(0, false);
        HeaderBText.Text = HeaderLabel(1, false);
        HeaderCText.Text = HeaderLabel(2, true);
        AddCButton.Content = string.IsNullOrWhiteSpace(_selectedPaths[2])
            ? L("+ C 문서 추가", "+ Add document C")
            : L("C 문서 제거", "Remove document C");
        ToolTip.SetTip(ChooseAButton, _selectedPaths[0] ?? L("문서 A: 클릭해서 파일 선택 / 이 칸에 파일 드롭", "Document A: click to choose a file / drop a file here"));
        ToolTip.SetTip(ChooseBButton, _selectedPaths[1] ?? L("문서 B: 클릭해서 파일 선택 / 이 칸에 파일 드롭", "Document B: click to choose a file / drop a file here"));
        ToolTip.SetTip(ChooseCButton, _selectedPaths[2] ?? L("문서 C(선택): 클릭해서 파일 선택 / 이 칸에 파일 드롭", "Document C (optional): click to choose a file / drop a file here"));
    }

    private string HeaderLabel(int index, bool optional)
    {
        var path = _selectedPaths[index];
        var letter = (char)('A' + index);
        if (!string.IsNullOrWhiteSpace(path))
            return $"{letter} · {Path.GetFileName(path)}";
        return optional
            ? L($"{letter} · 추가 (선택)", $"{letter} · Add (optional)")
            : L($"{letter} · 파일 선택 또는 드롭", $"{letter} · Choose or drop a file");
    }

    private static bool IsSupported(string path) =>
        string.Equals(Path.GetExtension(path), ".docx", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    private int SelectedDocumentCount() => _selectedPaths.Count(x => !string.IsNullOrWhiteSpace(x));

    private void UpdateBaseRadios()
    {
        BaseA.IsEnabled = !string.IsNullOrWhiteSpace(_selectedPaths[0]);
        BaseB.IsEnabled = !string.IsNullOrWhiteSpace(_selectedPaths[1]);
        BaseC.IsEnabled = !string.IsNullOrWhiteSpace(_selectedPaths[2]);
        var hasC = BaseC.IsEnabled;
        BaseC.IsVisible = hasC;
        DropC.IsVisible = hasC;
        AddCButton.IsVisible = true;
        UpdateDocumentColumnLayout(hasC ? 3 : 2);
        CompareACBox.IsEnabled = BaseA.IsEnabled && BaseB.IsEnabled && hasC;
        CompareACBox.IsVisible = hasC;
        if (!CompareACBox.IsEnabled) CompareACBox.IsChecked = false;

        var selectedIsValid = BaseA.IsChecked == true && BaseA.IsEnabled ||
                              BaseB.IsChecked == true && BaseB.IsEnabled ||
                              BaseC.IsChecked == true && BaseC.IsEnabled;
        if (!selectedIsValid)
        {
            if (BaseA.IsEnabled) BaseA.IsChecked = true;
            else if (BaseB.IsEnabled) BaseB.IsChecked = true;
            else if (BaseC.IsEnabled) BaseC.IsChecked = true;
        }
    }

    private void UpdateDocumentColumnLayout(int activeDocumentCount)
    {
        if (DocumentHeaderGrid.ColumnDefinitions.Count < 3) return;
        DocumentHeaderGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        DocumentHeaderGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        DocumentHeaderGrid.ColumnDefinitions[2].Width = activeDocumentCount >= 3
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0, GridUnitType.Pixel);
    }

    private string[] CurrentPaths()
    {
        // Slot identity is intentional: A and B are mandatory; C is optional.  Do not
        // collapse a lone C into B by filtering nulls because marker/document indices
        // must keep matching the visible A/B/C columns.
        if (string.IsNullOrWhiteSpace(_selectedPaths[0]) || string.IsNullOrWhiteSpace(_selectedPaths[1]))
            return Array.Empty<string>();
        var paths = new List<string> { _selectedPaths[0]!, _selectedPaths[1]! };
        if (!string.IsNullOrWhiteSpace(_selectedPaths[2])) paths.Add(_selectedPaths[2]!);
        return paths.ToArray();
    }

    private int CurrentBaseIndex(int count)
    {
        if (BaseB.IsChecked == true) return Math.Min(1, count - 1);
        if (BaseC.IsChecked == true && count > 2) return 2;
        return 0;
    }

    private string CurrentMode() => ModeBox.SelectedIndex switch
    {
        1 => "general",
        2 => "legal",
        _ => "auto"
    };

    private async void Compare_Click(object? sender, RoutedEventArgs e)
    {
        var paths = CurrentPaths();
        if (paths.Length is < 2 or > 3)
        {
            StatusText.Text = L("문서 A와 B를 선택하세요. 문서 C는 선택사항입니다.", "Select documents A and B. Document C is optional.");
            return;
        }
        var baseIndex = CurrentBaseIndex(paths.Length);
        var mode = CurrentMode();
        var includeAc = paths.Length == 3 && CompareACBox.IsChecked == true;
        var includePunctuation = PunctuationBox.IsChecked != false;
        InvalidateComparisonResult();
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        var operationCts = _operationCts;
        var operationToken = operationCts.Token;
        var progressSession = new ComparisonProgressSession();
        SetBusy(true, L("비교 중... 0%", "Comparing... 0%"));
        CompareProgress.Value = 0;
        CompareProgress.IsVisible = true;
        var progress = new Progress<int>(value =>
        {
            // Progress<T> posts callbacks back to the UI synchronization context. The engine can
            // finish before the final queued callback runs, so a stale "Comparing... 100%" update
            // must not overwrite the terminal Complete/Canceled/Failed status.
            if (!progressSession.TryAccept(value) ||
                !ReferenceEquals(_operationCts, operationCts) ||
                operationToken.IsCancellationRequested)
                return;
            CompareProgress.Value = value;
            StatusText.Text = L($"비교 중... {value}%", $"Comparing... {value}%");
        });
        try
        {
            _result = await _engine.CompareWithPdfReviewAsync(
                paths, baseIndex, mode, includeAc, includePunctuation, operationToken, progress,
                ReviewPdfPageAsync);
            progressSession.Close();
            _lastPaths = paths;
            _lastBaseIndex = baseIndex;
            _lastMode = mode;
            _lastIncludeAc = includeAc;
            _lastIncludePunctuation = includePunctuation;
            RenderResult(_result);
            CompareProgress.Value = 100;
            StatusText.Text = L("비교 완료", "Comparison complete");
            ExcelButton.IsEnabled = true;
            WordButton.IsEnabled = true;
            await CompletionDialog.ShowAsync(this, _language,
                "비교가 완료되었습니다.", "Comparison has been completed.");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L("비교가 취소되었습니다.", "Comparison canceled.");
        }
        catch (Exception ex)
        {
            StatusText.Text = L("비교 실패: ", "Comparison failed: ") + CompactError(ex);
        }
        finally
        {
            progressSession.Close();
            SetBusy(false);
            CompareProgress.IsVisible = false;
        }
    }

    private Task<string?> ReviewPdfPageAsync(PdfOcrReviewPage page, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(await PdfOcrReviewDialog.ShowAsync(this, page, _language, token));
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        return completion.Task;
    }

    private void RenderResult(ComparisonResultVm result)
    {
        ResultBody.IsVisible = true;
        var activeDocumentCount = Math.Clamp(result.Names.Count, 2, 3);
        UpdateDocumentColumnLayout(activeDocumentCount);
        RowsRepeater.ItemTemplate = new FuncDataTemplate<ComparisonRowVm>(
            (row, _) =>
            {
                if (row is null) return new Border();
                return new CombinedComparisonRowControl(row, activeDocumentCount, activeDocumentCount, _language);
            }, true);
        RebuildSearchIndex(result);
        ApplySearch();
        DocumentScroll.Offset = Vector.Zero;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        CompareButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        ExcelButton.IsEnabled = !busy && _result is not null;
        WordButton.IsEnabled = !busy && _result is not null;
        ChooseAButton.IsEnabled = !busy;
        ChooseBButton.IsEnabled = !busy;
        ChooseCButton.IsEnabled = !busy;
        AddCButton.IsEnabled = !busy;
        if (!string.IsNullOrWhiteSpace(message)) StatusText.Text = message;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        _operationCts?.Cancel();
        _exportCts?.Cancel();
        _engine.AbortCurrentOperation();
        StatusText.Text = L("취소 중...", "Canceling...");
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private static string CompactSearchText(string value) =>
        string.Concat(value.Where(ch => !char.IsWhiteSpace(ch)));

    private void RebuildSearchIndex(ComparisonResultVm result)
    {
        _searchIndex.Clear();
        foreach (var row in result.Rows)
        {
            var source = string.Join("\n",
                row.Members.Where(x => x is not null).Select(x => x!.Text)
                    .Concat(row.DisplayMessages));
            var normal = NativeComparisonEngine.Normalize(source);
            _searchIndex[row.Id] = (normal, CompactSearchText(normal));
        }
    }

    private void ApplySearch()
    {
        if (_result is null) return;
        var query = NativeComparisonEngine.Normalize(SearchBox.Text ?? string.Empty);
        IEnumerable<ComparisonRowVm> filtered = _result.Rows;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var compact = CompactSearchText(query);
            filtered = filtered.Where(r => _searchIndex.TryGetValue(r.Id, out var text) &&
                (text.Normal.Contains(query, StringComparison.Ordinal) ||
                 (compact.Length > 0 && text.Compact.Contains(compact, StringComparison.Ordinal))));
        }
        var rows = filtered.ToList();
        RowsRepeater.ItemsSource = rows;
    }

    private async void Excel_Click(object? sender, RoutedEventArgs e)
    {
        if (_result is null || _lastPaths.Length < 2) return;
        var save = await PickSavePathAsync(L("Excel 비교 결과 저장", "Save Excel comparison"), L("문서비교.xlsx", "DocumentComparison.xlsx"), L("Excel 파일", "Excel file"), "*.xlsx");
        if (save is null) return;
        _exportCts?.Cancel();
        _exportCts?.Dispose();
        var exportCts = new CancellationTokenSource();
        _exportCts = exportCts;
        SetBusy(true, L("Excel 생성 중...", "Creating Excel file..."));
        try
        {
            await _engine.ExportExcelAsync(_result, save, exportCts.Token);
            StatusText.Text = L("Excel 저장 완료: ", "Excel saved: ") + save;
            await CompletionDialog.ShowAsync(this, _language,
                "Excel 파일 생성이 완료되었습니다.", "The Excel file has been created.");
        }
        catch (OperationCanceledException) { StatusText.Text = L("Excel 저장이 취소되었습니다.", "Excel export canceled."); }
        catch (Exception ex) { StatusText.Text = L("Excel 저장 실패: ", "Excel save failed: ") + CompactError(ex); }
        finally
        {
            if (ReferenceEquals(_exportCts, exportCts)) _exportCts = null;
            exportCts.Dispose();
            SetBusy(false);
        }
    }

    private async void Word_Click(object? sender, RoutedEventArgs e)
    {
        if (_result is null || _lastPaths.Length < 2) return;
        var pair = _lastPaths.Length == 2
            ? DefaultWordPair()
            : await WordPairDialog.ShowAsync(this, _result.Names, _lastBaseIndex, _language);
        if (pair is null) return;
        var original = _lastPaths[pair.Value.Original];
        var revised = _lastPaths[pair.Value.Revised];
        var defaultName = $"{Path.GetFileNameWithoutExtension(original)}_to_{Path.GetFileNameWithoutExtension(revised)}_Tracked.docx";
        var save = await PickSavePathAsync(L("Word 변경추적 문서 저장", "Save Word tracked-changes document"), defaultName, L("Word 문서", "Word document"), "*.docx");
        if (save is null) return;
        _exportCts?.Cancel();
        _exportCts?.Dispose();
        var exportCts = new CancellationTokenSource();
        _exportCts = exportCts;
        SetBusy(true, L("Word 변경추적 문서 생성 중...", "Creating Word tracked-changes document..."));
        try
        {
            await _engine.ExportWordAsync(
                original, revised, save, Path.GetFileNameWithoutExtension(revised),
                _lastIncludePunctuation, exportCts.Token,
                _result, pair.Value.Original, pair.Value.Revised);
            StatusText.Text = L($"Word 저장 완료 · 변경 전 {Path.GetFileName(original)} → 최종 {Path.GetFileName(revised)}", $"Word saved · Original {Path.GetFileName(original)} → Revised {Path.GetFileName(revised)}");
            await CompletionDialog.ShowAsync(this, _language,
                "Word 파일 생성이 완료되었습니다.", "The Word file has been created.");
        }
        catch (OperationCanceledException) { StatusText.Text = L("Word 저장이 취소되었습니다.", "Word export canceled."); }
        catch (Exception ex) { StatusText.Text = L("Word 저장 실패: ", "Word save failed: ") + CompactError(ex); }
        finally
        {
            if (ReferenceEquals(_exportCts, exportCts)) _exportCts = null;
            exportCts.Dispose();
            SetBusy(false);
        }
    }

    private (int Original, int Revised)? DefaultWordPair()
    {
        if (_lastPaths.Length != 2) return null;
        // The selected comparison base is the final/revised document. Word Track Changes must
        // therefore clone that document and reconstruct the non-base document as the old state.
        // The previous direction did the exact opposite, which made the exported DOCX inherit
        // the pre-change table/layout styling even though the UI base was the changed document.
        return _lastBaseIndex == 0 ? (1, 0) : (0, 1);
    }

    private async Task<string?> PickSavePathAsync(string title, string suggestedName, string typeName, string pattern)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return null;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = new[] { new FilePickerFileType(typeName) { Patterns = new[] { pattern } } }
        });
        return file?.TryGetLocalPath();
    }
}
