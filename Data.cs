using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
namespace MyMuse;

public record Passage(string FileName, string Location, string Text, int Source = 0)
{
    internal int FirstLine { get; init; }
    internal int LastLine { get; init; }
}
public static class Search
{
    static int ColumnIndex(string? address, int fallback)
    {
        if (string.IsNullOrEmpty(address)) return fallback;
        int index = 0;
        foreach (var c in address.TrimStart('$').ToUpperInvariant())
        {
            if (c is < 'A' or > 'Z') break;
            index = checked(index * 26 + c - 'A' + 1);
        }
        return index > 0 ? index : fallback;
    }

    static IEnumerable<Passage> Read(string path, CancellationToken ct)
    {
        string name = Path.GetFileName(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".pdf":
                using (var pdf = UglyToad.PdfPig.PdfDocument.Open(path))
                    foreach (var page in pdf.GetPages()) yield return new(name, page.Number + "쪽", UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page));
                break;
            case ".docx":
                using (var doc = WordprocessingDocument.Open(path, false))
                {
                    int i = 0;
                    foreach (var p in doc.MainDocumentPart!.Document!.Body!.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>())
                        yield return new(name, ++i + "번째 문단", p.InnerText);
                }
                break;
            case ".xlsx":
                using (var book = SpreadsheetDocument.Open(path, false))
                {
                    var wb = book.WorkbookPart!;
                    var strings = wb.SharedStringTablePart?.SharedStringTable!.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray();
                    foreach (var sheet in wb.Workbook!.Descendants<Sheet>())
                    {
                        if (sheet.State != null && sheet.State.Value != SheetStateValues.Visible) continue;
                        if (wb.GetPartById(sheet.Id!) is not WorksheetPart part) continue;
                        var hidden = part.Worksheet!.Descendants<Column>().Where(c => c.Hidden?.Value == true)
                            .Select(c => (Min: c.Min!.Value, Max: c.Max!.Value)).ToArray();
                        foreach (var row in part.Worksheet.Descendants<Row>())
                        {
                            ct.ThrowIfCancellationRequested();
                            if (row.Hidden?.Value == true) continue;
                            var cells = new List<string>();
                            int column = 0;
                            foreach (var c in row.Elements<Cell>())
                            {
                                column = ColumnIndex(c.CellReference?.Value, column + 1);
                                if (hidden.Any(range => range.Min <= column && column <= range.Max)) continue;
                                var v = c.CellValue?.Text ?? c.InlineString?.InnerText ?? "";
                                if (c.DataType?.Value == CellValues.SharedString) v = strings![int.Parse(v, System.Globalization.CultureInfo.InvariantCulture)];
                                if (v.Length > 0) cells.Add(c.CellReference + "=" + v);
                            }
                            if (cells.Count == 0) continue;
                            yield return new(name, $"{sheet.Name} {row.RowIndex}행", string.Join(" ", cells));
                        }
                    }
                }
                break;
            default:
                int line = 1;
                foreach (var group in File.ReadLines(path, new UTF8Encoding(false, true)).Chunk(12))
                {
                    ct.ThrowIfCancellationRequested();
                    yield return new(name, $"{line}~{line + group.Length - 1}행", string.Join("\n", group));
                    line += group.Length;
                }
                break;
        }
    }

    public static bool IsSummary(string query) => Regex.IsMatch(query, @"요약|정리해|정리\s*부탁|정리$|\bsummari[sz]e\b|\bsummary\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "이", "그", "저", "것", "의", "가", "은", "는", "를", "좀", "줘", "대한", "관련", "대해", "알려", "알려줘", "문서", "첨부",
        "어떻게", "얼마인가요", "무엇인가요", "어디", "어떤", "무슨", "있나요", "하는", "자료", "내용", "무엇", "the", "is", "a", "of", "what"
    };

    public static List<Passage> Find(string[] paths, string query, CancellationToken ct, string? semantic = null)
    {
        ct.ThrowIfCancellationRequested();
        if (paths.Length > 100 || paths.Sum(p => new FileInfo(p).Length) > 200_000_000) throw new IOException("문서 100개, 200 MB 이하만 선택하세요.");
        bool summary = IsSummary(query);
        var words = Regex.Matches(query, @"[\p{L}\p{N}]+")
            .Select(m => Regex.Replace(m.Value, @"(?<=..)(에서는|에서|으로|에게|은|는|이|가|을|를|의|에|와|과)$", ""))
            .Where(w => !Common.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
        if (!summary && words.Length == 0 && semantic is null) return [];
        var hits = new List<(int score, Passage data)>();
        long count = 0;
        for (int source = 0; source < paths.Length; source++)
        {
            var path = paths[source];
            bool duplicate = paths.Count(x => string.Equals(Path.GetFileName(x), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) > 1;
            foreach (var p in Read(path, ct))
            {
                ct.ThrowIfCancellationRequested();
                if ((count += p.Text.Length) > 40_000_000) throw new IOException("추출 텍스트 한도 초과");
                for (int i = 0; i < p.Text.Length;)
                {
                    int size = Math.Min(850, p.Text.Length - i);
                    if (i + size < p.Text.Length && char.IsHighSurrogate(p.Text[i + size - 1])) size--;
                    var chunk = p.Text.Substring(i, size).Trim();
                    int score = summary ? 0 : words.Where(w => chunk.Contains(w, StringComparison.OrdinalIgnoreCase)).Sum(w => w.Length);
                    if (chunk.Length > 0 && (summary || semantic != null || score > 0))
                        hits.Add((score, p with { Text = chunk, Source = source, FileName = duplicate ? $"파일 {source + 1} · {p.FileName}" : p.FileName }));
                    if (i + size == p.Text.Length) break;
                    i += summary ? size : 700;
                    if (char.IsLowSurrogate(p.Text[i])) i--;
                }
            }
        }
        return summary ? hits.Select(x => x.data).ToList() : Retrieval.Rank(hits, words, query, semantic, ct);
    }
}
