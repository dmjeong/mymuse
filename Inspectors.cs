using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MyMuse;

public partial class MainWindow
{
    async void InspectCode()
    {
        if (codeIndex is not CodeIndex catalog) return;
        var panel = new StackPanel { Margin = new Thickness(18) };
        var win = Dialog("코드 탐색 · 읽기 전용", panel, Math.Min(1020, SystemParameters.WorkArea.Width * .92));
        var selection = catalog.Selection;
        panel.Children.Add(Label($"파일 {selection.Files.Length}개 · 선언 후보 {catalog.Symbols}개 · C# 구문 오류 {catalog.Errors}건 · 제외 항목 {selection.Skipped}개" +
            (selection.Limited ? "\n한도에 도달했습니다. 불러온 파일만 검토합니다." : "") +
            "\n기호와 경로, 본문을 검색하세요. 관련 위치는 이름으로 찾은 후보입니다. 코드는 실행하지 않습니다."));
        if (selection.EncodingFailures.Length > 0)
        {
            var failures = new Expander
            {
                Header = $"문자 인코딩 오류로 제외된 파일 {selection.EncodingFailures.Length}개",
                Content = new ListBox { ItemsSource = selection.EncodingFailures, MaxHeight = 120 },
                Margin = new Thickness(6, 0, 6, 10),
                Foreground = Ink("Gold")
            };
            panel.Children.Add(failures);
        }
        var controls = new DockPanel();
        var onlyErrors = new CheckBox { Content = "C# 구문 오류만" };
        var search = new TextBox { Padding = new Thickness(8), Margin = new Thickness(4), ToolTip = "함수명, 파일명 또는 오류 문구" };
        bool refresh = false;
        var reload = Btn("새로 고침", () => { refresh = true; win.Close(); });
        DockPanel.SetDock(reload, Dock.Right);
        DockPanel.SetDock(onlyErrors, Dock.Right);
        controls.Children.Add(reload);
        controls.Children.Add(onlyErrors);
        controls.Children.Add(search);
        panel.Children.Add(controls);
        var filter = Label("");
        panel.Children.Add(filter);
        var panes = new Grid { Height = Math.Clamp(SystemParameters.WorkArea.Height * .46, 270, 510) };
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310) });
        panes.ColumnDefinitions.Add(new ColumnDefinition());
        var list = new ListBox { DisplayMemberPath = "Title", Margin = new Thickness(4) };
        var body = new TextBox
        {
            IsReadOnly = true,
            Padding = new Thickness(9),
            Margin = new Thickness(4),
            FontFamily = new FontFamily("Consolas, Malgun Gothic"),
            FontSize = 14,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetColumn(body, 1);
        panes.Children.Add(list);
        panes.Children.Add(body);
        panel.Children.Add(panes);
        var selected = Label("");
        panel.Children.Add(selected);
        var actions = new WrapPanel();
        void Populate(IEnumerable<CodeBlock> items, string caption)
        {
            var shown = items.Take(501).ToList();
            filter.Text = caption + "   /   " + (shown.Count > 500 ? "상위 500구간 · 검색어로 좁혀 보세요." : $"{shown.Count}구간");
            list.ItemsSource = shown.Take(500).ToList();
            list.SelectedIndex = shown.Count > 0 ? 0 : -1;
        }
        void ApplyFilter()
        {
            var term = search.Text.Trim();
            Populate(catalog.Blocks.Where(b => (onlyErrors.IsChecked != true || b.Errors.Length > 0) &&
                (term.Length == 0 || b.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || b.Content.Contains(term, StringComparison.OrdinalIgnoreCase))), "검색 결과");
        }
        list.SelectionChanged += (_, _) =>
        {
            var item = list.SelectedItem as CodeBlock;
            selected.Text = item?.Title ?? "";
            body.Text = item?.Content ?? "";
            body.ScrollToHome();
        };
        search.TextChanged += (_, _) => ApplyFilter();
        onlyErrors.Click += (_, _) => ApplyFilter();
        actions.Children.Add(Btn("관련 선언과 사용 위치", () =>
        {
            if (list.SelectedItem is CodeBlock b) Populate(catalog.Related(b), "연관 후보 · " + b.Title);
        }));
        actions.Children.Add(Btn("목록으로", ApplyFilter));
        actions.Children.Add(Btn("코드에서 열기", () =>
        {
            if (list.SelectedItem is not CodeBlock block) return;
            win.Close();
            OpenSource(selection.Files[block.File], block.First);
        }));
        actions.Children.Add(Btn("선택 위치 질문하기", () =>
        {
            if (list.SelectedItem is not CodeBlock block) return;
            ShowAgent();
            OpenSource(selection.Files[block.File], block.First);
            Input.Text = $"{block.Name}:{block.First} {string.Join(" ", block.Definitions.Take(3))} 부근의 동작과 관련 호출 경로를 설명하고 오류 가능성을 검토해 줘.";
            win.Close();
            Input.Focus();
        }, true));
        actions.Children.Add(Btn("소스 첨부 해제", () => { codeIndex = null; RenderAttachments(); win.Close(); }));
        panel.Children.Add(actions);
        ApplyFilter();
        win.ShowDialog();
        if (refresh) await AddFiles(selection.Entries, true);
    }

    async void InspectImage(int index)
    {
        var image = pictures[index];
        var source = image.Original;
        var panel = new StackPanel { Margin = new Thickness(18) };
        var win = Dialog($"이미지 {index + 1} · {image.Name}", panel, Math.Min(890, SystemParameters.WorkArea.Width * .93));
        panel.Children.Add(Label("원본 미리보기에서 드래그해 분석 영역을 고르세요. 선택 영역을 적용하면 그 부분만 다시 읽습니다."));
        double scale = Math.Min((win.Width - 100) / source.PixelWidth, SystemParameters.WorkArea.Height * .40 / source.PixelHeight);
        var size = new Size(source.PixelWidth * scale, source.PixelHeight * scale);
        var canvas = new Canvas { Width = size.Width, Height = size.Height, ClipToBounds = true, Cursor = Cursors.Cross, Background = Brushes.White };
        canvas.Children.Add(new Image { Source = source, Stretch = Stretch.Fill, Width = size.Width, Height = size.Height });
        var region = new Rectangle { IsHitTestVisible = false, Stroke = Brushes.Teal, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(25, 0, 118, 101)) };
        canvas.Children.Add(region);
        panel.Children.Add(canvas);
        var dimensions = Label("");
        panel.Children.Add(dimensions);
        var selected = image.Region;
        void Show(Int32Rect rect)
        {
            if (rect.IsEmpty) return;
            selected = rect;
            Canvas.SetLeft(region, rect.X * scale);
            Canvas.SetTop(region, rect.Y * scale);
            region.Width = rect.Width * scale;
            region.Height = rect.Height * scale;
            dimensions.Text = $"선택 영역 {rect.Width}×{rect.Height}px   /   원점 {rect.X}, {rect.Y}";
        }
        Show(selected);
        Point? start = null;
        canvas.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(canvas); canvas.CaptureMouse(); };
        canvas.MouseMove += (_, e) => { if (start is Point from) Show(ScreenImage.Selection(from, e.GetPosition(canvas), size, source)); };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (start is Point from) Show(ScreenImage.Selection(from, e.GetPosition(canvas), size, source));
            start = null;
            canvas.ReleaseMouseCapture();
        };
        canvas.LostMouseCapture += (_, _) => start = null;
        var buttons = new WrapPanel();
        bool crop = false;
        buttons.Children.Add(Btn("전체 선택", () => Show(ScreenImage.Full(source))));
        buttons.Children.Add(Btn("선택 영역 적용 및 다시 읽기", () => { crop = true; win.Close(); }, true));
        panel.Children.Add(buttons);
        panel.Children.Add(Label($"현재 첨부 · {image.Size}   /   {PixelAnalysis.Describe(pictures, index)}"));
        panel.Children.Add(Label($"{image.TextOrigin} · {image.Language}    잘못 읽힌 부분은 직접 고칠 수 있습니다."));
        var ocr = new TextBox
        {
            Text = image.Ocr,
            TextWrapping = TextWrapping.Wrap,
            Height = 102,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AcceptsReturn = true,
            Padding = new Thickness(8)
        };
        panel.Children.Add(ocr);
        var tools = new WrapPanel();
        tools.Children.Add(Btn("문자 수정 저장", () =>
        {
            pictures[index] = image with { Ocr = ocr.Text.Trim(), Language = ScreenImage.Edited };
            RenderAttachments();
            win.Close();
        }));
        tools.Children.Add(Btn("문자 복사", () => { if (ocr.Text.Length > 0) Clipboard.SetText(ocr.Text); }));
        tools.Children.Add(Btn("이미지 제거", () => { pictures.RemoveAt(index); RenderAttachments(); win.Close(); }));
        panel.Children.Add(tools);
        win.ShowDialog();
        if (!crop) return;
        await Run(async ct =>
        {
            State("선택 영역을 다시 읽는 중");
            pictures[index] = await Task.Run(() => ScreenImage.Create(image.Name, source, selected, ct), ct);
            RenderAttachments();
            State("선택 영역만 분석에 사용합니다.");
        });
    }
}
