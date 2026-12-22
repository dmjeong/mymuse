using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiffPlex;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;
using Microsoft.Win32;
namespace MyMuse;

public partial class MainWindow
{
    sealed record Proposal(Edit Target, string Text, string Scope);
    Proposal? proposal;

    void Review(string draft, bool choose = false)
    {
        if (cancel != null || proposal != null) return;
        try
        {
            Edit edit;
            string scope = "파일 전체 교체";
            bool selection = false;
            if (choose || activeFile == null)
            {
                var folder = new OpenFolderDialog { Title = "변경할 프로젝트 선택" };
                if (folder.ShowDialog(this) != true) return;
                var file = new OpenFileDialog { Title = "변경할 파일 선택", InitialDirectory = folder.FolderName, CheckFileExists = true };
                if (file.ShowDialog(this) != true) return;
                edit = new Edit(folder.FolderName, file.FileName);
            }
            else
            {
                edit = new Edit(Path.GetDirectoryName(activeFile.Path)!, activeFile.Path);
                if (!edit.MatchesSnapshot(activeFile.Digest)) throw new IOException("분석 후 파일이 변경되었습니다. 탐색기에서 새로 고침하세요.");
                if (Editor.SelectionLength > 0)
                {
                    var from = Editor.SelectionStart;
                    int to = from + Editor.SelectionLength;
                    draft = edit.WithSelection(Editor.Text, from, to, draft);
                    selection = true;
                    scope = $"선택 영역 교체 · {Editor.Document.GetLineByOffset(from).LineNumber}행부터";
                }
            }
            string newline = edit.Original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            ShowDiff(new(edit, selection ? draft : draft.ReplaceLineEndings(newline), scope));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Info(ex.Message); }
    }

    void ShowDiff(Proposal candidate)
    {
        if (candidate.Text.Length > 64000) { State("변경안은 64 KB 이하여야 합니다."); return; }
        var model = new InlineDiffBuilder(new Differ()).BuildDiffModel(candidate.Target.Original, candidate.Text, ignoreWhitespace: false);
        var lines = model.Lines;
        var kinds = lines.Select(l => l.Type switch { ChangeType.Inserted => "Added", ChangeType.Deleted => "Removed", _ => null }).ToArray();
        string content = string.Join('\n', lines.Select(l =>
            (l.Type switch { ChangeType.Inserted => "+ ", ChangeType.Deleted => "- ", _ => "  " }) + l.Text));
        proposal = candidate;
        ReviewBar.Visibility = Visibility.Visible;
        ApplyButton.IsEnabled = !string.IsNullOrWhiteSpace(candidate.Text) && candidate.Text != candidate.Target.Original;
        DiffStatus.Text = $"{candidate.Scope}     +{kinds.Count(k => k == "Added")}   −{kinds.Count(k => k == "Removed")}";
        DiffStatus.ToolTip = candidate.Target.Changes(candidate.Text);
        DisplayText(content, "변경안  ›  " + (activeFile?.Path == candidate.Target.PathName ? activeFile.Name : Path.GetFileName(candidate.Target.PathName)), "Diff", Math.Max(1, Array.FindIndex(kinds, k => k != null) + 1), kinds);
        Crumbs.ToolTip = candidate.Target.PathName;
        State("변경 전입니다. 적용할 파일과 삭제되는 줄을 확인하세요.");
    }
    void EditProposal(object s, RoutedEventArgs e)
    {
        if (proposal is not { } current) return;
        var panel = new StackPanel { Margin = new Thickness(16) };
        var window = Dialog("변경 후 파일 전체 편집", panel, Math.Min(940, SystemParameters.WorkArea.Width * .9));
        panel.Children.Add(Label(current.Target.PathName));
        var editor = new TextBox
        {
            Text = current.Text,
            AcceptsReturn = true,
            AcceptsTab = true,
            Padding = new Thickness(12),
            Height = Math.Min(600, SystemParameters.WorkArea.Height * .6),
            FontFamily = new FontFamily("Consolas, Malgun Gothic"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        panel.Children.Add(editor);
        panel.Children.Add(Btn("차이 다시 보기", () =>
        {
            string newline = current.Target.Original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            ShowDiff(current with { Text = editor.Text.ReplaceLineEndings(newline), Scope = "직접 편집한 파일 전체" });
            window.Close();
        }, true));
        window.ShowDialog();
    }
    void CancelReview(object s, RoutedEventArgs e) => StopReview();
    void StopReview(bool restore = true)
    {
        if (proposal == null) return;
        proposal = null;
        ReviewBar.Visibility = Visibility.Collapsed;
        if (!restore) return;
        if (activeFile != null && codeIndex?.Selection.Files.Contains(activeFile) == true) OpenSource(activeFile);
        else ReturnToCode();
    }
    void ApplyProposal(object s, RoutedEventArgs e)
    {
        if (proposal is not { } change || cancel != null || !Ask($"{change.Target.PathName}\n\n{change.Scope}\n{change.Target.Changes(change.Text)}\n\n현재 파일을 .bak으로 백업한 뒤 표시된 내용으로 변경할까요?")) return;
        try
        {
            change.Target.Apply(change.Text);
            previous = change.Target;
            RefreshAfterEdit();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Info(ex.Message); }
    }
    async void RefreshAfterEdit()
    {
        StopReview();
        EndResult();
        references = null;
        ViewSources.Visibility = Visibility.Collapsed;
        if (codeIndex != null) await AddFiles(codeIndex.Selection.Entries, true);
        else State("파일을 변경했습니다.");
    }
}
