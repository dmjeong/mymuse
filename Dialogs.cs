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
        var vision = new CheckBox { Content = "이미지 입력 사용   (+1.66 GB, 이미지 인코더는 CPU 사용)", IsChecked = options.Vision };
        var auto = new CheckBox { Content = "다음 실행부터 모델 자동 시작", IsChecked = options.Auto };
        var cpu = new CheckBox { Content = "CPU 전용 추론 (느림)", IsChecked = options.Cpu };
        bool download = false;
        panel.Children.Add(Label("모델 저장 폴더    /    Muse Glimmer 1.5 INT4"));
        panel.Children.Add(folder);
        panel.Children.Add(Btn("폴더 선택", () => { var d = new OpenFolderDialog(); if (d.ShowDialog() == true) folder.Text = d.FolderName; }));
        panel.Children.Add(Label("문맥 길이 (토큰)")); panel.Children.Add(size);
        var semantic = new CheckBox { Content = "다국어 E5 의미 검색 (+488 MB, CPU)", IsChecked = options.Semantic };
        panel.Children.Add(vision); panel.Children.Add(semantic); panel.Children.Add(cpu); panel.Children.Add(auto);
        panel.Children.Add(Label("공식 모델과 CUDA 엔진 ZIP을 같은 폴더에 두면 인터넷 없이 시작합니다. 다운로드는 Hugging Face와 GitHub에서 진행합니다. 여유 공간 25 GB 이상 권장.\n" + string.Join("\n", Assets.Hashes.Keys)));
        void Accept(bool fetch)
        {
            if (!Path.IsPathFullyQualified(folder.Text)) { MessageBox.Show("전체 경로를 선택하세요."); return; }
            download = fetch; win.DialogResult = true;
        }
        panel.Children.Add(Btn("설정 저장", () => Accept(false)));
        panel.Children.Add(Btn("저장 후 누락 파일 다운로드 및 시작", () => Accept(true), true));
        if (win.ShowDialog() != true) return;
        var next = new Options(folder.Text, (int)size.SelectedItem, vision.IsChecked == true, auto.IsChecked == true, cpu.IsChecked == true);
        Stop(); Clear(sender, e); options = next with { Semantic = semantic.IsChecked == true };
        File.WriteAllText(Config, JsonSerializer.Serialize(options));
        if (download) await Load(true);
    }
    void Actions(object s, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var win = Dialog("작업", panel);
        string answer = chat.Turns.LastOrDefault()?.content ?? "";
        var match = System.Text.RegularExpressions.Regex.Match(answer, @"~~~[^\n]*\n([\s\S]*?)~~~".Replace("~~~", new string((char)96, 3)));
        string draft = match.Success ? match.Groups[1].Value : answer;
        panel.Children.Add(Label("마지막 답변을 복사하거나 파일에 적용할 내용을 검토하세요. 코드는 실행되지 않습니다."));
        if (references.Count > 0) panel.Children.Add(Btn("최근 검색 근거 원문 보기", () =>
        {
            var view = new StackPanel { Margin = new Thickness(20) };
            foreach (var p in references)
            {
                view.Children.Add(Label(p.FileName + "   /   " + p.Location));
                view.Children.Add(new TextBox { Text = p.Text, TextWrapping = TextWrapping.Wrap, IsReadOnly = true, Padding = new Thickness(8) });
            }
            Dialog("선택한 자료에서 추출한 원문", view).ShowDialog();
        }));
        panel.Children.Add(Btn("진단 정보 확인 및 내보내기", () =>
        {
            var report = $"MyMuse / llama.cpp b13563\n{Environment.OSVersion}\n{Gpu.Text}\nContext {options.Context}, Vision {options.Vision}, CPU {options.Cpu}, E5 {options.Semantic}\nReady {engine.Ready}, tokens/s {engine.Speed:F1}";
            if (!Ask(report + "\n\n이 내용을 저장할까요?")) return;
            var save = new SaveFileDialog { FileName = "MyMuse-diagnostics.txt", Filter = "Text|*.txt" };
            if (save.ShowDialog() == true) File.WriteAllText(save.FileName, report);
        }));
        panel.Children.Add(Btn("답변의 첫 코드 블록 또는 전체 본문 복사", () => { if (draft.Length > 0) Clipboard.SetText(draft); }));
        panel.Children.Add(Btn("파일 선택 및 변경안 검토", () => { win.Close(); Review(draft); }));
        if (previous != null) panel.Children.Add(Btn("마지막 변경 복원", () =>
        {
            if (Ask(previous.PathName + "\n변경 전 상태로 복원할까요?")) { previous.Undo(); previous = null; win.Close(); }
        }));
        panel.Children.Add(Btn("메모장 열기", () =>
        {
            if (Ask("Windows 메모장을 실행할까요?")) Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        }));
        win.ShowDialog();
    }
    void Review(string draft)
    {
        var picker = new OpenFileDialog { Filter = "UTF-8 원본|*.cs;*.py;*.txt;*.md;*.js;*.ts;*.json;*.css;*.html;*.xml" };
        if (!picker.ShowDialog().GetValueOrDefault()) return;
        var edit = new Edit(picker.FileName);
        var panel = new StackPanel { Margin = new Thickness(16) };
        var win = Dialog("파일 변경 검토", panel, 900);
        panel.Children.Add(Label(edit.PathName + "\n왼쪽 원본  /  오른쪽 새 파일 전체 내용"));
        var panes = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Height = 380 };
        TextBox Editor(string text, bool read) => new() { Text = text, FontFamily = new FontFamily("Consolas"), IsReadOnly = read, AcceptsReturn = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(3) };
        var proposal = Editor(draft, false);
        panes.Children.Add(Editor(edit.Original, true)); panes.Children.Add(proposal); panel.Children.Add(panes);
        panel.Children.Add(Btn("백업 후 전체 교체", () =>
        {
            if (proposal.Text.Length > 0 && Ask(edit.PathName + "\n전체 파일을 오른쪽 내용으로 교체할까요? 같은 폴더에 .bak 백업이 남습니다."))
            {
                edit.Apply(proposal.Text); previous = edit; win.Close();
            }
        }, true)); win.ShowDialog();
    }
}
