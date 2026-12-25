using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MyMuse;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

partial class Program
{
    static async Task StreamTests()
    {
        const string start = """
            data: {"choices":[{"delta":{"content":"partial"},"finish_reason":null}]}

            """;
        const string done = "data: [DONE]\n";
        static string Finish(string reason) => "data: {\"choices\":[{\"finish_reason\":\"" + reason + "\"}]}\n";
        static Task<TurnState> Parse(string text) => Engine.ReadStream(new StringReader(text), _ => { }, default);
        Assert(await Parse(start + Finish("stop") + done) == TurnState.Complete, "complete SSE");
        Assert(await Parse(start + Finish("length") + done) == TurnState.Truncated, "truncation distinguished");
        Assert(await Parse(start + done) == TurnState.Interrupted && await Parse(start + Finish("tool_calls") + done) == TurnState.Interrupted, "missing and unknown finish reasons");
        try { await Parse(start + Finish("stop")); throw new Exception(); } catch (IOException) { Assert(true, "EOF before DONE"); }
        using var cancel = new CancellationTokenSource();
        try { await Engine.ReadStream(new StringReader(start + Finish("stop") + done), _ => cancel.Cancel(), cancel.Token); throw new Exception(); }
        catch (OperationCanceledException) { Assert(true, "cancellation during buffered response"); }
        foreach (var state in Enum.GetValues<TurnState>().Where(x => x != TurnState.Complete))
        {
            var t = new Turn("assistant", "ineligible", state);
            Assert(Conversation.Draft(t) == null && Conversation.Recent(Conversation.Append(Chat.New(), "q", t).Turns).Count == 0, "exclude " + state);
        }
        static string? Draft(string text) => Conversation.Draft(new("assistant", text, TurnState.Complete));
        Assert(Draft("~~~cs\nx") == null && Draft("~~~\nx\n~~~\n~~~js\ny") == null, "open fences rejected");
        string fence = new((char)96, 3);
        Assert(Draft($"notes\n{fence}cs\nx\n{fence}") == "x\n", "closed code extracted");
        var history = Conversation.Append(Chat.New(), "doc question", new("assistant", "secret", TurnState.Complete, "document"));
        history = Conversation.Append(history, "hello", new("assistant", "world", TurnState.Complete));
        var fake = new FakeModel();
        var coding = await Conversation.PrepareChat(fake, [], "C++ OpenCV로 검사 알고리즘 작성", false, 16384, default);
        var largeCode = await Conversation.PrepareChat(fake, [], "void inspect() {\n" + new string('x', 5300) + "\n}", false, 8192, default);
        var greeting = await Conversation.PrepareChat(fake, [], "안녕하세요", false, 8192, default);
        Assert(coding.Deep && coding.Limit == 4096 && coding.Prompt[0].content.Contains("검증") &&
            largeCode.Deep && largeCode.Limit is >= 2048 and < 3072 && largeCode.Prompt[^1].content.Length > 5300 &&
            !greeting.Deep && greeting.Limit == 2048, "coding chat uses high effort, preserving long pasted code and ordinary chat settings");
        var prompt = await Conversation.PlainPrompt(fake, history.Turns, "next", false, 8192, default);
        Assert(prompt.Count == 4 && prompt.All(t => !t.content.Contains("secret")), "detached documents excluded");
        Assert((await Conversation.PlainPrompt(fake, history.Turns, "image", true, 8192, default)).Count == 2, "photo isolated");
        Assert(Conversation.Prompt("new", "new text", history.Turns).Count == 2, "new document isolated");
        history = Conversation.Append(history, new string('q', 7100), new("assistant", "hello", TurnState.Complete));
        Assert((await Conversation.PlainPrompt(fake, history.Turns, "next", false, 8192, default)).Count == 2, "token budget drops whole pairs");
    }

    sealed class FakeModel : IInference
    {
        public List<string> Read { get; } = [];
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(turns.Sum(t => t.content.Length));
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            ct.ThrowIfCancellationRequested();
            var input = turns.Last().content;
            Read.Add(input);
            receive("요약 " + Regex.Match(input, @"\[\d+\]").Value);
            return Task.FromResult(TurnState.Complete);
        }
    }

    static async Task DocumentTests(string dir, string? folder)
    {
        var path = Path.Combine(dir, "notes.txt");
        File.WriteAllText(path, "이 자료는 입사 서류 제출 일정 안내입니다.");
        Assert(Search.Find([path], "이 회사의 휴가비는 얼마인가요?", default).Count == 0, "irrelevant particle match rejected");
        File.WriteAllLines(path, Enumerable.Range(1, 72).Select(i => i == 72 ? "최종결정" : "자료" + i));
        const string query = "첨부 문서의 핵심을 요약하고 근거를 표시해 줘.";
        var items = Search.Find([path], query, default);
        Assert(items.Count == 6 && items.Last().Text.Contains("최종결정"), "summary retains last 12 lines");
        var second = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "folder")).FullName, "notes.txt");
        File.Copy(path, second);
        var data = Evidence.Find([path, second], "최종결정", null, default);
        Assert(data.Sources.Select(x => x.FileName).Distinct().Count() == 2, "same file names disambiguated");
        Assert(data.Validate("yes [1] [99]", TurnState.Complete).State == TurnState.InvalidReference && data.Cited.SetEquals([1]), "out-of-range citation blocked");
        Assert(data.Validate("none\n~~~\n[1]\n~~~", TurnState.Complete).State == TurnState.InvalidReference, "code is not a citation");
        Assert(data.Validate("yes [1, 2]", TurnState.Complete).State == TurnState.Complete && data.Cited.Count == 2, "valid citations");
        File.Delete(second);
        Assert(Rejects<IOException>(() => data.EnsureCurrent(default)), "deleted sources rejected");
        File.WriteAllText(path, new string('a', 15400) + "LAST");
        var longDoc = Evidence.Find([path], query, null, default);
        var fake = new FakeModel();
        var final = await longDoc.Prepare(fake, query, 8192, _ => { }, default);
        Assert(fake.Read.Count > 1 && fake.Read.Last().Contains("LAST") && final.Last().content.Contains("중간 요약"), "all segments reach summary including ending");
        File.WriteAllText(path, new string('b', 15400) + "LAST");
        Assert(Rejects<IOException>(() => longDoc.EnsureCurrent(default)), "same-size changed file rejected");
        HiddenExcel(dir);
        if (folder == null || !File.Exists(Path.Combine(folder, "model.onnx"))) return;
        var hits = Enumerable.Repeat((0, new Passage("x", "1", "Summer camp for soccer players.")), 64).ToList();
        hits.Add((0, new("y", "65", "Automobile maintenance schedule and vehicle inspection")));
        Assert(Retrieval.Rank(hits, ["Car", "servicing"], "Car servicing", folder, default).Any(x => x.Location == "65"), "real E5 finds synonym at position 65");
    }

    static void HiddenExcel(string dir)
    {
        var book = Path.Combine(dir, "hidden.xlsx");
        using (var doc = SpreadsheetDocument.Create(book, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            var part = wb.AddNewPart<WorksheetPart>();
            static Cell C(string address) => new() { CellReference = address, CellValue = new(address == "A1" ? "12345" : "98765") };
            part.Worksheet = new(new Columns(new Column { Min = 2, Max = 27, Hidden = true }),
                new SheetData(new Row(C("A1"), C("B1"), C("AA1")) { RowIndex = 1 }, new Row(C("A2")) { RowIndex = 2, Hidden = true }));
            wb.Workbook = new(new Sheets(new Sheet { Id = wb.GetIdOfPart(part), SheetId = 1, Name = "Test" }));
        }
        Assert(Search.Find([book], "요약", default).Single().Text == "A1=12345", "hidden Excel row and column range excluded");
    }
}
