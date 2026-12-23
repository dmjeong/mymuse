using Microsoft.Win32;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace MyMuse;

internal partial class InspectionWindow : Window
{
    readonly ScreenImage target;
    readonly ScreenImage[] references;
    readonly IInference? model;
    readonly int context;
    readonly CancellationToken lifetime;
    readonly List<SamplePoint> points = [];
    readonly BitmapSource original;
    ScreenImage? reference;
    InspectMode mode;
    CancellationTokenSource? running;
    bool actual, closing;
    sealed record Completed(InspectionFrame Frame, InspectionFrame? Reference, InspectionGoal Goal, InspectionRun Run);
    Completed? completed;

    internal InspectionWindow(MainWindow owner, IReadOnlyList<ScreenImage> pictures, int index,
        IInference? model, int context, string instruction, CancellationToken lifetime)
    {
        target = pictures[index];
        this.model = model;
        this.context = context;
        this.lifetime = lifetime;
        references = pictures.Where((image, i) => i != index && image.Region.Width == target.Region.Width &&
            image.Region.Height == target.Region.Height).ToArray();
        original = new CroppedBitmap(target.Original, target.Region);
        original.Freeze();
        InitializeComponent();
        Title = $"OpenCV {InspectionEngine.OpenCvVersion} 검사 · MyMuse";
        Resources.MergedDictionaries.Add(owner.Resources);
        if (owner.IsVisible) Owner = owner;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * .96);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * .95);
        FileTitle.Text = $"{target.Name}    /    {target.Size}    /    원점 {target.Region.X}, {target.Region.Y}";
        Instruction.Text = string.IsNullOrWhiteSpace(instruction) ? "표면의 얼룩, 이물과 긁힘을 찾아 줘." : instruction[..Math.Min(700, instruction.Length)];
        UseAdvisor.IsChecked = UseAdvisor.IsEnabled = model != null;
        AdvisorChanged(this, null!);
        Apply(Recipe.Default);
        UpdateReference();
        ShowPage(Original);
        GoalChanged(this, null!);
        Status.Text = $"선택한 영역을 로컬 C++ OpenCV {InspectionEngine.OpenCvVersion} 엔진으로 검사합니다. 원본은 변경되지 않습니다.";
        foreach (var field in new[] { Threshold, Radius, Minimum, Maximum, Opening, ClosingRadius, Count, Instruction })
            field.TextChanged += (_, _) => Changed();
    }

    static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    void Changed()
    {
        if (completed != null && running == null)
            Status.Text = "조건이 바뀌었습니다. 다시 실행하기 전까지 결과와 저장 파일은 직전 검사 기준입니다.";
    }

    void UpdateReference()
    {
        ReferenceButton.IsEnabled = references.Length > 0;
        ReferenceTitle.Text = reference == null ? references.Length > 0 ? "정상 영상 선택 (선택 사항)" : "같은 크기의 정상 영상 없음" : "정상 · " + reference.Name;
        ReferenceButton.Visibility = ShowIf(references.Length > 0 || mode == InspectMode.Reference);
        ReferenceTitle.ToolTip = "같은 크기로 정렬된 정상 이미지를 함께 첨부하세요. 차이 검사에서 사용합니다.";
    }

    void ChooseMode(InspectMode value)
    {
        mode = value;
        UpdateReference();
        MethodName.Text = Recipe.Labels[(int)mode];
        Radius.IsEnabled = (Recipe.Default with { Mode = mode }).UsesRadius;
        MethodHelp.Text = mode switch
        {
            InspectMode.Reference when references.Length == 0 => "검사 창을 닫고 같은 크기의 정상 이미지를 함께 첨부하세요.",
            InspectMode.Reference => "두 영상의 같은 위치에서 밝기 차이를 구합니다. 촬영 위치와 배율을 맞춰 주세요.",
            InspectMode.Above => "밝기가 임계값보다 높은 영역을 검출합니다.",
            InspectMode.Below => "밝기가 임계값 이하인 영역을 검출합니다.",
            InspectMode.Scratch => "주축 방향으로 긴 결함을 검출합니다. 대각선도 포함합니다.",
            InspectMode.SplitAbove or InspectMode.SplitBelow => "중심까지의 거리를 이용해 붙은 원형 물체를 분리합니다. 반경은 물체 반지름보다 작게 설정하세요.",
            _ => "주변과 밝기 차이가 큰 곳을 찾습니다. 반경은 결함 폭의 절반보다 크게 설정하세요."
        };
        Changed();
    }

    void Apply(Recipe p)
    {
        ChooseMode(p.Mode);
        Threshold.Text = p.Threshold.ToString(CultureInfo.InvariantCulture);
        Radius.Text = p.Radius.ToString(CultureInfo.InvariantCulture);
        Minimum.Text = p.MinArea.ToString(CultureInfo.InvariantCulture);
        Maximum.Text = p.MaxArea.ToString(CultureInfo.InvariantCulture);
        Opening.Text = p.OpenRadius.ToString(CultureInfo.InvariantCulture);
        ClosingRadius.Text = p.CloseRadius.ToString(CultureInfo.InvariantCulture);
    }

    static void Select(Button button, IEnumerable<string> options, int selected, Action<int> choose)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, MinWidth = button.ActualWidth };
        foreach (var (name, index) in options.Select((item, i) => (item, i)))
        {
            var item = new MenuItem { Header = name, IsChecked = index == selected, Padding = new Thickness(7, 6, 7, 6) };
            item.Click += (_, _) => choose(index);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void SelectMethod(object s, RoutedEventArgs e) => Select(Method, Recipe.Labels, (int)mode, i => ChooseMode((InspectMode)i));
    void SelectReference(object s, RoutedEventArgs e) => Select(ReferenceButton, references.Select(r => r.Name).Prepend("선택 안 함"),
        reference == null ? 0 : Array.IndexOf(references, reference) + 1, i =>
        {
            reference = i == 0 ? null : references[i - 1];
            UpdateReference();
            if (reference != null) ChooseMode(InspectMode.Reference);
            else if (mode == InspectMode.Reference) ChooseMode(InspectMode.Local);
            Changed();
        });

    void GoalChanged(object s, TextChangedEventArgs e)
    {
        if (GoalHelp == null) return;
        GoalHelp.Text = points.Count > 0 || Count.Text.Trim().Length > 0
            ? "표시한 점과 목표 개수 중 어느 쪽도 나빠지지 않고 한 가지 이상 개선된 조건만 채택합니다."
            : "기준을 비워 두면 임계값 ±4에서 검출 영역의 겹침을 비교합니다. 안정성은 정확도를 뜻하지 않습니다.";
    }

    void AdvisorChanged(object s, RoutedEventArgs e)
    {
        if (Instruction == null) return;
        bool enabled = UseAdvisor.IsChecked == true;
        Instruction.Visibility = ShowIf(enabled);
        AdvisorHint.Text = enabled ? "자동 개선 시 원본과 검출 결과를 로컬 모델에 보여주고 추천 조건을 실제로 검사합니다."
            : model == null ? "OpenCV만 사용 중입니다. AI 제안은 이미지 입력을 켜고 모델을 시작한 뒤 이용하세요."
            : "현재 조건을 기준으로 OpenCV가 자동 탐색합니다.";
    }

    void PageClick(object sender, RoutedEventArgs e) => ShowPage((Button)sender);
    void ShowPage(Button button)
    {
        foreach (var tab in Pages.Children.OfType<Button>())
        {
            tab.IsEnabled = tab == Original || completed != null;
            tab.SetResourceReference(BackgroundProperty, tab == button ? "Active" : "Main");
            tab.SetResourceReference(ForegroundProperty, tab == button ? "Accent" : "Soft");
        }
        bool text = button == Trials || button == Source;
        InspectorText.Visibility = ShowIf(text);
        Viewer.Visibility = Fit.Visibility = ShowIf(!text);
        if (button == Original || completed == null) Photo.Source = original;
        else
        {
            var frame = completed.Frame;
            var run = completed.Run;
            var result = run.Best.Result;
            if (button == Source) InspectorText.Text = InspectionExport.Source(result.Recipe);
            else if (button == Trials) InspectorText.Text = string.Join("\n\n", run.History);
            else if (button == Mask) Photo.Source = frame.Bitmap(result.Mask, true);
            else Photo.Source = frame.Overlay(button == Before ? run.Initial.Result : result);
            if (text) InspectorText.ScrollToHome();
        }
        ResizeImage();
    }

    void ToggleZoom(object sender, RoutedEventArgs e)
    {
        actual = !actual;
        Fit.Content = actual ? "맞춤" : "실제 크기";
        ResizeImage();
    }
    void ViewerSizeChanged(object sender, SizeChangedEventArgs e) => ResizeImage();
    void ResizeImage()
    {
        double scale = actual ? 1 : Math.Max(.001, Math.Min((Viewer.ActualWidth - 4) / original.PixelWidth, (Viewer.ActualHeight - 4) / original.PixelHeight));
        RenderOptions.SetBitmapScalingMode(Photo, scale >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        Surface.Width = original.PixelWidth * scale;
        Surface.Height = original.PixelHeight * scale;
        DrawPoints();
    }

    void PlacePoint(object sender, MouseButtonEventArgs e)
    {
        if (running != null || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        var pos = e.GetPosition(Surface);
        int x = (int)(pos.X * original.PixelWidth / Surface.ActualWidth);
        int y = (int)(pos.Y * original.PixelHeight / Surface.ActualHeight);
        if (x < 0 || y < 0 || x >= original.PixelWidth || y >= original.PixelHeight) return;
        var old = points.FindLast(p => Math.Abs(p.X - x) * Surface.Width / original.PixelWidth < 6 &&
            Math.Abs(p.Y - y) * Surface.Height / original.PixelHeight < 6);
        if (old != null) points.Remove(old);
        else if (points.Count < 100) points.Add(new(x, y, e.ChangedButton == MouseButton.Left));
        else { Status.Text = "최대 100개까지 표시할 수 있습니다."; return; }
        DrawPoints();
        Changed();
        e.Handled = true;
    }
    void RemovePoints(object s, RoutedEventArgs e) { points.Clear(); DrawPoints(); Changed(); }
    void DrawPoints()
    {
        Markers.Children.Clear();
        foreach (var point in points)
        {
            var dot = new Ellipse
            {
                Width = 14, Height = 14, Stroke = point.Defect ? Brushes.LimeGreen : Brushes.DodgerBlue,
                StrokeThickness = 3, Fill = Brushes.Transparent
            };
            Canvas.SetLeft(dot, (point.X + .5) * Surface.Width / original.PixelWidth - 7);
            Canvas.SetTop(dot, (point.Y + .5) * Surface.Height / original.PixelHeight - 7);
            Markers.Children.Add(dot);
        }
        PointHint.Text = $"왼쪽 클릭  검출 {points.Count(p => p.Defect)}    /    오른쪽 클릭  제외 {points.Count(p => !p.Defect)}    ·    다시 클릭하면 삭제";
        ClearMarks.IsEnabled = points.Count > 0 && running == null;
        GoalChanged(this, null!);
    }

    void Busy(bool active)
    {
        Actions.Visibility = ShowIf(!active);
        Stop.Visibility = ShowIf(active);
        Save.IsEnabled = !active && completed != null;
        SettingsPane.IsEnabled = !active;
        ClearMarks.IsEnabled = !active && points.Count > 0;
    }

    static int Number(TextBox field)
    {
        if (int.TryParse(field.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return value;
        field.Focus();
        throw new InvalidDataException("숫자 입력란에는 0 이상의 정수를 입력하세요.");
    }

    async void StartInspection(object sender, RoutedEventArgs e) => await Execute(sender == Improve);
    internal async Task Execute(bool optimize)
    {
        if (running != null) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        running = cts;
        try
        {
            var config = new Recipe(mode, Number(Threshold), Number(Radius), Number(Minimum), Number(Maximum), Number(ClosingRadius), Number(Opening));
            config.Validate(reference != null);
            var goal = new InspectionGoal(string.IsNullOrWhiteSpace(Count.Text) ? null : Number(Count), points.ToArray());
            var advisor = optimize && model != null && UseAdvisor.IsChecked == true ? new VisionAdvisor(model, context, Instruction.Text) : null;
            Busy(true);
            Status.Text = "검사 영역 준비 중";
            var progress = new Progress<string>(text => { if (running == cts && !cts.IsCancellationRequested) Status.Text = text; });
            var selected = reference;
            var result = await Task.Run(async () =>
            {
                var frame = InspectionFrame.From(target);
                var normal = selected == null ? null : InspectionFrame.From(selected);
                var run = await InspectionSearch.Run(frame, normal, config, goal, optimize, advisor, ((IProgress<string>)progress).Report, cts.Token);
                return new Completed(frame, normal, goal, run);
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            completed = result;
            var run = result.Run;
            Apply(run.Best.Result.Recipe);
            InitialScore.Text = run.Initial.Summary(goal);
            InitialConfig.Text = run.Initial.Result.Recipe.Label;
            FinalScore.Text = run.Best.Summary(goal);
            FinalConfig.Text = run.Best.Result.Recipe.Label;
            Winner.Text = optimize ? $"{run.Trials}회 중 {run.SelectedTrial}차 선택" : "검사 결과";
            ShowPage(After);
            string change = !optimize ? "검사 완료" : run.SelectedTrial == 1 ? "더 나은 조건이 없어 초기 설정을 유지했습니다." : "개선된 조건을 적용했습니다.";
            bool fallback = run.History.Any(item => item.Contains("제안을 적용할 수 없어", StringComparison.Ordinal));
            Status.Text = (fallback ? "AI 응답을 사용할 수 없어 OpenCV 탐색을 계속했습니다. " : "") + change + "   /   빨강은 검출 영역, 노랑은 외곽 상자입니다.";
        }
        catch (OperationCanceledException) { Status.Text = "검사를 중지했습니다."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            running = null;
            Busy(false);
            if (closing) Close();
        }
    }

    void Cancel(object s, RoutedEventArgs e) => running?.Cancel();
    void WindowClosing(object? s, CancelEventArgs e)
    {
        if (running == null) return;
        e.Cancel = true;
        closing = true;
        running.Cancel();
    }

    void Import(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "검사 조건 열기", Filter = "검사 조건|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 10000) throw new InvalidDataException("조건 파일이 너무 큽니다.");
            Apply(InspectionSearch.Parse(File.ReadAllText(dialog.FileName), reference != null));
            Status.Text = "조건을 불러왔습니다. 검사 실행으로 확인하세요.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    async void Export(object s, RoutedEventArgs e)
    {
        if (completed is not Completed snapshot || running != null) return;
        var dialog = new SaveFileDialog
        {
            Title = "입력 이미지, 검사 결과, C++ 소스 묶음 저장", Filter = "검사 결과|*.zip",
            FileName = Path.GetFileNameWithoutExtension(target.Name) + "-inspection.zip"
        };
        if (dialog.ShowDialog(this) != true) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        running = cts;
        Busy(true);
        Status.Text = "검사 결과와 C++ 소스 저장 중";
        string temp = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await Task.Run(() =>
            {
                using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
                InspectionExport.Write(stream, snapshot.Frame, snapshot.Reference, target.Region, snapshot.Goal, snapshot.Run);
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            File.Move(temp, dialog.FileName, true);
            Status.Text = "저장 완료 · " + dialog.FileName;
        }
        catch (OperationCanceledException) { Status.Text = "저장을 중지했습니다."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            running = null;
            Busy(false);
            if (closing) Close();
        }
    }
}
