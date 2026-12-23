using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MyMuse;

internal sealed class SourcePainter(Func<string, Brush> ink) : DocumentColorizingTransformer, IBackgroundRenderer
{
    static readonly Regex Token = new(
        """(?<Quiet>//.*|^\s*#.*|/\*.*?\*/)|(?<String>"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\x60[^\x60]*\x60)|(?<Keyword>\b(?:export|import|from|public|private|internal|static|class|interface|record|namespace|using|def|async|await|function|return|throw|new|var|let|const|type|if|else|for|foreach|while|in|as|is|try|catch|finally|default|null|true|false|void|int|string|bool|this|typeof|switch|case|break|continue|extends|yield|readonly|override|sealed|enum|struct)\b)|(?<Gold>\b[0-9]+(?:\.[0-9]+)?\b)|(?<Cyan>\b[A-Z][\w$]*)|(?<Blue>[\w$]+(?=\s*\())""",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));
    static readonly string[] Colors = ["Quiet", "String", "Keyword", "Gold", "Cyan", "Blue"];
    internal int Focus { get; set; }
    internal string?[]? Changes { get; set; }
    internal bool Plain { get; set; }
    protected override void ColorizeLine(DocumentLine line)
    {
        if (Plain || line.Length > 4096) return;
        try
        {
            foreach (Match part in Token.Matches(CurrentContext.Document.GetText(line)))
            {
                string color = Colors.First(key => part.Groups[key].Success);
                ChangeLinePart(line.Offset + part.Index, line.Offset + part.Index + part.Length,
                    element => element.TextRunProperties.SetForegroundBrush(ink(color)));
            }
        }
        catch (RegexMatchTimeoutException) { }
    }
    public KnownLayer Layer => KnownLayer.Background;
    public void Draw(TextView view, DrawingContext context)
    {
        if (!view.VisualLinesValid) return;
        foreach (var line in view.VisualLines)
        {
            int number = line.FirstDocumentLine.LineNumber;
            var change = Changes != null && number <= Changes.Length ? Changes[number - 1] : null;
            if (change == null && (number != Focus || Plain)) continue;
            double y = line.VisualTop - view.VerticalOffset;
            context.DrawRectangle(ink(change ?? "Active"), null, new Rect(0, y, view.ActualWidth, line.Height));
            context.DrawRectangle(ink(change == "Added" ? "Green" : change == "Removed" ? "Red" : "Accent"), null, new Rect(0, y, 2.5, line.Height));
        }
    }
}

public partial class MainWindow
{
    SourcePainter painter = null!;
    SourceFile? activeFile;
    readonly List<SourceFile> opened = [];
    readonly Dictionary<string, int> lastLine = new(StringComparer.OrdinalIgnoreCase);
    string? excerptPath;

    void SetupEditor()
    {
        painter = new(Ink);
        foreach (var item in Editor.TextArea.LeftMargins.OfType<FrameworkElement>())
            if (item is System.Windows.Shapes.Line) { item.Opacity = 0; item.Margin = new Thickness(5, 0, 8, 0); }
        Editor.Options.EnableHyperlinks = Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.ShowBoxForControlCharacters = true;
        Editor.Options.IndentationSize = 4;
        Editor.TextArea.TextView.LineTransformers.Add(painter);
        Editor.TextArea.TextView.BackgroundRenderers.Add(painter);
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (Editor.Document == null) return;
            int line = Editor.TextArea.Caret.Line;
            painter.Focus = line;
            if (activeFile != null && proposal == null) lastLine[activeFile.Path] = line;
            Position.Text = $"Ln {line}, Col {Editor.TextArea.Caret.Column}";
            Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        };
    }

    void DisplayText(string value, string title, string language, int line, string?[]? changes = null)
    {
        Editor.Visibility = Visibility.Visible;
        EmptyCenter.Visibility = Visibility.Collapsed;
        AskCode.Visibility = ShowIf(activeFile != null && changes == null);
        Crumbs.Text = title.Replace("/", "  ›  ", StringComparison.Ordinal);
        Crumbs.ToolTip = activeFile?.Path ?? title;
        Access.Text = changes == null ? "읽기 전용" : "변경안 검토";
        LanguageLabel.Text = language;
        painter.Plain = excerptPath != null && changes == null;
        painter.Changes = changes;
        Editor.WordWrap = painter.Plain;
        var document = new TextDocument(value);
        Editor.Document = document;
        CodeNotice.Text = $"{document.LineCount:N0}줄";
        painter.Focus = Math.Clamp(line, 1, document.LineCount);
        Editor.TextArea.Caret.Line = painter.Focus;
        Position.Text = $"Ln {painter.Focus}, Col 1";
        Editor.ScrollToHome();
        SyncStage();
        RenderTabs();
        Dispatcher.InvokeAsync(() =>
        {
            if (Editor.Document == document) Editor.ScrollToLine(painter.Focus);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void OpenSource(SourceFile file, int line = 0)
    {
        if (codeIndex == null || !codeIndex.Selection.Files.Contains(file)) return;
        StopReview(false);
        if (!opened.Contains(file)) opened.Add(file);
        excerptPath = null;
        activeFile = file;
        if (line < 1) line = lastLine.GetValueOrDefault(file.Path, 1);
        DisplayText(string.Join('\n', file.Lines), file.Name, $"{FileKind(file.Path).Language}  ·  {file.EncodingName}", line);
        SelectInTree(file);
    }
    void EmptyEditor()
    {
        StopReview(false);
        activeFile = null;
        excerptPath = null;
        Editor.Document = new TextDocument();
        Editor.Visibility = Visibility.Collapsed;
        EmptyCenter.Visibility = Visibility.Visible;
        Position.Text = LanguageLabel.Text = "";
        Access.Text = "읽기 전용";
        EmptyPrompt.Text = codeIndex == null ? "프로젝트를 열거나 이곳에 코드와 캡처를 놓으세요." : "탐색기에서 파일을 선택하거나 Ctrl+K로 검색하세요.";
        SelectInTree(null);
        RenderTabs();
        SyncStage();
    }
    void CloseTab(SourceFile file)
    {
        int index = opened.IndexOf(file);
        if (index < 0) return;
        opened.RemoveAt(index);
        if (activeFile != file) RenderTabs();
        else if (opened.Count == 0) EmptyEditor();
        else OpenSource(opened[Math.Min(index, opened.Count - 1)]);
    }
    void RenderTabs()
    {
        Tabs.Children.Clear();
        foreach (var file in opened)
            AddTab(file.Name, activeFile == file && proposal == null, FileIcon(file.Name),
                () => OpenSource(file), () => CloseTab(file));
        if (excerptPath != null && proposal == null)
            AddTab(excerptPath, true, new Glyph { Symbol = "file" }, () => { }, ReturnToCode);
        if (proposal != null)
            AddTab(proposal.Target.PathName, true, new Glyph { Symbol = "diff" }, () => { }, () => StopReview());
    }
    void ReturnToCode()
    {
        if (opened.Count > 0) OpenSource(opened[^1]);
        else EmptyEditor();
    }
    void AddTab(string name, bool selected, FrameworkElement icon, Action open, Action close)
    {
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(icon);
        label.Children.Add(new TextBlock { Text = Path.GetFileName(name), MaxWidth = 162, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(7, 0, 0, 0) });
        var title = Btn("", open);
        title.Content = label;
        if (selected) title.FontWeight = FontWeights.SemiBold;
        title.Padding = new Thickness(10, 4, 5, 4);
        title.SetResourceReference(ForegroundProperty, selected ? "Strong" : "Quiet");
        var x = Btn("", close);
        x.Style = (Style)FindResource("Icon");
        x.Content = new Glyph { Symbol = "x", Width = 13, Height = 13 };
        x.ToolTip = "탭 닫기";
        var row = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = name };
        row.Children.Add(title);
        row.Children.Add(x);
        var tab = new Border { Child = row, BorderThickness = new Thickness(0, selected ? 2 : 0, 0, 0) };
        tab.SetResourceReference(Border.BackgroundProperty, selected ? "Main" : "Top");
        tab.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Tabs.Children.Add(tab);
        if (selected) tab.Loaded += (_, _) => tab.BringIntoView();
    }

    void TabWheel(object s, MouseWheelEventArgs e)
    {
        TabViewport.ScrollToHorizontalOffset(TabViewport.HorizontalOffset - e.Delta);
        e.Handled = true;
    }
    void AskSelection(object s, RoutedEventArgs e)
    {
        if (activeFile == null || proposal != null || cancel != null) { State("코드 파일을 먼저 열어 주세요."); return; }
        ShowAgent();
        int first = Editor.Document.GetLineByOffset(Editor.SelectionStart).LineNumber;
        int last = Editor.Document.GetLineByOffset(Editor.SelectionStart + Math.Max(0, Editor.SelectionLength - 1)).LineNumber;
        string span = first == last ? $"{first}" : $"{first}~{last}";
        Input.AppendText((Input.Text.Length > 0 ? "\n" : "") + $"{activeFile.Name}:{span} ");
        Input.CaretIndex = Input.Text.Length;
        Input.Focus();
    }
    void CopyCode(object s, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Editor.SelectionLength > 0 ? Editor.SelectedText : Editor.Text); State("클립보드에 복사했습니다."); }
        catch (System.Runtime.InteropServices.COMException ex) { State(ex.Message); }
    }
}
