using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using KeyCode = System.Windows.Input.Key;
namespace MyMuse;

public partial class MainWindow
{
    sealed record LayoutOptions(bool Light = false, double Left = 228, double Right = 0, double Image = .41, bool HideTree = false);
    LayoutOptions layout = new();
    string? layoutFile;
    bool panelHidden;
    static Visibility ShowIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
    Brush Ink(string name) => (Brush)FindResource(name);

    void InitWorkspace(string? home)
    {
        if (home != null)
        {
            layoutFile = Path.Combine(home, "workspace.json");
            try
            {
                if (File.Exists(layoutFile)) layout = JsonSerializer.Deserialize<LayoutOptions>(File.ReadAllText(layoutFile)) ?? layout;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        Width = Math.Min(1440, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(900, SystemParameters.WorkArea.Height * .94);
        ApplyTheme();
        SetupEditor();
        UpdateLayoutWidths(Width);
        Root.SizeChanged += (_, args) => UpdateLayoutWidths(args.NewSize.Width);
        RefreshCode.IsEnabled = InspectButton.IsEnabled = false;
        RenderAttachments();
        Busy(false);
    }

    void SaveLayout()
    {
        if (layoutFile == null) return;
        try { File.WriteAllText(layoutFile, JsonSerializer.Serialize(layout)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { State("화면 설정을 저장하지 못했습니다."); }
    }

    void ApplyTheme()
    {
        void Color(string key, string dark, string light)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromInvariantString("#" + (layout.Light ? light : dark))!;
            brush.Freeze();
            Resources[key] = brush;
        }
        Color("Main", "121318", "FFFFFF");
        Color("Side", "18191F", "F5F6F9");
        Color("Top", "17181D", "FBFBFD");
        Color("Pane", "1B1C23", "F7F8FB");
        Color("Field", "23242D", "FFFFFF");
        Color("Raised", "272831", "EDEEF5");
        Color("Line", "30313A", "DFE1E9");
        Color("Rollover", "16FFFFFF", "100A124A");
        Color("ScrollThumb", "484956", "C1C3CE");
        Color("Active", "322E47", "EAE6FD");
        Color("Quiet", "9B9FAD", "686B80");
        Color("Soft", "BCBECE", "515569");
        Color("Text", "E6E7EF", "2C2E3D");
        Color("Strong", "F8F8FD", "191B25");
        Color("Accent", "B4A3FF", "6243CA");
        Color("FocusBorder", "524C69", "C3B8EA");
        Color("PrimaryBg", "B39FFF", "6954D6");
        Color("OnPrimary", "1D133D", "FFFFFF");
        Color("Red", "FF9897", "AC3244");
        Color("Green", "75D5AE", "087650");
        Color("Blue", "8CC2FA", "205CA6");
        Color("Gold", "EFC379", "8A4F20");
        Color("Cyan", "79DBD9", "007477");
        Color("String", "B1D791", "307440");
        Color("Keyword", "C6A1F5", "7541B8");
        Color("Added", "1A332E", "E1F6E9");
        Color("Removed", "392129", "FCE7E9");
        ThemeButton.Content = new Glyph { Symbol = layout.Light ? "moon" : "sun" };
        ThemeButton.ToolTip = layout.Light ? "다크 테마" : "라이트 테마";
        AutomationProperties.SetName(ThemeButton, (string)ThemeButton.ToolTip);
        Editor.TextArea.SelectionBrush = Ink("FocusBorder");
        Editor.TextArea.TextView.Redraw();
    }
    void ToggleTheme(object s, RoutedEventArgs e)
    {
        layout = layout with { Light = !layout.Light };
        ApplyTheme();
        SaveLayout();
    }
    void LayoutChanged(object s, DragCompletedEventArgs e)
    {
        if (s == ImageSplitter)
            layout = layout with { Image = ImageRow.ActualHeight / Math.Max(1, CanvasHost.ActualHeight) };
        else if (s == LeftSplitter)
            layout = layout with { Left = LeftCol.ActualWidth };
        else layout = layout with { Right = RightCol.ActualWidth };
        SaveLayout();
    }
    void UpdateLayoutWidths(double width)
    {
        width = Math.Max(920, width);
        double left = layout.HideTree ? 0 : Math.Clamp(layout.Left, 175, Math.Min(420, width - 620));
        double right = panelHidden ? 0 : Math.Clamp(layout.Right > 0 ? layout.Right : width * .292, 315, Math.Min(720, width - left - 295));
        LeftCol.MinWidth = layout.HideTree ? 0 : 175;
        RightCol.MinWidth = panelHidden ? 0 : 315;
        LeftCol.Width = new GridLength(left);
        RightCol.Width = new GridLength(right);
        LeftGrip.Width = new GridLength(layout.HideTree ? 0 : 1);
        RightGrip.Width = new GridLength(panelHidden ? 0 : 1);
        Side.Visibility = LeftSplitter.Visibility = ShowIf(!layout.HideTree);
        AnalysisPane.Visibility = RightSplitter.Visibility = ShowIf(!panelHidden);
        OpenProject.Visibility = ShowIf(width >= 1110);
        Gpu.MaxWidth = width < 1130 ? 130 : 250;
        Editor.FontSize = width < 1180 ? 15 : 16.5;
    }
    void WorkspaceSize(object sender, SizeChangedEventArgs e)
    {
        if (Root != null) UpdateLayoutWidths(e.NewSize.Width);
    }
    void ToggleFiles(object s, RoutedEventArgs e)
    {
        layout = layout with { HideTree = !layout.HideTree };
        UpdateLayoutWidths(Root.ActualWidth);
        SaveLayout();
    }
    void ToggleAgent(object s, RoutedEventArgs e)
    {
        if (cancel != null && !panelHidden) { State("중지 버튼을 사용할 수 있도록 분석 창을 유지합니다."); return; }
        panelHidden = !panelHidden;
        UpdateLayoutWidths(Root.ActualWidth);
        if (!panelHidden) Input.Focus();
    }
    void ShowAgent()
    {
        if (panelHidden) ToggleAgent(this, null!);
    }
    void MinimizeWindow(object s, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void CloseWindow(object s, RoutedEventArgs e) => Close();
    void MaximizeWindow(object s, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void WindowChanged(object? s, EventArgs e)
    {
        if (Root == null) return;
        bool maximized = WindowState == WindowState.Maximized;
        Root.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        MaximizeButton.Content = new Glyph { Symbol = maximized ? "restore" : "max" };
        MaximizeButton.ToolTip = maximized ? "이전 크기" : "최대화";
    }
    void WindowKey(object s, KeyEventArgs e)
    {
        if (e.IsRepeat) return;
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case KeyCode.B: ToggleFiles(s, e); break;
                case KeyCode.L: ToggleAgent(s, e); break;
                case KeyCode.K when cancel == null: PaletteClick(s, e); break;
                case KeyCode.N when cancel == null: NewChat(s, e); break;
                case KeyCode.W when cancel == null && activeFile != null: CloseTab(activeFile); break;
                case KeyCode.V: PasteImage(s, e); return;
                default: return;
            }
            e.Handled = true;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == KeyCode.L && cancel == null)
        {
            AskSelection(s, e); e.Handled = true;
        }
        if (e.Key == KeyCode.Escape && proposal != null && cancel == null) { CancelReview(s, e); e.Handled = true; }
    }
    void InputChanged(object sender, TextChangedEventArgs e)
    {
        if (Placeholder != null) Placeholder.Visibility = ShowIf(Input.Text.Length == 0);
    }
    void ShowHelp(object s, RoutedEventArgs e) => Info(
        "Ctrl+K   파일 및 명령 검색\nCtrl+B   탐색기 열기 · 닫기\nCtrl+L   분석 창 열기 · 닫기\nCtrl+Shift+L   선택한 코드 위치로 질문\nCtrl+V   화면 붙여넣기\nCtrl+W   현재 코드 탭 닫기\nCtrl+N   새 대화\n\n경계선을 끌면 창 크기를 바꿀 수 있습니다. 탭을 닫아도 파일은 분석 대상에 남습니다. 첨부를 제거하려면 입력창 위의 ×를 누르세요.\n\n답변 아래의 근거를 누르면 관련 코드, 이미지 또는 문서 원문으로 이동합니다.");
    static void Menu(object anchor, params (string label, RoutedEventHandler run)[] choices)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Bottom, PlacementTarget = (UIElement)anchor };
        foreach (var (label, run) in choices)
        {
            var item = new MenuItem { Header = label, Padding = new Thickness(9, 6, 9, 6) };
            item.Click += run;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    void AddMenu(object s, RoutedEventArgs e) => Menu(s, ("프로젝트 폴더", PickFolder), ("코드 파일", PickCode), ("이미지", Picture), ("문서", Docs));
    void ChatMenu(object s, RoutedEventArgs e) => Menu(s, ("제목 변경", Rename), ("Markdown 내보내기", Export), ("대화 삭제", Delete));
    void ModeMenu(object s, RoutedEventArgs e)
    {
        if (pictures.Count == 0 && codeIndex == null) { Settings(s, e); return; }
        AnalysisModes.Visibility = ShowIf(!AnalysisModes.IsVisible);
    }
    void ModeChanged(object s, RoutedEventArgs e)
    {
        bool all = ReviewAll.IsChecked == true && codeIndex != null;
        bool deep = HighEffort.IsChecked == true;
        ModeName.Text = codeIndex == null && pictures.Count == 0 ? docs.Length > 0 ? "문서 분석" : "일반 대화"
            : all ? deep ? "전체 · 정밀" : "전체 검토" : deep ? "정밀 분석" : "빠른 분석";
        Mode.ToolTip = codeIndex == null && pictures.Count == 0 ? "모델 및 설정" : "분석 모드 선택";
    }
    void InspectCodeClick(object s, RoutedEventArgs e) => InspectCode();
    async void RefreshSources(object s, RoutedEventArgs e)
    {
        if (codeIndex != null) await AddFiles(codeIndex.Selection.Entries, true);
    }
}
