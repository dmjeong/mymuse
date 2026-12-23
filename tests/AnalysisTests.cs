using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using MyMuse;

partial class Program
{
    static string Project(string dir)
    {
        string root = Directory.CreateDirectory(Path.Combine(dir, "store")).FullName;
        string[] dirs = ["src", "ui", "node_modules", ".git", "out", "private"];
        foreach (var d in dirs) Directory.CreateDirectory(Path.Combine(root, d));
        void Put(string name, string value) => File.WriteAllText(Path.Combine(root, name), value);
        Put("src/OrderService.cs", "public class OrderService {\n" + string.Concat(Enumerable.Repeat("    // item\n", 40)) +
            "    public int CalculateTotal(int units) => units * 300;\n}");
        Put("ui/OrderView.cs", "public class OrderView {\n    public int Render() => new OrderService().CalculateTotal(4);\n}");
        Put("src/format.py", "def format_label(count):\n    return str(count)");
        Put("ui/view.ts", "export function showInvoice() { return 'invoice'; }");
        Put("src/Broken.cs", "class Bad { int count = ; }");
        Put(".gitignore", "private/\n**/local*.cs\n");
        foreach (string p in new[] { ".git/copy.cs", "node_modules/module.js", "out/generated.cs", "private/data.cs", "src/localdata.cs",
            "credentials.json", "secrets.yaml", ".env", "ui/bundle.min.js" }) Put(p, "do-not-load");
        Put("ui/binary.ts", "x\0y");
        Put("src/large.cpp", new string('x', 524289));
        return root;
    }

    sealed class ReviewModel(Func<int, string, (string Text, TurnState State)>? generate = null) : IInference
    {
        public List<string> Batches { get; } = [];
        public List<int> Limits { get; } = [];
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(turns.Sum(t => t.content.Length));
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            ct.ThrowIfCancellationRequested();
            var body = turns[^1].content;
            Batches.Add(body);
            Limits.Add(limit);
            string id = Regex.Match(body, @"\[\d+\]").Value;
            if (images != null || deep || !turns[0].content.Contains(id) || turns.Sum(t => t.content.Length) + limit + 128 > 8192)
                throw new Exception("invalid review budget, IDs or image placement");
            var (text, state) = generate?.Invoke(Batches.Count, id) ?? ("검토 결과 " + id, TurnState.Complete);
            receive(text);
            return Task.FromResult(state);
        }
    }

    // Fixed Windows-949 bytes for 한글똠. The last syllable is outside the EUC-KR subset.
    static byte[] LegacyCpp() =>
        [.. "int Total() { return 1; }\r\n// "u8, 0xC7, 0xD1, 0xB1, 0xDB, 0x8C, 0x63, .. "\r\n"u8];

    static async Task KoreanSources(string dir)
    {
        string root = Directory.CreateDirectory(Path.Combine(dir, "한글 소스")).FullName;
        string path = Path.Combine(root, "주문.Cpp");
        var bytes = LegacyCpp();
        File.WriteAllBytes(path, bytes);
        var imported = SourceLoader.Load([root, path], default);
        var file = imported.Files.Single();
        Assert(imported.Skipped == 0 && file.EncodingName == "CP949" && file.Lines[1] == "// 한글똠",
            "Korean CP949 C++ source and overlapping folder selection");
        var plan = await AnalysisPlan.Build(new ReviewModel(), new Options(root), "주문.Cpp:2 한글똠", new CodeIndex(imported, default),
            [], [], false, false, _ => { }, default);
        Assert(plan.Prompt.Last().content.Contains("2 | // 한글똠") && File.ReadAllBytes(path).SequenceEqual(bytes),
            "Korean C++ lines reach the analysis prompt with original bytes intact");
        plan.Evidence.EnsureCurrent(default);

        foreach (Encoding codec in new Encoding[] { new UTF8Encoding(false), Encoding.UTF8, Encoding.Unicode,
            Encoding.BigEndianUnicode, Encoding.UTF32, new UTF32Encoding(true, true) })
        {
            File.WriteAllText(path, "// 한글 🌐", codec);
            var unicode = SourceLoader.Load([path], default).Files.Single();
            Assert(unicode.Lines.Single() == "// 한글 🌐" && unicode.EncodingName.StartsWith("UTF-", StringComparison.Ordinal),
                $"Korean Unicode source {codec.WebName} with {codec.Preamble.Length} BOM bytes");
        }
        Assert(Rejects<IOException>(() => plan.Evidence.EnsureCurrent(default)), "Korean source change invalidates original evidence");
        string invalid = Path.Combine(root, "invalid.cpp");
        File.WriteAllBytes(invalid, [0x2F, 0x2F, 0x81]);
        try
        {
            SourceLoader.Load([invalid], default);
            throw new Exception("malformed CP949 accepted");
        }
        catch (IOException error)
        {
            Assert(error.Message.Contains("invalid.cpp") && error.Message.Contains("인코딩"), "invalid encoding identifies the source");
        }
        File.WriteAllBytes(invalid, [.. Encoding.UTF8.Preamble, .. bytes]);
        File.WriteAllBytes(Path.Combine(root, "binary.cpp"), [.. bytes, 0]);
        File.WriteAllBytes(Path.Combine(root, "key.cpp"), [.. bytes, .. "-----BEGIN PRIVATE KEY-----"u8]);
        var batch = SourceLoader.Load([root], default);
        Assert(batch.Files.Single().Path == path && batch.EncodingFailures.SequenceEqual([invalid]) && batch.Skipped == 3,
            "malformed BOM source reported without admitting binary or key content");
    }

    static async Task AnalysisTests(string dir, ScreenImage[] screens)
    {
        await KoreanSources(dir);
        var root = Project(dir);
        var files = SourceLoader.Load([root], default);
        var code = new CodeIndex(files, default);
        Assert(files.Files.Length == 5 && code.Blocks.All(b => !b.Content.Contains("do-not-load")), "project scan skips artifacts, credentials, binary, ignored and oversized files");
        Assert(code.Errors > 0 && code.Blocks.Any(b => b.Errors.Any(err => err.Contains("CS"))), "C# syntax diagnostic without executing project");
        var definition = code.Blocks.Single(b => b.Definitions.Contains("CalculateTotal"));
        Assert(definition.Text.Contains("42 |") && code.Related(definition).Any(b => b.Name.EndsWith("OrderView.cs")), "line numbered declaration to caller");
        Assert(code.Blocks.Any(b => b.Definitions.Contains("showInvoice")) && code.Blocks.Any(b => b.Definitions.Contains("format_label")), "Python and TypeScript symbols");
        Assert(code.Rank("OrderView.cs:2", "", default)[0].Name.Contains("OrderView"), "stack trace line prioritized");
        Assert(code.Rank("화면 분석", "OrderService.cs:42", default)[0] == definition, "screenshot OCR locates source");
        Assert(code.Rank("화면 분석", "OrderService•cs:42", default)[0] == definition, "OCR dot confusion resolved for source lookup");
        Assert(Rejects<OperationCanceledException>(() => SourceLoader.Load([root], new CancellationToken(true))), "cancel project import");
        var first = screens[0];
        var rect = ScreenImage.Selection(new Point(400, 200), new Point(0, 100), new Size(400, 200), first.Original);
        Assert(rect == new Int32Rect(0, 200, 800, 200), "reverse drag at half size maps to original pixels");
        var crop = await ScreenImage.Create("selected", first.Original, rect, default);
        var data = Convert.FromBase64String(crop.DataUrl.Split(',')[1]);
        using var png = new MemoryStream(data);
        var actual = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert(actual.PixelHeight == 200 && actual.PixelWidth == 800 && crop.Palette.Contains("#FF0000") &&
            !crop.Ocr.Contains("404") && !crop.DataUrl.Equals(first.DataUrl), "crop limits PNG and OCR to selected pixels");
        Assert(!screens[0].Palette.Contains("#0000FF") && screens[1].Palette.Contains("#0000FF"), "red and blue measured separately");
        Assert(PixelAnalysis.Compare(first, first)?.Fraction == 0 && PixelAnalysis.Compare(first, crop) == null &&
            PixelAnalysis.Compare(first, screens[1])?.Fraction > .60, "pixel changes, identical and incompatible dimensions");
        Assert(Rejects<IOException>(() => ScreenImage.Read(Path.Combine(root, "src", "format.py"))), "non-image refused");
        var model = new ReviewModel();
        var options = new Options(root, 16384, Vision: true);
        var pixels = await AnalysisPlan.Build(model, options, AnalysisPlan.ScreenQuestion, null,
            [crop with { Ocr = "", Language = "Windows OCR 사용 불가" }], [], false, false, _ => { }, default);
        Assert(pixels.Images.Single() == crop.DataUrl && pixels.Prompt.Last().content.Contains("#FF0000") &&
            !pixels.Prompt.Last().content.Contains("OCR") && pixels.Coverage.Contains("직접 분석"), "text-free photo reaches vision model without OCR");
        var plan = await AnalysisPlan.Build(model, options, "오류를 추적해 줘", code,
            [first, screens[1] with { Ocr = "OrderService.cs:42" }], [], true, false, _ => { }, default);
        var text = plan.Prompt.Last().content;
        Assert(plan.Images.Length == 2 && plan.Deep && plan.Limit == 4096 && text.Contains("CalculateTotal") && text.Contains("42 |") &&
            text.Contains("#FF0000") && text.Contains("#0000FF") && !text.Contains(root), "mixed request preserves evidence, metrics, effort and relative paths");
        var json = JsonSerializer.SerializeToElement(Engine.FormatMessages(plan.Prompt, plan.Images));
        var parts = json[1].GetProperty("content");
        Assert(parts.GetArrayLength() == 3 && parts[0].GetProperty("image_url").GetProperty("url").GetString() == first.DataUrl &&
            parts[1].GetProperty("image_url").GetProperty("url").GetString() == screens[1].DataUrl && parts[2].GetProperty("text").GetString() == text, "ordered multimodal payload");
        Assert(Rejects<IOException>(() => Engine.FormatMessages(plan.Prompt, ["https://example.org/a.png"])), "no remote image source");
        var answer = plan.Evidence.Validate("근거 [1] [3]", TurnState.Complete, "analysis", plan.Coverage);
        Assert(answer.State == TurnState.Complete && !JsonSerializer.Serialize(answer).Contains("base64") &&
            !JsonSerializer.Serialize(answer).Contains(root) && answer.Scope == "analysis", "history contains no raw attachments");
        Assert(plan.Evidence.Validate("items[0] and `[99]` [1]", TurnState.Complete).State == TurnState.Complete, "inline code indices ignored as citations");
        Assert(Conversation.Draft(answer) == null, "analysis narrative not offered as a source replacement");
        var onlyText = await AnalysisPlan.Build(model, options with { Vision = false }, "read", null,
            [first with { Ocr = "ERROR 404" }], [], false, false, _ => { }, default);
        Assert(onlyText.Images.Length == 0 && onlyText.Coverage.Contains("OCR") && onlyText.Prompt.Last().content.Contains("ERROR 404") &&
            onlyText.Prompt.Last().content.Contains("Windows 자동 OCR") && !onlyText.Prompt.Last().content.Contains("#FF0000"), "explicit text-only OCR mode");
        var edited = await AnalysisPlan.Build(model, options, "read", null,
            [first with { Ocr = "edited", Language = ScreenImage.Edited }], [], false, false, _ => { }, default);
        Assert(edited.Prompt.Last().content.Contains("직접 수정한 문자") && !edited.Prompt.Last().content.Contains("Windows 자동 OCR"), "edited OCR is distinct from automatic OCR");
        try
        {
            await AnalysisPlan.Build(model, options with { Vision = false }, "q", null, [first with { Ocr = "" }], [], false, false, _ => { }, default);
            throw new Exception("silent image omission");
        }
        catch (IOException) { Assert(true, "missing OCR does not drop image silently"); }
        File.AppendAllText(files.Files.First().Path, "\n//edit");
        Assert(Rejects<IOException>(() => plan.Evidence.EnsureCurrent(default)), "source change invalidates mixed evidence");
        var path = Path.Combine(root, "long.py");
        File.WriteAllLines(path, Enumerable.Range(0, 600).Select(i => $"def fn_{i}(x): return x * {i}"));
        var large = new CodeIndex(SourceLoader.Load([path], default), default);
        var focused = await AnalysisPlan.Build(model, options with { Context = 8192 }, "fn_599", large, [], [], false, false, _ => { }, default);
        Assert(focused.Evidence.Sources.Count < large.Blocks.Count && focused.Evidence.Sources.Any(s => s.Text.Contains("fn_599")) &&
            focused.Coverage.Contains($"/{large.Blocks.Count}구간"), "large project reports focused coverage");
        var full = await AnalysisPlan.Build(model, options with { Context = 8192 }, "review", large, [], [], false, true, _ => { }, default);
        Assert(model.Batches.Count > 1 && model.Batches.Any(b => b.Contains("fn_599")) && full.Coverage.Contains("분할 검토") &&
            full.Evidence.Sources.Count == large.Blocks.Count, "complete project review reaches last function");
        await CheckReviewRecovery(large, options with { Context = 8192 }, first);
    }
}
