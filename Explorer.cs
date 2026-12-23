using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyMuse;

public partial class MainWindow
{
    internal sealed record Entry(string Name, string Tip, FrameworkElement Icon, Thickness Indent, string Badge, SourceFile? File = null);
    readonly HashSet<string> folded = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);
    CodeIndex? displayed;
    bool syncingTree;

    static (string Symbol, string Language, string Color) FileKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ts" or ".tsx" => ("TS", "TypeScript", "Blue"),
        ".js" or ".jsx" or ".mjs" => ("JS", "JavaScript", "Gold"),
        ".cs" => ("C#", "C#", "Keyword"),
        ".py" => ("Py", "Python", "Blue"),
        ".cpp" or ".h" or ".cc" or ".c" => ("C", "C / C++", "Blue"),
        ".css" or ".scss" => ("#", "CSS", "Cyan"),
        ".java" => ("J", "Java", "Red"),
        ".rs" => ("Rs", "Rust", "Red"),
        ".go" => ("Go", "Go", "Cyan"),
        ".json" => ("{}", "JSON", "Gold"),
        ".md" => ("M", "Markdown", "Blue"),
        ".html" or ".xml" or ".xaml" or ".vue" => ("<>", Path.GetExtension(path)[1..].ToUpperInvariant(), "Red"),
        _ => ("", Path.GetExtension(path).TrimStart('.').ToUpperInvariant(), "Soft")
    };
    static FrameworkElement FileIcon(string name)
    {
        var kind = FileKind(name);
        if (kind.Symbol.Length == 0) return new Glyph { Symbol = "file" };
        var symbol = new TextBlock { Text = kind.Symbol, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        symbol.SetResourceReference(ForegroundProperty, kind.Color);
        return symbol;
    }

    void SyncExplorer()
    {
        DocumentGroup.Visibility = ShowIf(docs.Length > 0);
        DocumentList.Children.Clear();
        foreach (var path in docs)
        {
            var button = Btn(Path.GetFileName(path), () => OpenDocument(path));
            button.ToolTip = path;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            DocumentList.Children.Add(button);
        }
        if (excerptPath != null && !docs.Contains(excerptPath)) ReturnToCode();
        if (displayed == codeIndex) return;
        displayed = codeIndex;
        var selection = codeIndex?.Selection;
        string? folder = selection?.Entries.FirstOrDefault(Directory.Exists);
        string name = folder == null ? "프로젝트" : new DirectoryInfo(folder).Name;
        ProjectName.Text = folder == null ? "폴더 열기" : name;
        RootName.Text = name.ToUpperInvariant();
        RootName.ToolTip = folder;
        RefreshCode.IsEnabled = InspectButton.IsEnabled = selection != null;
        EmptyTree.Visibility = ShowIf(selection == null);
        var current = activeFile?.Path;
        var files = selection?.Files ?? [];
        var byPath = files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var previousTabs = opened.Select(f => f.Path).Where(byPath.ContainsKey).ToArray();
        opened.Clear();
        opened.AddRange(previousTabs.Select(p => byPath[p]));
        foreach (var key in lastLine.Keys.Where(k => !byPath.ContainsKey(k)).ToArray()) lastLine.Remove(key);
        folded.Clear();
        BuildTree();
        var next = current != null && byPath.TryGetValue(current, out var previousFile) ? previousFile : files.FirstOrDefault();
        if (next == null) EmptyEditor();
        else OpenSource(next);
    }

    static StackPanel DirectoryIcon(bool collapsed)
    {
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        pair.Children.Add(new Glyph { Symbol = collapsed ? "next" : "down", Width = 14, Height = 14 });
        pair.Children.Add(new Glyph { Symbol = "folder", Margin = new Thickness(6, 0, 0, 0) });
        return pair;
    }

    void BuildTree()
    {
        var rows = new List<Entry>();
        folders.Clear();
        if (codeIndex != null)
        {
            var files = codeIndex.Selection.Files;
            var problems = codeIndex.Blocks.Where(b => b.Errors.Length > 0).Select(b => b.File).ToHashSet();
            foreach (int i in Enumerable.Range(0, files.Length).OrderBy(n => files[n].Name, StringComparer.OrdinalIgnoreCase))
            {
                var file = files[i];
                string prefix = "";
                bool hidden = false;
                string[] parts = file.Name.Split('/');
                for (int d = 0; d < parts.Length - 1; d++)
                {
                    prefix += parts[d] + "/";
                    if (folders.Add(prefix) && !hidden)
                        rows.Add(new(parts[d], prefix, DirectoryIcon(folded.Contains(prefix)), new Thickness(d * 14, 0, 0, 0), ""));
                    hidden |= folded.Contains(prefix);
                }
                if (!hidden) rows.Add(new(parts[^1], file.Path, FileIcon(file.Name), new Thickness((parts.Length - 1) * 14 + 8, 0, 0, 0), problems.Contains(i) ? "●" : "", file));
            }
        }
        syncingTree = true;
        FileTree.ItemsSource = rows;
        syncingTree = false;
        SelectInTree(activeFile, false);
    }
    void SelectInTree(SourceFile? file, bool reveal = true)
    {
        if (file != null && reveal && folded.RemoveWhere(d => file.Name.StartsWith(d, StringComparison.OrdinalIgnoreCase)) > 0) BuildTree();
        var row = file == null ? null : FileTree.Items.OfType<Entry>().FirstOrDefault(e => e.File == file);
        syncingTree = true;
        FileTree.SelectedItem = row;
        if (row != null && reveal) FileTree.ScrollIntoView(row);
        syncingTree = false;
    }
    void FileSelected(object s, SelectionChangedEventArgs e)
    {
        if (syncingTree || FileTree.SelectedItem is not Entry entry) return;
        if (entry.File != null) OpenSource(entry.File);
        else
        {
            if (!folded.Add(entry.Tip)) folded.Remove(entry.Tip);
            BuildTree();
        }
    }
    void ToggleTree(object s, RoutedEventArgs e)
    {
        if (folded.Count > 0) folded.Clear();
        else folded.UnionWith(folders);
        BuildTree();
    }
    async void OpenDocument(string path)
    {
        await Run(async ct =>
        {
            State("문서 읽는 중");
            var result = await Task.Run(() => Evidence.Find([path], "전체 요약", null, ct), ct);
            if (result.Sources.Count == 0) { State("읽을 수 있는 문장이 없습니다."); return; }
            string text = string.Join("\n\n", result.Sources.Take(30).Select(p => p.Location + "\n" + p.Text));
            ShowExcerpt(path, text, result.Sources.Count > 30 ? "앞 30개 구간" : "문서 미리보기");
            State("문서를 열었습니다.");
        });
    }
    void ShowExcerpt(string path, string text, string label)
    {
        StopReview(false);
        activeFile = null;
        excerptPath = path;
        SelectInTree(null);
        DisplayText(text, Path.GetFileName(path) + "  ›  " + label, "문서", 1);
    }

    sealed record Command(string Name, Action<int> Run);
    void PaletteClick(object s, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var win = Dialog("파일 및 명령 검색", panel, 620);
        var input = new TextBox { Padding = new Thickness(10), FontSize = 15, Margin = new Thickness(0, 0, 0, 10) };
        var results = new ListBox { DisplayMemberPath = "Name", Height = 300 };
        panel.Children.Add(input);
        panel.Children.Add(results);
        panel.Children.Add(Label("파일명:행 번호로 이동    ↑ ↓ 선택    Enter 실행    Esc 닫기"));
        var commands = new List<Command>();
        foreach (var file in codeIndex?.Selection.Files ?? []) commands.Add(new(file.Name, line => OpenSource(file, line)));
        foreach (int index in Enumerable.Range(0, pictures.Count)) commands.Add(new("이미지   " + pictures[index].Name, _ => SelectPicture(index)));
        foreach (string path in docs) commands.Add(new("문서   " + Path.GetFileName(path), _ => OpenDocument(path)));
        commands.AddRange([
            new("프로젝트 폴더 열기", _ => PickFolder(s,e)), new("코드 파일 추가", _ => PickCode(s,e)),
            new("이미지 열기", _ => Picture(s,e)), new("문서 열기", _ => Docs(s,e)), new("모델 및 설정", _ => Settings(s,e)),
            new("새 대화", _ => NewChat(s,e)), new("테마 변경", _ => ToggleTheme(s,e)), new("단축키", _ => ShowHelp(s,e))
        ]);
        if (codeIndex != null) commands.Add(new("선언 및 사용 위치 검색", _ => InspectCode()));
        if (pictures.Count > 0) commands.Add(new("OpenCV 검사 · 자동 개선", _ => OpenInspection(s, e)));
        int line = 0;
        void Filter()
        {
            var parts = input.Text.Trim().Split(':', 2);
            line = parts.Length == 2 && int.TryParse(parts[1], out var n) ? n : 0;
            results.ItemsSource = commands.Where(c => c.Name.Contains(parts[0], StringComparison.OrdinalIgnoreCase)).Take(100).ToArray();
            results.SelectedIndex = 0;
        }
        Command? chosen = null;
        void Execute()
        {
            if (results.SelectedItem is not Command cmd) return;
            chosen = cmd;
            win.Close();
        }
        input.TextChanged += (_, _) => Filter();
        results.MouseDoubleClick += (_, _) => Execute();
        win.PreviewKeyDown += (_, key) =>
        {
            if (key.Key == System.Windows.Input.Key.Escape) win.Close();
            else if (key.Key == System.Windows.Input.Key.Enter) Execute();
            else if (key.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down && results.Items.Count > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (key.Key == System.Windows.Input.Key.Down ? 1 : -1), 0, results.Items.Count - 1);
                results.ScrollIntoView(results.SelectedItem);
            }
            else return;
            key.Handled = true;
        };
        Filter();
        win.Loaded += (_, _) => input.Focus();
        win.ShowDialog();
        chosen?.Run(line);
    }
}
