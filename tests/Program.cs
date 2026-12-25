using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyMuse;
partial class Program
{
    static void Assert(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--ocr"]) { OcrChecks(); return; }
        if (args is ["--inspect"]) { InspectionTests().GetAwaiter().GetResult(); return; }
        if (args is ["--inspect-photo", var fileName, var output]) { PhotoTest(fileName, output).GetAwaiter().GetResult(); return; }
        var dir = Directory.CreateTempSubdirectory("MuseTest-").FullName;
        ScreenImage[] screens = [CreateScreen(dir, false), CreateScreen(dir, true)];
        foreach (var screen in screens) Console.WriteLine($"OCR {screen.Language} {screen.Ocr}");
        using var w = new MainWindow(dir);
        var grid = (System.Windows.Controls.Grid)w.Content; grid.Background = w.Background; grid.Measure(new Size(1120, 770)); grid.Arrange(new Rect(0, 0, 1120, 770)); grid.UpdateLayout();
        var shot = new RenderTargetBitmap(1120, 770, 96, 96, PixelFormats.Pbgra32);
        shot.Render((Visual)w.Content);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(shot));
        using (var file = File.Create(Path.Combine(dir, "window.png"))) png.Save(file);
        Console.WriteLine(dir);
        var path = Path.Combine(dir, "test.txt");
        File.WriteAllText(path, "비용 기준은 10만원");
        Assert(Search.Find([path], "비용은", default).Count == 1, "short Korean word");
        Assert(Search.Find(["DEVELOPMENT_PLAN.md"], "VRAM", default).Count > 0, "Markdown");
        Assert(Search.Find(["output/Muse-Glimmer-Windows-Plan.docx"], "VRAM", default).Count > 0, "Word");
        Assert(Search.Find(["output/pdf/Muse-Glimmer-Windows-Plan.pdf"], "VRAM", default).Count > 0, "PDF");
        var excel = Path.Combine(dir, "test.xlsx");
        using (var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Create(excel, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            var part = wb.AddNewPart<DocumentFormat.OpenXml.Packaging.WorksheetPart>();
            var c = new DocumentFormat.OpenXml.Spreadsheet.Cell { CellReference = "A1", CellValue = new("12345") };
            part.Worksheet = new(new DocumentFormat.OpenXml.Spreadsheet.SheetData(new DocumentFormat.OpenXml.Spreadsheet.Row(c) { RowIndex = 1 }));
            wb.Workbook = new(new DocumentFormat.OpenXml.Spreadsheet.Sheets(new DocumentFormat.OpenXml.Spreadsheet.Sheet { Id = wb.GetIdOfPart(part), SheetId = 1, Name = "Test" }));
        }
        Assert(Search.Find([excel], "12345", default).Single().Text == "A1=12345", "Excel");
        if (args.Length > 0 && File.Exists(Path.Combine(args[0], "model.onnx")))
            Assert(Search.Find([path], "비용", default, args[0]).Count == 1, "E5 inference");
        var edit = new Edit(dir, path); edit.Apply("new"); edit.Undo();
        Assert(File.ReadAllText(path) == edit.Original, "restore");
        File.WriteAllText(path, "other"); try { edit.Apply("wrong"); throw new Exception(); } catch (IOException) { }
        Assert(File.ReadAllText(path) == "other", "conflict");
        WindowTests(dir);
        AttachmentWindowTests(dir, screens);
        HistoryTests(dir);
        FileTests(dir);
        Task.Run(async () =>
        {
            await GroundingTests(dir);
            await InspectionTests();
            await AnalysisTests(dir, screens);
            await StreamTests();
            await DocumentTests(dir, args.FirstOrDefault());
            await ConfigurationTests(dir);
            if (args.Length > 0) await Live(Path.GetFullPath(args[0]), dir, screens);
        }).GetAwaiter().GetResult();
    }
    static async Task Live(string folder, string dir, ScreenImage[] screens)
    {
        foreach (var kv in Assets.Hashes.Where(x => x.Key.EndsWith(".zip")))
            await Assets.Verify(Path.Combine(folder, kv.Key), kv.Value, default);
        using var e = new Engine();
        var exe = Assets.Extract(folder, dir);
        await e.Start(exe, Path.Combine(folder, "test.gguf"), new(folder, 2048, Cpu: true), default);
        Assert(e.Ready, "llama-server authentication + health");
        var count = await e.CountTokens([new("user", "Once upon a time")], default);
        Assert(count is > 0 and < 2048, "live chat template and tokenizer");
        var end = await e.Stream([new("user", "Once upon a time")], null, _ => { }, default, 1);
        Assert(end == TurnState.Truncated, "live length is incomplete");
        var answer = new StringBuilder();
        await e.Stream([new("user", "Once upon a time")], null, t => answer.Append(t), default, 32);
        Assert(answer.Length > 0, "live SSE");
        using var stop = new CancellationTokenSource();
        try { await e.Stream([new("user", "a story")], null, _ => stop.Cancel(), stop.Token); throw new Exception("did not cancel"); } catch (OperationCanceledException) { }
        Assert(stop.IsCancellationRequested, "abort");
        answer.Clear();
        await e.Stream([new("user", "a new story")], null, x => answer.Append(x), default, 16);
        Assert(answer.Length > 0, "live recovery after abort");
        e.Dispose(); Assert(!e.Ready, "resume and unload");
        await VisionServer(folder, exe, screens);
        await Task.Delay(2000); foreach (var file in Directory.GetFiles(dir, "*.dll")) File.Delete(file);
    }
}
