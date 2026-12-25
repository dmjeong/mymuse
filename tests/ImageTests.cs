using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyMuse;

partial class Program
{
    static ScreenImage CreateScreen(string dir, bool second)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 800, 400));
            drawing.DrawRectangle(second ? Brushes.Blue : Brushes.Red, null, new Rect(0, 155, 800, 245));
            drawing.DrawText(new FormattedText(second ? "OrderService.cs:42" : "ERROR 404", System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Arial"), 65, Brushes.Black, 1), new Point(40, 40));
        }
        var bitmap = new RenderTargetBitmap(800, 400, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var name = second ? "after.png" : "before.png";
        var path = Path.Combine(dir, name);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) png.Save(file);
        var frozen = ScreenImage.Read(path);
        File.Delete(path);
        return Task.Run(() => ScreenImage.Create(name, frozen, ScreenImage.Full(frozen), default)).GetAwaiter().GetResult();
    }

    static async Task VisionServer(string folder, string exe, ScreenImage[] screens)
    {
        string root = Path.Combine(folder, "vision-test");
        var model = Path.Combine(root, "SmolVLM-256M-Instruct-Q8_0.gguf");
        if (!File.Exists(model)) return;
        string projector = Path.Combine(root, "mmproj-SmolVLM-256M-Instruct-Q8_0.gguf");
        await Assets.Verify(model, "2a31195d3769c0b0fd0a4906201666108834848db768af11de1d2cef7cd35e65", default);
        await Assets.Verify(projector, "7e943f7c53f0382a6fc41b6ee0c2def63ba4fded9ab8ed039cc9e2ab905e0edd", default);
        using var engine = new Engine();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        var visionOptions = new Options(folder, 16384, Vision: true, Cpu: true);
        await engine.Start(exe, model, visionOptions, ct, projector);
        Assert(engine.Ready, "vision projector initialized");
        var crop = await ScreenImage.Create("plain.png", screens[0].Original, new Int32Rect(0, 200, 800, 200), ct);
        var color = new StringBuilder();
        var direct = await engine.Stream([new("user", "What color is this image? Answer in one word.")],
            [crop.DataUrl], s => color.Append(s), ct, 30);
        Console.WriteLine($"PIXELS {direct} {color}");
        Assert(color.Length > 0 && direct is TurnState.Complete or TurnState.Truncated, "live text-free image without OCR or measurements");
        foreach (int n in new[] { 1, 2 })
        {
            var response = new StringBuilder();
            var end = await engine.Stream([new("user", n == 1 ? "What color is the large rectangle?" : "What are the colors of the two rectangles?")],
                screens.Take(n).Select(x => x.DataUrl).ToList(), s => response.Append(s), ct, 60);
            Console.WriteLine($"VISION {n} {end} {response}");
            Assert(response.Length > 0 && end is TurnState.Complete or TurnState.Truncated, "live vision response with " + n + " image(s)");
        }
        var rootCode = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(exe)!, "vision-mixed")).FullName;
        var source = Path.Combine(rootCode, "OrderService.cs");
        File.WriteAllText(source, "public class OrderService { public int Load() => 404; }");
        var catalog = new CodeIndex(SourceLoader.Load([source], ct), ct);
        var review = await AnalysisPlan.Build(engine, new(folder, 8192, Vision: true), "What is the main color of each image according to the measurements?",
            catalog, screens, [], false, false, _ => { }, ct);
        var mixed = new StringBuilder();
        var state = await engine.Stream(review.Prompt, review.Images, s => mixed.Append(s), ct, 320);
        Console.WriteLine($"MIXED {state} {mixed}");
        Assert(mixed.Length > 0 && review.Prompt.Last().content.Contains("OrderService") && review.Images.Length == 2, "live mixed code and images request");
        var detailed = await AnalysisPlan.Build(engine, visionOptions, "What is the background color of the original image?",
            catalog, [await DetailFixture()], [], true, false, _ => { }, ct);
        var detailText = new StringBuilder();
        var detailState = await engine.Stream(detailed.Prompt, detailed.Images, s => detailText.Append(s), ct, 30, detailed.Deep);
        Console.WriteLine($"DETAIL {detailState} {detailText}");
        Assert(detailed.Images.Length == 5 && detailText.Length > 0 && detailState is TurnState.Complete or TurnState.Truncated,
            "live high-effort request with source code, overview and four details");
        var assisted = await InspectionSearch.Run(TestFrame(), null, Recipe.Default, new(3, []), true,
            new(engine, 8192, "Find the three marks on a gray background."), _ => { }, ct);
        foreach (var line in assisted.History.Where(s => s.Contains("Glimmer"))) Console.WriteLine("INSPECT " + line);
        Assert(assisted.Best.Result.Regions.Length == 3 && assisted.History.Any(s => s.Contains("Glimmer") && !s.Contains("적용할 수 없어")),
            "live vision model proposes structured parameters and OpenCV evaluates the result");
        var text = new StringBuilder();
        await engine.Stream([new("user", "Describe a tree.")], null, s => text.Append(s), ct, 12);
        Assert(text.Length > 0, "return to text chat after vision");
    }
}
