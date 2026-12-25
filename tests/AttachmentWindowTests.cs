using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyMuse;

partial class Program
{
    sealed class MixedModel : IInference
    {
        public bool Received { get; private set; }
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(200);
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            Received = deep && images?.Count == 2 && turns.Last().content.Contains("CalculateTotal") && turns.Last().content.Contains("#FF0000");
            receive("화면 [1] [2]와 코드 [3]를 비교했습니다.");
            return Task.FromResult(TurnState.Complete);
        }
    }

    sealed class PartialModel : IInference
    {
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(turns.Sum(t => t.content.Length));
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            receive(images == null ? "invalid [99999]" : "일부를 확인했습니다. [1]\n~~~cpp\nbroken();\n~~~");
            return Task.FromResult(TurnState.Complete);
        }
    }

    static void AttachmentWindowTests(string dir, ScreenImage[] screens)
    {
        string home = Directory.CreateDirectory(Path.Combine(dir, "ui-mixed")).FullName;
        Configuration.Commit(Path.Combine(home, "settings.json"), new Options(home, 16384, Vision: true));
        string source = Path.Combine(home, "OrderService.cs");
        File.WriteAllText(source, "public class OrderService { public int CalculateTotal() => 404; }");
        string[] pictures = screens.Select(s =>
        {
            var path = Path.Combine(home, s.Name);
            File.WriteAllBytes(path, Convert.FromBase64String(s.DataUrl.Split(',')[1]));
            return path;
        }).ToArray();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            using var ui = new MainWindow(home);
            var frame = new DispatcherFrame();
            Exception? error = null;
            async void Test()
            {
                try
                {
                    string textHome = Directory.CreateDirectory(Path.Combine(dir, "ui-text-only")).FullName;
                    using (var textOnly = new MainWindow(textHome))
                    {
                        await textOnly.AddFiles([pictures[0]]);
                        Assert(textOnly.EnableVision.Visibility == Visibility.Visible && textOnly.ImageMode.Text.Contains("글자만 전달") &&
                            textOnly.Compare.Visibility == Visibility.Collapsed, "default attachment UI distinguishes OCR and offers direct image setup");
                        await Snapshot(textOnly, Path.Combine(dir, "ocr-only.png"), 1120, 770);
                        textOnly.ClearButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        string path = Path.Combine(textHome, "long.cpp");
                        File.WriteAllLines(path, Enumerable.Range(0, 800).Select(i => $"int fn_{i}() {{ return {i}; }}"));
                        await textOnly.AddFiles([path]);
                        textOnly.ReviewAll.IsChecked = true;
                        await textOnly.Answer(new PartialModel(), "review", _ => false, default);
                        var saved = new History(Path.Combine(textHome, "history.db"));
                        var stored = saved.Load(saved.ListTitles().Single().Id).Turns.Last();
                        var result = textOnly.Log.Children.OfType<StackPanel>().Last();
                        Assert(stored.State == TurnState.PartialReview && Conversation.Draft(stored) == null &&
                            textOnly.Log.Children.OfType<TextBlock>().Any(b => b.Text.Contains("부분 검토")) &&
                            result.Children.OfType<WrapPanel>().Any() && !result.Children.OfType<Button>().Any(),
                            "WPF partial review warns, preserves source links and never offers a patch, including after reload");
                    }
                    await ui.AddFiles([source, pictures[0]]);
                    await ui.AddFiles([pictures[1]]);
                    Assert(ui.EnableVision.Visibility == Visibility.Collapsed && ui.ImageMode.Text.Contains("이미지 직접 분석"),
                        "vision attachment UI identifies actual pixel input");
                    await InspectionWindowTest(ui, dir);
                    var bar = (WrapPanel)ui.FindName("AttachmentList");
                    Assert(bar.Children.Count == 3 && ((TextBlock)ui.FindName("Files")).Text.Contains("2장"), "WPF adding an image retains code and previous image");
                    Assert(ui.HighEffort.IsChecked == true && ui.ModeName.Text == "정밀 분석", "new attachment defaults to high effort");
                    ((TextBox)ui.FindName("Input")).Text = "화면에 표시된 오류와 관련된 코드 위치를 찾아 줘.";
                    var grid = (Grid)ui.Content;
                    grid.Background = ui.Background;
                    grid.Measure(new Size(1120, 770));
                    grid.Arrange(new Rect(0, 0, 1120, 770));
                    grid.UpdateLayout();
                    var shot = new RenderTargetBitmap(1120, 770, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(grid);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(shot));
                    using (var image = File.Create(Path.Combine(dir, "analysis.png"))) png.Save(image);
                    ui.PairButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert(ui.PictureGrid.Children.Count == 2 && ui.PictureGrid.Columns == 2, "side by side compares both images");
                    ui.PinButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert(ui.ImageHost.Visibility == Visibility.Collapsed && ui.CodeHost.Visibility == Visibility.Visible, "hide image restores full code pane");
                    var model = new MixedModel();
                    await ui.Answer(model, "화면 관련 코드", _ => false, default);
                    var history = new History(Path.Combine(home, "history.db"));
                    var turn = history.Load(history.ListTitles().Single().Id).Turns.Last();
                    Assert(model.Received && turn.Scope == "analysis" && turn.State == TurnState.Complete && turn.Note!.Contains("OrderService.cs") && turn.Note.Contains("#FF0000") && turn.Note.Contains("#0000FF"),
                        "WPF sends deep mixed request and saves mapped evidence");
                    var tools = (WrapPanel)ui.FindName("Tools");
                    tools.Children.OfType<Button>().Single(b => b.Content.ToString() == "비우기").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert(bar.Children.Count == 0 && ((Border)ui.FindName("Attachments")).Visibility == Visibility.Collapsed, "WPF clear removes mixed inputs");
                    await WorkspaceTests(dir);
                }
                catch (Exception ex) { error = ex; }
                finally { frame.Continue = false; }
            }
            ui.Dispatcher.BeginInvoke(Test);
            Dispatcher.PushFrame(frame);
            if (error != null) throw new InvalidOperationException("mixed WPF test failed", error);
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }
}
