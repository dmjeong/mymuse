using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using MyMuse;

partial class Program
{
    sealed class AdvisorModel(bool broken = false) : IInference
    {
        public int Calls { get; private set; }
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(512);
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            if (images?.Count != 2 || !turns[^1].content.Contains("검은 점") || (Calls > 0 && (images[0] == images[1] || !turns[^1].content.Contains("표시 일치 3/3"))))
                throw new Exception("missing visual review");
            Calls++;
            receive(broken ? "not a recipe" : """{"mode":1,"threshold":10,"radius":12,"minArea":12,"maxArea":0,"closeRadius":0,"openRadius":0}""");
            return Task.FromResult(TurnState.Complete);
        }
    }

    static InspectionFrame TestFrame(bool empty = false)
    {
        const int width = 180, height = 120;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                byte shade = 160;
                if (!empty)
                {
                    if (x >= 25 && x < 35 && y >= 26 && y < 36) shade = 140;
                    if (x >= 100 && x < 110 && y >= 80 && y < 90) shade = 236;
                    if (x >= 60 && x < 94 && y == x - 32) shade = 30;
                    if (x == 4 && y == 5) shade = 0;
                }
                pixels[i] = pixels[i + 1] = pixels[i + 2] = shade;
                pixels[i + 3] = 255;
            }
        return new(width, height, pixels);
    }

    static async Task InspectionTests()
    {
        using (var worker = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "native", "win-x64", "MyMuse.Inspect.exe"), "--version")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        })!)
        {
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            string version = (await worker.StandardOutput.ReadToEndAsync()).Trim();
            Assert(worker.ExitCode == 0 && version == "5.0.0" && version == InspectionEngine.OpenCvVersion,
                "bundled worker reports OpenCV 5.0.0 from the linked library");
        }
        var wide = new InspectionFrame(4800, 20, new byte[4800 * 20 * 4]);
        Assert(ScreenImage.Snapshot(wide.Bitmap()).PixelWidth == 4800, "large inspection inputs preserve 1:1 coordinates");
        var input = TestFrame();
        var blank = TestFrame(true);
        var config = Recipe.Default with { Threshold = 10 };
        using (var worker = await InspectionEngine.Start(input, blank, default))
        {
            var local = await worker.Inspect(config, default);
            Assert(local!.Regions.Length == 3 && local.Pixels == 234 && local.Mask.Count(b => b == 255) == 234,
                "real C++ OpenCV detects dark, bright, diagonal features and excludes one-pixel noise");
            var scratch = await worker.Inspect(config with { Mode = InspectMode.Scratch }, default);
            Assert(scratch!.Regions.Single().Pixels == 34, "principal-axis filter preserves a diagonal scratch");
            var reference = await worker.Inspect(config with { Mode = InspectMode.Reference }, default);
            Assert(reference!.Mask.SequenceEqual(local.Mask), "registered reference difference matches ground truth");
            var above = await worker.Inspect(config with { Mode = InspectMode.Above, Threshold = 200 }, default);
            Assert(above!.Regions.Single() == new Detection(100, 80, 10, 10, 100), "native region coordinates and pixel area");
            var below = await worker.Inspect(config with { Mode = InspectMode.Below, Threshold = 140, MaxArea = 50 }, default);
            Assert(below!.Regions.Single().Pixels == 34, "maximum area filter");
        }

        InspectionGoal goal = new(2, [new(30, 30, true), new(70, 38, true), new(105, 85, false)]);
        var start = config with { Mode = InspectMode.Dark, Threshold = 220 };
        var result = await InspectionSearch.Run(input, null, start, goal, true, null, _ => { }, default);
        Assert(result.Initial.Result.Regions.Length == 0 && result.Best.Correct == 3 && result.Best.CountError == 0 &&
            result.SelectedTrial > 1 && result.Trials <= 32, "parameter search reduces both missed points and count error");
        var again = await InspectionSearch.Run(input, null, result.Best.Result.Recipe, goal, true, null, _ => { }, default);
        Assert(again.SelectedTrial == 1, "no replacement when nothing beats the baseline");
        var noTarget = await InspectionSearch.Run(blank, null, config, new(null, []), true, null, _ => { }, default);
        Assert(noTarget.Best.Stability == 0 && noTarget.SelectedTrial == 1, "empty masks are not evidence of accuracy");
        var tiny = TestFrame(true);
        for (int y = 10; y < 12; y++)
            for (int x = 50; x < 52; x++)
                Array.Fill(tiny.Bgra, (byte)143, 4 * (y * tiny.Width + x), 3);
        var weak = await InspectionSearch.Run(tiny, null, Recipe.Default, new(1, [new(51, 10, true)]), true, null, _ => { }, default);
        Assert(weak.Best.Correct == 1 && weak.Best.Result.Pixels == 4, "joint contrast and area search recovers a faint four-pixel defect");
        var circles = TestFrame(true);
        for (int y = 0; y < circles.Height; y++)
            for (int x = 0; x < circles.Width; x++)
                if (Math.Pow(Math.Min(Math.Abs(x - 65), Math.Abs(x - 105)), 2) + Math.Pow(y - 60, 2) < 24 * 24)
                    Array.Fill(circles.Bgra, (byte)32, 4 * (y * circles.Width + x), 3);
        var split = await InspectionSearch.Run(circles, null, new(InspectMode.Below, 80, 12, 100, 0, 0),
            new(2, [new(65,60,true), new(105,60,true)]), true, null, _ => { }, default);
        Assert(split.Initial.Result.Regions.Length == 1 && split.Best.Result.Regions.Length == 2 &&
            split.Best.Result.Recipe.Mode == InspectMode.SplitBelow, "distance peaks separate two touching round components");
        var stable = await InspectionSearch.Run(input, null, start, new(null, []), true, null, _ => { }, default);
        Assert(stable.Initial.Stability == 0 && stable.Best.Stability > .98 && stable.Best.Result.Pixels > 0, "unlabeled search measures real threshold perturbations");

        var model = new AdvisorModel();
        var assisted = await InspectionSearch.Run(input, null, start, goal, true, new(model, 8192, "검은 점"), _ => { }, default);
        Assert(model.Calls == 2 && assisted.SelectedTrial == 2 && assisted.Best.Result.Recipe.Threshold == 10, "AI sees the current overlay and a measured improvement wins");
        var invalid = await InspectionSearch.Run(input, null, start, goal, true, new(new AdvisorModel(true), 8192, "검은 점"), _ => { }, default);
        Assert(invalid.Best.CountError == 0 && invalid.History.Any(s => s.Contains("제안을 적용할 수 없어")), "non-recipe response is ignored while local optimization continues");
        Assert(Rejects<InvalidDataException>(() => InspectionSearch.Parse("""{"mode":99,"threshold":10,"radius":2,"minArea":1,"maxArea":0,"closeRadius":0,"openRadius":0}""", true)) &&
            Rejects<InvalidDataException>(() => (config with { Mode = InspectMode.Reference }).Validate(false)), "invalid parameters and missing reference refused");
        using var cancel = new CancellationTokenSource();
        try
        {
            await InspectionSearch.Run(input, null, start, goal, true, null, _ => cancel.Cancel(), cancel.Token);
            throw new Exception("ignored cancellation");
        }
        catch (OperationCanceledException) { Assert(true, "inspection stops on cancellation"); }

        using var output = new MemoryStream();
        InspectionExport.Write(output, input, null, new Int32Rect(10, 20, input.Width, input.Height), goal, result);
        output.Position = 0;
        using var zip = new ZipArchive(output);
        string Read(string name) { using var reader = new StreamReader(zip.GetEntry(name)!.Open()); return reader.ReadToEnd(); }
        Assert(Read("inspection.cpp").Contains("#include <opencv2/geometry/2d.hpp>") &&
            Read("CMakeLists.txt").Contains("find_package(OpenCV 5.0.0 REQUIRED COMPONENTS core geometry imgproc imgcodecs)") &&
            System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(Read("report.json")).GetProperty("openCvVersion").GetString() == "5.0.0",
            "export records OpenCV 5.0.0 and declares its geometry dependency");
        Assert(Read("regions.csv").Contains(",25,26,35,46,10,10,100") && Read("inspection.cpp").Contains("mymuse::Mode::Dark, " + result.Best.Result.Recipe.Threshold) &&
            InspectionSearch.Parse(Read("recipe.json"), false) == result.Best.Result.Recipe && zip.GetEntry("mask.png")!.Length > 100, "C++ export embeds the winning parameters and original image coordinates");
    }

    static async Task PhotoTest(string file, string output)
    {
        var input = ScreenImage.Read(file);
        var roi = ScreenImage.Full(input);
        var photo = await ScreenImage.Create(Path.GetFileName(file), input, roi, default);
        var frame = InspectionFrame.From(photo);
        // OpenCV samples/data/smarties.png. Includes the two partial objects on the lower edge.
        InspectionGoal goal = new(14, [new(377,82,true),new(269,116,true),new(388,170,true),new(34,229,true),
            new(206,212,true),new(287,214,true),new(348,239,true),new(100,259,true),new(153,272,true),
            new(220,307,true),new(293,320,true),new(135,327,true),new(8,348,true),new(77,350,true),new(80,80,false)]);
        var run = await InspectionSearch.Run(frame, null, new(InspectMode.Below, 64, 12, 200, 0, 0), goal, true, null, _ => { }, default);
        Console.WriteLine(string.Join("\n", run.History));
        Directory.CreateDirectory(output);
        using (var zip = File.Create(Path.Combine(output, "inspection.zip"))) InspectionExport.Write(zip, frame, null, roi, goal, run);
        ZipFile.ExtractToDirectory(Path.Combine(output, "inspection.zip"), output, true);
        Assert(run.Best.Beats(run.Initial, goal) && run.Best.Correct == 15 && run.Best.CountError == 0, "measured improvement on photograph");
    }

    static async Task InspectionWindowTest(MainWindow owner, string dir)
    {
        var raw = TestFrame().Bitmap();
        var roi = new Int32Rect(10, 10, 160, 100);
        var target = await ScreenImage.Create("부품 검사.png", raw, roi, default);
        var ui = new InspectionWindow(owner, [target], 0, null, 8192, "", default);
        try
        {
            Assert(!ui.Save.IsEnabled && !ui.UseAdvisor.IsEnabled && ui.Improve.IsEnabled && ui.Original.IsEnabled,
                "inspection works without the LLM or OCR");
            ui.Count.Text = "3";
            ui.Threshold.Text = "200";
            await ui.Execute(true);
            Assert(ui.Save.IsEnabled && ui.FinalScore.Text.StartsWith("3개") && ui.Photo.Source.Width == 160 &&
                ui.Photo.Source.Height == 100 && ui.Threshold.Text != "200", "inspection window optimizes only the selected ROI");
            await Snapshot(ui, Path.Combine(dir, "inspection.png"), 1190, 760);
            ui.Source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(ui.InspectorText.Visibility == Visibility.Visible && ui.InspectorText.Text.Contains("inspectImage"),
                "C++ tab shows exportable implementation");
            ui.Mask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(ui.Viewer.Visibility == Visibility.Visible && ui.InspectorText.Visibility == Visibility.Collapsed,
                "inspection switches back to the mask");
            ui.Minimum.Text = "0";
            await ui.Execute(false);
            Assert(ui.Status.Text.Contains("최소 면적") && ui.Save.IsEnabled, "bad parameters leave previous result intact");
        }
        finally { ui.Close(); }
    }
}
