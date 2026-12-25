using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyMuse;

public partial class MainWindow
{
    CodeIndex? codeIndex;
    readonly List<ScreenImage> pictures = [];
    bool HasAttachments => docs.Length > 0 || codeIndex != null || pictures.Count > 0;
    const string DocumentTypes = "*.txt;*.md;*.docx;*.xlsx;*.pdf";

    string Suggested() => (codeIndex != null, pictures.Count > 0) switch
    {
        (true, true) => options.Vision ? AnalysisPlan.DebugQuestion : "인식된 문구와 코드를 대조해 원인과 확인 방법을 알려 줘.",
        (true, false) => AnalysisPlan.CodeQuestion,
        (false, true) => options.Vision ? AnalysisPlan.ScreenQuestion : "이미지에서 인식된 글자의 핵심 내용을 요약해 줘. 여러 장이면 문구 차이도 비교해 줘.",
        _ => "첨부 문서의 핵심을 요약하고 근거를 표시해 줘."
    };

    void SetHint()
    {
        bool code = codeIndex != null, image = pictures.Count > 0;
        bool textOnly = image && !options.Vision;
        WelcomeTitle.Text = (code, image) switch
        {
            (true, true) when textOnly => "코드와 인식 문구를 대조합니다",
            (false, true) when textOnly => "이미지에서 읽은 글자를 분석합니다",
            (true, true) => "코드와 화면을 함께 분석합니다",
            (true, false) => "어떤 코드를 살펴볼까요?",
            (false, true) => "이미지에서 무엇을 찾을까요?",
            _ => "무엇을 분석할까요?"
        };
        ModelSetup.Visibility = ShowIf(!engine.Ready);
        Diagnose.Content = code ? "문제 원인 찾기" : textOnly ? "문구 요약" : image ? "이미지 분석" : "문서 요약";
        AnalysisStarters.Visibility = ShowIf(HasAttachments);
        Explain.Visibility = ShowIf(code || image);
        Compare.Visibility = ShowIf(code || (image && options.Vision));
        Explain.Content = code ? "동작 설명" : "문자 추출";
        Compare.Content = code ? "수정안 제시" : pictures.Count > 1 ? "화면 비교" : "배치 분석";
        Hint.Text = textOnly ? "Windows가 자동으로 글자를 읽습니다. 사진 속 대상이나 화면 배치를 보려면 아래에서 이미지 분석을 켜세요."
            : image && !code ? "대상, 색상, 배치나 이미지 간 차이를 질문하세요. 글자가 없어도 분석할 수 있습니다."
            : code ? "아래 질문을 선택하거나 확인할 파일과 함수를 직접 입력하세요."
            : docs.Length > 0 ? "문서에 관해 질문하거나 전체 요약을 선택하세요."
            : engine.Ready ? "코드와 스크린샷을 함께 넣으면 관련 위치를 찾을 수 있습니다." : "모델 및 설정에서 로컬 파일을 준비하세요.";
    }

    void AnalyzeStarter(object sender, RoutedEventArgs e) => SetQuestion(((Button)sender).Content.ToString() switch
    {
        "동작 설명" => "진입점에서 최종 결과까지 데이터가 이동하는 경로를 파일명과 함수명, 행 번호를 들어 설명해 줘.",
        "수정안 제시" => "문제를 일으키는 조건을 짚고 원래 동작을 보존하는 최소 변경 코드와 확인 방법을 제시해 줘.",
        "문자 추출" => "화면별로 보이는 문구와 숫자를 줄 순서대로 옮기고 불확실한 부분은 따로 표시해 줘.",
        "화면 비교" => "첫 번째 화면과 나머지 화면을 순서대로 비교해 달라진 위치와 문구, 상태를 표로 정리해 줘.",
        _ => "화면의 요소 배치와 정보 계층, 가독성을 검토하고 개선할 부분을 우선순위로 정리해 줘."
    });

    void SuggestAnalysis(object sender, RoutedEventArgs e) => SetQuestion(Suggested());
    void SetQuestion(string question)
    {
        if (Input.Text.Length > 0 && !Ask("작성 중인 질문을 추천 분석 질문으로 바꿀까요?")) return;
        ShowAgent();
        Input.Text = question;
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    void Clear(object s, RoutedEventArgs e)
    {
        codeIndex = null;
        pictures.Clear();
        docs = [];
        ReviewAll.IsChecked = false;
        HighEffort.IsChecked = true;
        RenderAttachments();
    }

    void RenderAttachments()
    {
        SetHint();
        EndResult();
        StopReview();
        references = null;
        ViewSources.Visibility = Visibility.Collapsed;
        pendingQuestion = null;
        AttachmentList.Children.Clear();
        Attachments.Visibility = HasAttachments ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = ShowIf(HasAttachments);
        AnalysisModes.Visibility = Visibility.Collapsed;
        ReviewAll.Visibility = codeIndex == null ? Visibility.Collapsed : Visibility.Visible;
        EnableVision.Visibility = ShowIf(pictures.Count > 0 && !options.Vision);
        string origin = string.Join(" · ", pictures.Where(p => !string.IsNullOrWhiteSpace(p.Ocr)).Select(p => p.TextOrigin).Distinct());
        ImageMode.Text = options.Vision ? "이미지 직접 분석" + (origin.Length > 0 ? " · " + origin + " 보조" : "")
            : pictures.Any(p => string.IsNullOrWhiteSpace(p.Ocr)) ? "글자만 전달 · 일부 이미지에서 글자를 읽지 못했습니다"
            : origin + " · 글자만 전달";
        ImageMode.SetResourceReference(ForegroundProperty, options.Vision ? "Green" : "Gold");
        ImageMode.Visibility = ShowIf(pictures.Count > 0);
        if (codeIndex == null) ReviewAll.IsChecked = false;
        ModeChanged(this, null!);
        var lines = new List<string>();
        if (codeIndex != null)
        {
            var catalog = codeIndex.Selection;
            lines.Add($"코드 {catalog.Files.Length}개 · 선언 후보 {codeIndex.Symbols}개 · C# 구문 오류 {codeIndex.Errors}건");
            if (catalog.Limited) lines.Add("일부만 로드됨");
            if (catalog.EncodingFailures.Length > 0) lines.Add($"인코딩 오류 {catalog.EncodingFailures.Length}개");
            Chip("코드 탐색", InspectCode, () => { codeIndex = null; RenderAttachments(); }, string.Join("\n", catalog.Entries));
        }
        if (docs.Length > 0)
        {
            lines.Add($"문서 {docs.Length}개");
            Chip("문서 목록", () => Info(string.Join("\n", docs)), () => { docs = []; RenderAttachments(); }, string.Join("\n", docs));
        }
        if (pictures.Count > 0) lines.Add($"이미지 {pictures.Count}장");
        for (int i = 0; i < pictures.Count; i++)
        {
            int index = i;
            var image = pictures[i];
            Chip((i + 1).ToString(System.Globalization.CultureInfo.CurrentCulture), () => InspectImage(index),
                () => { pictures.RemoveAt(index); RenderAttachments(); }, $"{image.Name} · {image.Size}\n클릭하여 영역과 OCR 확인", image.Preview);
        }
        Files.ToolTip = string.Join("   /   ", lines);
        var summary = new List<string>();
        if (codeIndex != null) summary.Add($"코드 {codeIndex.Selection.Files.Length}개");
        if (pictures.Count > 0) summary.Add($"화면 {pictures.Count}장");
        if (docs.Length > 0) summary.Add($"문서 {docs.Length}개");
        Files.Text = string.Join(" · ", summary) + (codeIndex?.Selection.Limited == true ? " (일부)" : "");
        SyncExplorer();
        SyncPictures();
    }

    void Chip(string label, Action open, Action remove, string tip, BitmapSource? thumbnail = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var show = Btn(label, open);
        show.ToolTip = tip;
        show.SetResourceReference(BackgroundProperty, "Pane");
        show.FontSize = 12;
        show.Padding = new Thickness(5, 4, 5, 4);
        if (thumbnail != null)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            pair.Children.Add(new Image { Source = thumbnail, Width = 28, Height = 17, Stretch = Stretch.Uniform });
            show.Content = pair;
        }
        row.Children.Add(show);
        var close = Btn("×", remove);
        close.Margin = new Thickness(0, 4, 4, 4);
        close.Padding = new Thickness(6, 2, 6, 2);
        close.Background = Brushes.Transparent;
        close.ToolTip = label + " 첨부 해제";
        row.Children.Add(close);
        AttachmentList.Children.Add(row);
    }

    async void PickFolder(object s, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "읽기 전용으로 분석할 프로젝트 선택" };
        if (picker.ShowDialog(this) == true) await AddFiles([picker.FolderName]);
    }
    async void PickCode(object s, RoutedEventArgs e) => await Pick("소스 코드", SourceLoader.Extensions);
    async void Picture(object s, RoutedEventArgs e) => await Pick("이미지", ScreenImage.Filter);
    async void Docs(object s, RoutedEventArgs e) => await Pick("문서", DocumentTypes);
    async Task Pick(string title, string pattern)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = title + "|" + pattern };
        if (dialog.ShowDialog(this) == true) await AddFiles(dialog.FileNames);
    }

    void DragFiles(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = cancel == null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    async void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        if (cancel == null) await AddFiles(files);
    }
    async void PasteImage(object sender, KeyEventArgs e)
    {
        if (cancel != null || e.Key != System.Windows.Input.Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                e.Handled = true;
                await AddFiles(Clipboard.GetFileDropList().Cast<string>().ToArray());
            }
            else if (Clipboard.ContainsImage())
            {
                e.Handled = true;
                if (pictures.Count >= ScreenImage.MaxCount) { Info("이미지는 최대 4장까지 첨부할 수 있습니다."); return; }
                var input = Clipboard.GetImage() ?? throw new IOException("붙여넣을 수 없는 이미지입니다.");
                BitmapSource frozen = ScreenImage.Snapshot(input);
                await Run(async ct =>
                {
                    State("붙여넣은 화면 문자 인식 중");
                    var image = await Task.Run(() => ScreenImage.Create($"클립보드 {pictures.Count + 1}", frozen, ScreenImage.Full(frozen), ct), ct);
                    pictureIndex = pictures.Count;
                    hidePreview = false;
                    pictures.Add(image);
                    RenderAttachments();
                    State("화면을 첨부했습니다. 미리보기에서 영역을 선택할 수 있습니다.");
                });
            }
        }
        catch (Exception ex) { Info(ex.Message); }
    }

    internal Task AddFiles(string[] paths, bool refresh = false) => Run(async ct =>
    {
        var files = new List<string>();
        var images = new List<string>();
        var documents = new List<string>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(path)) files.Add(path);
            else if (ScreenImage.Supports(path)) images.Add(path);
            else if (DocumentTypes.Split(';').Any(type => path.EndsWith(type[1..], StringComparison.OrdinalIgnoreCase))) documents.Add(path);
            else if (SourceLoader.Supported(path)) files.Add(path);
            else throw new IOException("지원하지 않는 형식입니다. " + Path.GetFileName(path));
        }
        if (images.Count + pictures.Count > ScreenImage.MaxCount) throw new IOException("이미지는 최대 4장까지 첨부할 수 있습니다.");
        var nextDocs = docs.Concat(documents).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (nextDocs.Length > 100) throw new IOException("문서는 최대 100개까지 첨부할 수 있습니다.");
        var nextCode = codeIndex;
        if (files.Count > 0)
        {
            State("프로젝트 읽는 중 · 파일, 선언, 참조 및 구문 검사");
            var entries = refresh ? files.ToArray() : (codeIndex?.Selection.Entries ?? []).Concat(files).ToArray();
            nextCode = await Task.Run(() => new CodeIndex(SourceLoader.Load(entries, ct), ct), ct);
        }
        var additions = new List<ScreenImage>();
        foreach (var path in images)
        {
            State($"이미지 {additions.Count + 1}/{images.Count} · 문자 인식 중");
            additions.Add(await Task.Run(() =>
            {
                var source = ScreenImage.Read(path);
                return ScreenImage.Create(Path.GetFileName(path), source, ScreenImage.Full(source), ct);
            }, ct));
        }
        ct.ThrowIfCancellationRequested();
        if (additions.Count > 0) { pictureIndex = pictures.Count; hidePreview = false; }
        docs = nextDocs;
        codeIndex = nextCode;
        pictures.AddRange(additions);
        RenderAttachments();
        State(codeIndex?.Selection.EncodingFailures.Length > 0 ? $"인코딩 오류 {codeIndex.Selection.EncodingFailures.Length}개 · 코드 탐색에서 제외된 파일을 확인하세요." :
            codeIndex?.Selection.Limited == true ? "일부만 불러왔습니다. 더 작은 폴더를 선택하세요." :
            "첨부 완료 · 자료를 눌러 확인하거나 바로 전송하세요.");
    });
}
