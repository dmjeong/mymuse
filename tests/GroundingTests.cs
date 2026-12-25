using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyMuse;

partial class Program
{
    static async Task GroundingTests(string dir)
    {
        string root = Directory.CreateDirectory(Path.Combine(dir, "inspection-project")).FullName;
        foreach (string name in new[] { "archive", "src" })
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            string[] lines = Enumerable.Repeat("// frame", 215).ToArray();
            lines[1] = "bool Start() { return DetectDefect(frame); }";
            lines[2] = "return DetectDefect(frame);";
            lines[3] = "DetectDefect(frame);";
            lines[100] = $"bool {name}::DetectDefect(const cv::Mat& frame) const";
            lines[101] = "{";
            lines[111] = "    auto mask = Threshold(frame);";
            lines[161] = "    return !mask.empty();";
            lines[162] = "}";
            File.WriteAllLines(Path.Combine(folder, "Inspect.cpp"), lines);
        }
        File.WriteAllLines(Path.Combine(root, "src", "영상 검사.cpp"), Enumerable.Repeat("// test", 200));
        var index = new CodeIndex(SourceLoader.Load([root], default), default);
        const string target = "src/Inspect.cpp";
        var selected = index.Rank(@"src\Inspect.cpp:112~162행 확인", "archive/Inspect.cpp:2", default);
        var method = index.Rank("DetectDefect에서 검사하는 부분", "", default);
        var qualified = index.Rank("src::DetectDefect에서", "", default);
        Assert(selected[0].Name == target && selected[0].First <= 112 && selected[0].Last >= 112 &&
            selected[1].Name == target && selected[1].Last >= 162, "Korean range and matching relative path beat duplicate filenames and OCR");
        Assert(method[0].Definitions.Contains("DetectDefect") && method[0].Text.Contains("::DetectDefect") &&
            index.Related(method[0]).Any(b => b.Text.Contains("return DetectDefect")) &&
            index.Blocks.Count(b => b.Definitions.Contains("DetectDefect")) == 2, "C++ scoped method recognized with Korean suffix, distinct from calls");
        Assert(qualified[0].Name == target && qualified[0].Text.Contains("src::DetectDefect") &&
            !index.Blocks.Any(b => b.Terms.Contains("112")), "qualified C++ method wins and display line numbers are not code terms");
        var spaced = await AnalysisPlan.Build(new ReviewModel(), new(root, 8192), @"여기 src\영상 검사.cpp:171 확인",
            index, [], [], true, false, _ => { }, default);
        Assert(spaced.Evidence.Sources[0].FileName == "src/영상 검사.cpp" &&
            spaced.Evidence.Validate("archive/영상 검사.cpp:171 [1]", TurnState.Complete).State == TurnState.InvalidReference &&
            spaced.Evidence.Validate("src/영상 검사.cpp:171 [1]", TurnState.Complete).State == TurnState.Complete &&
            spaced.Evidence.CodeLines[1] == 171, "Korean path containing spaces resolves to the selected source line");

        var image = await DetailFixture();
        Task<AnalysisPlan> Build(ScreenImage[] images, int ctx = 16384, bool deep = true, bool vision = true, CodeIndex? code = null) =>
            AnalysisPlan.Build(new ReviewModel(), new(root, ctx, Vision: vision), "src/Inspect.cpp:112~162", code, images,
                [], deep, false, _ => { }, default);
        var detail = await Build([image], code: index);
        string prompt = detail.Prompt[^1].content;
        Assert(detail.Images.Length == 5 && detail.Images[0] == image.DataUrl && detail.Coverage.Contains("확대본 4개") &&
            prompt.Contains("확대본 순서") && prompt.Contains("[2] src/Inspect.cpp") && prompt.Contains("162 |") &&
            detail.Evidence.Sources.Count(x => x.FileName.StartsWith("이미지 ")) == 1 &&
            detail.Evidence.Validate("원본 [1], 코드 [2]", TurnState.Complete).State == TurnState.Complete,
            "four overlapping details preserve image identity, selected code and citation numbers");
        foreach (string view in detail.Images.Skip(1))
        {
            using var png = new MemoryStream(Convert.FromBase64String(view.Split(',')[1]));
            var frame = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            var pixels = new int[frame.PixelWidth * frame.PixelHeight];
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, frame.PixelWidth * 4, 0);
            Assert(frame.PixelWidth == 1344 && pixels.Count(p => (p & 0xffffff) == 0xff0000) == 1 &&
                pixels.All(p => (p & 0x00ff00) == 0), "one-pixel seam mark survives in each original-resolution tile, no pixels outside ROI");
        }
        var light = await Build([image], deep: false);
        var ocr = await Build([image with { Ocr = "123" }], vision: false);
        var four = await Build([image, image, image, image], 8192);
        var small = await Build([image], 8192);
        var pair = await Build([image, image]);
        Assert(light.Images.Length == 1 && ocr.Images.Length == 0 && four.Images.Length == 4 &&
            small.Images.Length == 3 && pair.Images.Length == 6 && Engine.FormatMessages(pair.Prompt, pair.Images).Count == 2,
            "fast mode, text-only, small context and paired image detail budgets");
        Assert(new[] { four, small }.All(p => p.Prompt.Sum(t => t.content.Length) + p.Limit + 128 +
            p.Images.Length * ScreenImage.ImageBudget <= 8192), "8K precision mode keeps all original images within the token budget");
        string padding = string.Join(' ', Enumerable.Range(0, 900).Select(i => $"line{i}"));
        var log = image with { Ocr = padding + "\nFatal error src/Inspect.cpp:112 Threshold\n" + padding };
        var longOcr = await AnalysisPlan.Build(new ReviewModel(), new(root), "이 화면의 오류를 설명해 줘", index,
            [log], [], true, false, _ => { }, default);
        Assert(longOcr.Prompt[^1].content.Contains("Fatal error src/Inspect.cpp:112 Threshold") &&
            longOcr.Evidence.Sources[1].FileName == target && longOcr.Evidence.Sources[1].Text.Contains("112 |"),
            "middle of long OCR keeps the stack location and retrieves the exact source");
        Turn Check(string reply) => detail.Evidence.Validate(reply, TurnState.Complete);
        Assert(Check("src/Inspect.cpp:112~162 [2] [3]").State == TurnState.Complete &&
            Check("src/Inspect.cpp:112~162 [2]").State == TurnState.InvalidReference &&
            Check("archive/Inspect.cpp:112 [2]").State == TurnState.InvalidReference &&
            Check("src/Inspect.cpp:112 [1]\n이미지 [2]").State == TurnState.InvalidReference &&
            Check("src/Inspect.cpp:112 [2]\n~~~text\nsrc/Inspect.cpp:9999 [55]\n~~~").State == TurnState.Complete,
            "verify contiguous line ranges and same-line citations outside code fences");
        var noRetry = new ReviewModel();
        Assert((await light.CheckAnswer(noRetry, "오류 [42]", TurnState.Complete, 16384, _ => { }, default)).State == TurnState.InvalidReference &&
            (await detail.CheckAnswer(noRetry, "미완성", TurnState.Truncated, 16384, _ => { }, default)).State == TurnState.Truncated &&
            (await detail.CheckAnswer(noRetry, "정상 [1]", TurnState.Complete, 16384, _ => { }, default)).State == TurnState.Complete &&
            noRetry.Batches.Count == 0, "quick, incomplete and already supported responses do not trigger another generation");
    }

    static async Task<ScreenImage> DetailFixture()
    {
        const int w = 2624, h = 1408;
        var pixels = Enumerable.Repeat(unchecked((int)0xff00ff00), w * h).ToArray();
        for (int y = 32; y < h - 32; y++) Array.Fill(pixels, unchecked((int)0xff000000), y * w + 32, w - 64);
        pixels[h / 2 * w + w / 2] = unchecked((int)0xffff0000);
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bitmap.Freeze();
        return await ScreenImage.Create("detail.png", bitmap, new Int32Rect(32, 32, w - 64, h - 64), default);
    }
}
