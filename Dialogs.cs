using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
namespace MyMuse;

public partial class MainWindow
{
    Window Dialog(string title, StackPanel content, double width = 610) => new()
    {
        Owner = this,
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        MaxHeight = SystemParameters.WorkArea.Height * .92,
        FontFamily = FontFamily,
        FontSize = 14,
        Resources = Resources,
        Foreground = Foreground,
        Background = Background
    };
    Button Btn(string label, Action click, bool primary = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource(primary ? "Primary" : typeof(Button)) };
        b.Click += (_, _) => click(); return b;
    }
    static TextBlock Label(string t) => new() { Text = t, Margin = new Thickness(6, 10, 6, 10), TextWrapping = TextWrapping.Wrap };
    async void Settings(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        var win = Dialog("모델 및 설정", panel);
        var folder = new TextBox { Text = options.Folder, Padding = new Thickness(6), Margin = new Thickness(4) };
        var size = new ComboBox { ItemsSource = new[] { 8192, 16384, 32768 }, SelectedItem = options.Context, Margin = new Thickness(4), Padding = new Thickness(6) };
        var vision = new CheckBox { Content = "이미지 입력 사용   (+1.66 GB, 이미지 인코더는 CPU 사용)", IsChecked = options.Vision || sender == EnableVision };
        var auto = new CheckBox { Content = "다음 실행부터 모델 자동 시작", IsChecked = options.Auto };
        var cpu = new CheckBox { Content = "CPU 전용 추론 (느림)", IsChecked = options.Cpu };
        bool download = false;
        panel.Children.Add(Label("모델 저장 폴더    /    Muse Glimmer 1.5 INT4"));
        panel.Children.Add(folder);
        panel.Children.Add(Btn("폴더 선택", () => { var d = new OpenFolderDialog(); if (d.ShowDialog() == true) folder.Text = d.FolderName; }));
        panel.Children.Add(Label("문맥 길이 (토큰)")); panel.Children.Add(size);
        var semantic = new CheckBox { Content = "다국어 E5 의미 검색 (+488 MB, CPU)", IsChecked = options.Semantic };
        panel.Children.Add(vision);
        panel.Children.Add(Label("켜면 모델이 사진과 화면을 직접 봅니다. 끄면 Windows가 자동으로 읽은 글자만 전달합니다."));
        panel.Children.Add(semantic); panel.Children.Add(cpu); panel.Children.Add(auto);
        panel.Children.Add(Label("공식 모델과 CUDA 엔진 ZIP을 같은 폴더에 두면 인터넷 없이 시작합니다. 다운로드는 Hugging Face와 GitHub에서 진행합니다. 여유 공간 25 GB 이상 권장.\n" + string.Join("\n", Assets.Hashes.Keys)));
        panel.Children.Add(Label("시작에 성공하면 설정이 저장됩니다."));
        void Accept(bool fetch)
        {
            if (!Path.IsPathFullyQualified(folder.Text)) { MessageBox.Show("전체 경로를 선택하세요."); return; }
            download = fetch; win.DialogResult = true;
        }
        panel.Children.Add(Btn("로컬 파일 검증 및 시작", () => Accept(false)));
        panel.Children.Add(Btn("누락 파일 다운로드 및 시작", () => Accept(true), true));
        if (win.ShowDialog() != true) return;
        var next = new Options(folder.Text, (int)size.SelectedItem, vision.IsChecked == true, auto.IsChecked == true, cpu.IsChecked == true);
        await Load(download, next with { Semantic = semantic.IsChecked == true });
    }
    async void OpenEvidence(object sender, RoutedEventArgs e)
    {
        if (references is not Evidence evidence) return;
        await Run(async ct =>
        {
            try { await Task.Run(() => evidence.EnsureCurrent(ct), ct); }
            catch (IOException) { EndResult(); references = null; ViewSources.Visibility = Visibility.Collapsed; throw; }
            var view = new StackPanel { Margin = new Thickness(20) };
            var items = evidence.Sources.Select((p, i) => new
            {
                Number = i + 1,
                Source = p,
                Title = $"[{i + 1}] {(evidence.Cited.Contains(i + 1) ? "답변 인용" : "검색 자료")}   ·   {p.FileName}   /   {p.Location}"
            }).ToList();
            var list = new ListBox { ItemsSource = items, DisplayMemberPath = "Title", Height = 200 };
            var path = Label("");
            var excerpt = new TextBox { TextWrapping = TextWrapping.Wrap, IsReadOnly = true, Padding = new Thickness(8), Height = 220, FontFamily = new FontFamily("Consolas, Malgun Gothic"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex < 0) return;
                var p = items[list.SelectedIndex].Source;
                path.Text = evidence.PathFor(p);
                excerpt.Text = p.Text;
                excerpt.ScrollToHome();
            };
            list.SelectedIndex = evidence.Cited.Count > 0 ? evidence.Cited.Min() - 1 : 0;
            view.Children.Add(Label("인용 번호와 원문의 위치를 대조합니다. 답변의 사실 여부는 원문을 읽고 판단하세요."));
            view.Children.Add(list); view.Children.Add(path); view.Children.Add(excerpt);
            view.Children.Add(Btn("선택한 근거 복사", () => { if (excerpt.Text.Length > 0) Clipboard.SetText(excerpt.Text); }));
            var detail = Dialog("분석에 사용한 원문과 측정값", view, Math.Min(850, SystemParameters.WorkArea.Width * .92));
            view.Children.Add(Btn("작업 공간에서 열기", () =>
            {
                if (list.SelectedIndex < 0) return;
                detail.Close();
                NavigateSource(evidence, list.SelectedIndex + 1);
            }, true));
            detail.ShowDialog();

        });
    }

    void Actions(object s, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var win = Dialog("작업", panel);
        var answer = chat.Turns.LastOrDefault();
        string? draft = allowActions ? Conversation.Draft(answer) : null;
        panel.Children.Add(Label(draft != null ? "마지막 답변을 검토하세요. 코드는 실행되지 않습니다." :
            "완료된 답변과 닫힌 코드 블록만 파일에 적용할 수 있습니다."));
        if (references != null) panel.Children.Add(Btn("최근 분석 근거 확인", () => { win.Close(); OpenEvidence(s, e); }));
        panel.Children.Add(Btn("진단 정보 확인 및 내보내기", () =>
        {
            var report = $"MyMuse / llama.cpp b13563\n{Environment.OSVersion}\n{Gpu.Text}\nContext {options.Context}, Vision {options.Vision}, CPU {options.Cpu}, E5 {options.Semantic}\nReady {engine.Ready}, tokens/s {engine.Speed:F1}";
            if (!Ask(report + "\n\n이 내용을 저장할까요?")) return;
            var save = new SaveFileDialog { FileName = "MyMuse-diagnostics.txt", Filter = "Text|*.txt" };
            if (save.ShowDialog() == true) File.WriteAllText(save.FileName, report);
        }));
        if (answer != null) panel.Children.Add(Btn("답변 본문 복사", () => Clipboard.SetText(answer.content)));
        if (draft != null)
        {
            if (draft != answer?.content) panel.Children.Add(Btn("첫 코드 블록 복사", () => Clipboard.SetText(draft)));
            panel.Children.Add(Btn("파일 선택 후 변경안 검토", () => { win.Close(); Review(draft, true); }));
        }
        if (previous != null) panel.Children.Add(Btn("마지막 변경 복원", () =>
        {
            if (Ask(previous.PathName + "\n변경 전 상태로 복원할까요?")) { previous.Undo(); previous = null; win.Close(); RefreshAfterEdit(); }
        }));
        panel.Children.Add(Btn("메모장 열기", () =>
        {
            if (Ask("Windows 메모장을 실행할까요?")) Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        }));
        win.ShowDialog();
    }
}
