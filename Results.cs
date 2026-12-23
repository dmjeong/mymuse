using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
namespace MyMuse;

public partial class MainWindow
{
    StackPanel? resultPanel;
    static readonly Regex LineLink = new(@"(?<![\w./\\:-])(?<file>[\w.-]+(?:[/\\][\w.-]+)*\.[a-zA-Z0-9]+):(?<line>[0-9]{1,8})(?!\d)", RegexOptions.CultureInvariant);

    TextBox Readable(string text)
    {
        var box = new TextBox
        {
            Text = text,
            FontSize = 14.5,
            IsReadOnly = true,
            IsUndoEnabled = false,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0)
        };
        TextBlock.SetLineHeight(box, 23);
        TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        box.PreviewMouseWheel += (_, args) => { Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset - args.Delta * .6); args.Handled = true; };
        return box;
    }
    TextBox Bubble(string who, string value)
    {
        Welcome.Visibility = Visibility.Collapsed;
        var box = Readable(value);
        if (who == "나")
        {
            var bubble = new Border { Margin = new Thickness(23, 16, 0, 20), Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(13, 13, 3, 13), HorizontalAlignment = HorizontalAlignment.Right, Child = box };
            bubble.SetResourceReference(Border.BackgroundProperty, "Raised");
            Log.Children.Add(bubble);
        }
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new ContentControl { ContentTemplate = (DataTemplate)FindResource("MuseMark"), Width = 21, Height = 21 });
            row.Children.Add(new TextBlock { Text = who, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = "Glimmer 1.5", Style = (Style)FindResource("Sub"), Margin = new Thickness(9, 0, 0, 0) });
            Log.Children.Add(row);
            Log.Children.Add(box);
        }
        return box;
    }

    readonly List<Hyperlink> liveLinks = [];
    void ClickLocation(object sender, RoutedEventArgs e)
    {
        if (references != null && sender is Hyperlink { Tag: ValueTuple<int, int> address })
            Follow(references, address.Item1, address.Item2);
    }
    static readonly Regex InlineStyle = new(@"\*\*(?<bold>[^*\n]+)\*\*|\x60(?<code>[^\x60\n]+)\x60|\[(?<id>\d{1,6})\]", RegexOptions.CultureInvariant);
    RichTextBox Formatted(string value, Dictionary<int, int> locations)
    {
        var paper = new FlowDocument { PagePadding = new Thickness(0), FontFamily = FontFamily, FontSize = 14.5, LineHeight = 23 };
        paper.SetResourceReference(FlowDocument.ForegroundProperty, "Text");
        var block = new RichTextBox(paper) { IsReadOnly = true, IsUndoEnabled = false, IsDocumentEnabled = true, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        block.PreviewMouseWheel += (_, args) => { Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset - args.Delta * .6); args.Handled = true; };
        var parts = value.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string raw = parts[i];
            bool heading = (i == 0 && parts.Length > 1 && raw.Length < 44 && !raw.Contains('\n')) || raw.StartsWith("## ", StringComparison.Ordinal);
            var paragraph = new Paragraph { Margin = new Thickness(0, i > 0 ? 8 : 0, 0, 0) };
            if (heading)
            {
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.FontSize = 16.5;
                paragraph.SetResourceReference(Paragraph.ForegroundProperty, "Strong");
                if (raw.StartsWith("## ", StringComparison.Ordinal)) raw = raw[3..];
            }
            paper.Blocks.Add(paragraph);
            int position = 0;
            foreach (Match part in InlineStyle.Matches(raw))
            {
                if (part.Index > position) paragraph.Inlines.Add(new Run(raw[position..part.Index]));
                if (part.Groups["bold"].Success) paragraph.Inlines.Add(new Bold(new Run(part.Groups["bold"].Value)));
                else if (part.Groups["code"].Success)
                {
                    var inline = new Run(part.Groups["code"].Value) { FontFamily = new FontFamily("Consolas, Malgun Gothic") };
                    inline.SetResourceReference(TextElement.BackgroundProperty, "Raised");
                    inline.SetResourceReference(TextElement.ForegroundProperty, "Cyan");
                    paragraph.Inlines.Add(inline);
                }
                else if (int.TryParse(part.Groups["id"].Value, out int id) && references?.Cited.Contains(id) == true)
                {
                    var link = new Hyperlink(new Run(part.Value)) { Tag = (id, locations.GetValueOrDefault(id)), TextDecorations = null, ToolTip = references.Sources[id - 1].FileName, FontSize = 13 };
                    link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    link.Click += ClickLocation;
                    liveLinks.Add(link);
                    paragraph.Inlines.Add(link);
                }
                else paragraph.Inlines.Add(new Run(part.Value));
                position = part.Index + part.Length;
            }
            if (position < raw.Length) paragraph.Inlines.Add(new Run(raw[position..]));
        }
        return block;
    }
    void EndResult()
    {
        foreach (var link in liveLinks)
        {
            link.Click -= ClickLocation;
            link.Tag = null;
            link.IsEnabled = false;
        }
        liveLinks.Clear();
        if (resultPanel == null) return;
        Log.Children.Remove(resultPanel);
        resultPanel = null;
    }

    void PresentResult(Turn answer)
    {
        if (answer.State is not (TurnState.Complete or TurnState.PartialReview) || Log.Children[^1] is not TextBox text) return;
        var draft = Conversation.Draft(answer, out var fragment);
        var locations = references == null ? [] : LinkedLines(answer.content, references);
        int startIndex = Log.Children.IndexOf(text);
        text.Text = answer.content;
        Replacement? replacement = null;
        if (fragment != null)
        {
            replacement = ProposedRange(fragment.Before);
            text.Text = fragment.Before;
            if (replacement != null)
            {
                text.Text = string.Join('\n', fragment.Before.Split('\n').SkipLast(1)).TrimEnd();
                Log.Children.Add(new TextBlock { Text = $"{replacement.File.Name}:{replacement.First}~{replacement.Last}   [{replacement.Citation}]", Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 10, 0, 0) });
                CodeCard("- ", string.Join('\n', replacement.File.Lines[(replacement.First - 1)..replacement.Last]), "Removed", "Red");
            }
            text.Visibility = ShowIf(text.Text.Length > 0);
            CodeCard(replacement == null ? "" : "+ ", fragment.Code.TrimEnd('\n'), replacement == null ? "Main" : "Added", replacement == null ? "Cyan" : "Green");
            if (fragment.After.Length > 0) Log.Children.Add(Formatted(fragment.After, locations));
        }
        if (text.Text.Length != 0)
        {
            Log.Children.RemoveAt(startIndex);
            Log.Children.Insert(startIndex, Formatted(text.Text, locations));
        }
        if (answer.State == TurnState.PartialReview)
        {
            var warning = Label("⚠ " + Conversation.Label(answer.State) + "\n이 답변으로는 파일을 변경할 수 없습니다.");
            warning.SetResourceReference(ForegroundProperty, "Gold");
            Log.Children.Insert(startIndex, warning);
        }
        if (answer.Note is { Length: > 0 } note)
        {
            var details = Readable(note);
            details.FontSize = 12;
            details.SetResourceReference(ForegroundProperty, "Quiet");
            details.Visibility = Visibility.Collapsed;
            var arrow = new Glyph { Symbol = "next", Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) };
            var info = Btn("", () =>
            {
                details.Visibility = ShowIf(details.Visibility != Visibility.Visible);
                arrow.Symbol = details.Visibility == Visibility.Visible ? "down" : "next";
            });
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(arrow);
            label.Children.Add(new TextBlock { Text = "분석 범위 및 원문 위치" });
            info.Content = label;
            info.FontSize = 12;
            info.Padding = new Thickness(2, 4, 4, 4);
            info.HorizontalAlignment = HorizontalAlignment.Left;
            info.Margin = new Thickness(0, 8, 0, 0);
            info.SetResourceReference(ForegroundProperty, "Quiet");
            Log.Children.Add(info);
            Log.Children.Add(details);
        }
        resultPanel = new StackPanel { Margin = new Thickness(0, 9, 0, 5) };
        if (references is Evidence evidence)
        {
            var links = new WrapPanel();
            foreach (int id in evidence.Cited.Order().Take(12))
            {
                var passage = evidence.Sources[id - 1];
                int line = locations.GetValueOrDefault(id, FirstLine(passage));
                int image = passage.Source - docs.Length - (codeIndex?.Selection.Files.Length ?? 0);
                string name = image >= 0 ? $"화면 {image + 1}" : Path.GetFileName(passage.FileName);
                string label = $"[{id}]  " + name + (line > 0 ? $":{line}" : "");
                var link = Btn(label, () => Follow(evidence, id, line));
                link.ToolTip = passage.FileName + "  ·  " + passage.Location;
                link.SetResourceReference(BackgroundProperty, "Active");
                link.SetResourceReference(ForegroundProperty, "Accent");
                link.Padding = new Thickness(7, 5, 7, 5);
                link.FontSize = 12.5;
                link.Margin = new Thickness(0, 2, 5, 2);
                link.Content = new TextBlock { Text = label, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis };
                links.Children.Add(link);
            }
            resultPanel.Children.Add(links);
        }
        if (fragment != null && draft != null)
        {
            var button = Btn(replacement != null ? "변경안 검토" : "적용 위치 선택", () =>
            {
                if (replacement != null) ReviewReplacement(replacement, draft);
                else Review(draft, activeFile == null || Editor.SelectionLength == 0);
            }, true);
            if (replacement == null) button.ToolTip = "편집기에서 영역을 선택하면 그 부분을 교체합니다. 선택하지 않으면 파일을 지정해 전체 교체를 검토합니다.";
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.Margin = new Thickness(0, 10, 0, 0);
            resultPanel.Children.Add(button);
        }
        Log.Children.Add(resultPanel);
    }
    void CodeCard(string prefix, string code, string background, string foreground)
    {
        var text = Readable(string.Join('\n', code.Split('\n').Select(line => prefix + line)));
        text.FontFamily = new FontFamily("Consolas, Malgun Gothic");
        text.FontSize = 13;
        text.SetResourceReference(ForegroundProperty, foreground);
        var block = new Border { Child = text, Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 4, 0, 4), CornerRadius = new CornerRadius(5) };
        block.SetResourceReference(Border.BackgroundProperty, background);
        Log.Children.Add(block);
    }
    sealed record Replacement(SourceFile File, int First, int Last, int Citation);
    static readonly Regex RangeLine = new(@"^(?<name>[^:\r\n]+):(?<first>\d{1,8})~(?<last>\d{1,8})\s+\[(?<id>\d{1,8})\]$", RegexOptions.CultureInvariant);
    Replacement? ProposedRange(string before)
    {
        if (codeIndex == null || references == null) return null;
        var match = RangeLine.Match(before.Split('\n')[^1].Trim());
        if (!match.Success || !int.TryParse(match.Groups["id"].Value, out int id) || !references.Cited.Contains(id)) return null;
        var source = references.Sources[id - 1];
        int index = source.Source - docs.Length;
        if (index < 0 || index >= codeIndex.Selection.Files.Length) return null;
        var file = codeIndex.Selection.Files[index];
        var name = match.Groups["name"].Value.Replace('\\', '/');
        if (!file.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = source.Location.Split('행')[0].Split('~');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int low) || !int.TryParse(parts[1], out int high) ||
            !int.TryParse(match.Groups["first"].Value, out int first) || !int.TryParse(match.Groups["last"].Value, out int last) ||
            first < 1 || first < low || last < first || last > high || last > file.Lines.Length) return null;
        return new(file, first, last, id);
    }
    void ReviewReplacement(Replacement change, string draft)
    {
        if (proposal != null || cancel != null || codeIndex?.Selection.Files.Contains(change.File) != true) return;
        OpenSource(change.File, change.First);
        int start = Editor.Document.GetLineByNumber(change.First).Offset;
        int end = Editor.Document.GetLineByNumber(change.Last).EndOffset;
        if (end == start) { State("빈 줄을 선택할 수 없습니다. 적용할 영역을 직접 지정하세요."); return; }
        Editor.Select(start, end - start);
        Review(draft);
    }
    static int FirstLine(Passage p) => int.TryParse(p.Location.Split('~')[0], out int line) ? line : 0;
    Dictionary<int, int> LinkedLines(string answer, Evidence evidence)
    {
        var result = new Dictionary<int, int>();
        if (codeIndex == null) return result;
        var files = codeIndex.Selection.Files;
        foreach (Match match in LineLink.Matches(answer).Take(64))
        {
            string name = match.Groups["file"].Value.Replace('\\', '/');
            var candidates = files.Where(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (candidates.Count != 1 || !int.TryParse(match.Groups["line"].Value, out int line) ||
                line < 1 || line > candidates[0].Lines.Length) continue;
            foreach (var id in evidence.Cited)
            {
                var p = evidence.Sources[id - 1];
                if (evidence.PathFor(p) != candidates[0].Path) continue;
                var range = p.Location.Split('행')[0].Split('~');
                if (range.Length == 2 && int.TryParse(range[0], out var first) && int.TryParse(range[1], out var last) && first <= line && line <= last)
                    result.TryAdd(id, line);
            }
        }
        return result;
    }
    async void Follow(Evidence evidence, int id, int line)
    {
        if (evidence != references) return;
        await Run(async ct =>
        {
            try { await Task.Run(() => evidence.EnsureCurrent(ct), ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                EndResult();
                references = null;
                ViewSources.Visibility = Visibility.Collapsed;
                State(ex.Message);
                return;
            }
            NavigateSource(evidence, id, line);
        });
    }
    void NavigateSource(Evidence evidence, int id, int line = 0)
    {
        if (references != evidence || id < 1 || id > evidence.Sources.Count) return;
        var p = evidence.Sources[id - 1];
        int index = p.Source - docs.Length;
        var files = codeIndex?.Selection.Files ?? [];
        if (index < 0) ShowExcerpt(evidence.PathFor(p), p.Text, p.Location);
        else if (index < files.Length) OpenSource(files[index], line > 0 ? line : FirstLine(p));
        else if (index - files.Length < pictures.Count) SelectPicture(index - files.Length);
        State($"[{id}]  {p.FileName}  ·  {p.Location}");
    }
}
