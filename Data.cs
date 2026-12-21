using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
namespace MyMuse;

public record Chat(string Id, string Title, List<Turn> Turns)
{
    public override string ToString() => Title;
}
public sealed class History(string file)
{
    SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS chats(id TEXT PRIMARY KEY, data BLOB)";
        cmd.ExecuteNonQuery(); return db;
    }
    public void Save(Chat c)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO chats VALUES($id,$data)";
        cmd.Parameters.AddWithValue("$id", c.Id);
        cmd.Parameters.AddWithValue("$data", ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(c), null, DataProtectionScope.CurrentUser)); cmd.ExecuteNonQuery();
    }
    public List<Chat> Read()
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT data FROM chats ORDER BY rowid DESC";
        using var r = cmd.ExecuteReader(); var list = new List<Chat>();
        while (r.Read()) list.Add(JsonSerializer.Deserialize<Chat>(ProtectedData.Unprotect((byte[])r[0], null, DataProtectionScope.CurrentUser))!);
        return list;
    }
    public void Delete(string id)
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "DELETE FROM chats WHERE id=$i"; cmd.Parameters.AddWithValue("$i", id); cmd.ExecuteNonQuery();
    }
}

public record Passage(string FileName, string Location, string Text);
public static class Search
{
    static IEnumerable<Passage> Read(string path)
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
                        foreach (var row in part.Worksheet!.Descendants<Row>())
                        {
                            if (row.Hidden?.Value == true) continue;
                            var cells = row.Elements<Cell>().Select(c =>
                            {
                                var v = c.CellValue?.Text ?? c.InlineString?.InnerText ?? "";
                                if (c.DataType?.Value == CellValues.SharedString) v = strings![int.Parse(v)];
                                return c.CellReference + "=" + v;
                            });
                            yield return new(name, $"{sheet.Name} {row.RowIndex}행", string.Join(" ", cells));
                        }
                    }
                }
                break;
            default:
                var lines = File.ReadAllLines(path, new UTF8Encoding(false, true));
                for (int i = 0; i < lines.Length; i += 12) yield return new(name, $"{i + 1}~{Math.Min(i + 12, lines.Length)}행", string.Join("\n", lines.Skip(i).Take(12)));
                break;
        }
    }
    public static List<Passage> Find(string[] paths, string query, CancellationToken ct, string? semantic = null)
    {
        if (paths.Length > 100 || paths.Sum(p => new FileInfo(p).Length) > 200_000_000) throw new IOException("문서 100개, 200 MB 이하만 선택하세요.");
        var words = Regex.Matches(query, @"[\p{L}\p{N}]+").Select(m => Regex.Replace(m.Value, @"(?<=..)(은|는|이|가|을|를|의|에서|으로)$", "")).Distinct().Take(24).ToArray();
        var hits = new List<(int score, Passage data)>();
        long count = 0;
        foreach (var path in paths)
        {
            foreach (var p in Read(path))
            {
                ct.ThrowIfCancellationRequested();
                if ((count += p.Text.Length) > 40_000_000) throw new IOException("추출 텍스트 한도 초과");
                for (int i = 0; i < p.Text.Length; i += 700)
                {
                    var chunk = p.Text.Substring(i, Math.Min(850, p.Text.Length - i)).Trim();
                    if (chunk.Length == 0) continue;
                    int score = words.Where(w => chunk.Contains(w, StringComparison.OrdinalIgnoreCase)).Sum(w => w.Length);
                    if (semantic != null || score > 0 || Regex.IsMatch(query, "요약|정리|summarize")) hits.Add((score, p with { Text = chunk }));
                }
            }
        }
        return Retrieval.Rank(hits, words, query, semantic, ct);
    }
}

public class Edit
{
    public string PathName { get; }
    public string Original { get; }
    readonly byte[] raw;
    byte[]? applied;
    static void Check(string path)
    {
        if (path.StartsWith(@"\\") || path[2..].Contains(':')) throw new IOException("로컬 파일만 허용");
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("연결 경로는 수정할 수 없습니다.");
    }
    public Edit(string path)
    {
        PathName = Path.GetFullPath(path); Check(PathName);
        if (!Regex.IsMatch(PathName, @"\.(cs|py|txt|md|js|ts|json|css|html|xml)$", RegexOptions.IgnoreCase) || new FileInfo(path).Length > 64000) throw new IOException("64 KB 이하 텍스트 소스만 허용");
        raw = File.ReadAllBytes(path); Original = new UTF8Encoding(false, true).GetString(raw).TrimStart('\ufeff');
    }
    void Replace(byte[] expected, byte[] data)
    {
        Check(PathName);
        if (!File.ReadAllBytes(PathName).SequenceEqual(expected)) throw new IOException("원본이 변경되어 중단했습니다.");
        var temp = PathName + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            File.Replace(temp, PathName, PathName + "." + Guid.NewGuid() + ".bak");
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public void Apply(string value)
    {
        var data = Encoding.UTF8.GetBytes((raw.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? "\ufeff" : "") + value);
        Replace(raw, data); applied = data;
    }
    public void Undo() { Replace(applied ?? throw new IOException("복구할 변경 없음"), raw); applied = null; }
}

