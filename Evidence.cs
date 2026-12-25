using System.Text.RegularExpressions;
namespace MyMuse;

public sealed class Evidence
{
    readonly Dictionary<string, byte[]> fingerprints = new(StringComparer.OrdinalIgnoreCase);
    public List<Passage> Sources { get; private set; } = [];
    public HashSet<int> Cited { get; } = [];
    internal Dictionary<int, int> CodeLines { get; } = [];
    HashSet<int>? reviewSources;
    bool partialReview;

    internal void SetReviewSources(IEnumerable<int> ids, bool partial)
    {
        // Keep the original numbering for navigation, but only accept IDs shown to the final model.
        reviewSources = ids.ToHashSet();
        partialReview = partial;
    }

    public string PathFor(Passage p) => paths[p.Source];
    readonly string[] paths;
    Evidence(string[] paths) => this.paths = paths.ToArray();

    internal static Evidence Combine(Evidence? documents, SourceSelection? code, IReadOnlyList<ScreenImage> images)
    {
        var locations = new List<string>();
        if (documents != null) locations.AddRange(documents.paths);
        if (code != null) locations.AddRange(code.Files.Select(f => f.Path));
        locations.AddRange(images.Select(image => "첨부 시점의 이미지 · " + image.Name));
        var merged = new Evidence(locations.ToArray());
        if (documents != null)
            foreach (var item in documents.fingerprints) merged.fingerprints[item.Key] = item.Value;
        if (code != null)
            foreach (var file in code.Files) merged.fingerprints[file.Path] = file.Digest;
        return merged;
    }

    static byte[] Digest(string path, CancellationToken ct)
    {
        using var input = File.OpenRead(path);
        return SHA256.HashDataAsync(input, ct).AsTask().GetAwaiter().GetResult();
    }

    public static Evidence Find(string[] paths, string question, string? semantic, CancellationToken ct)
    {
        if (paths.Length > 100 || paths.Sum(p => new FileInfo(p).Length) > 200_000_000) throw new IOException("문서 100개, 200 MB 이하만 선택하세요.");
        var evidence = new Evidence(paths);
        foreach (var path in paths) evidence.fingerprints[path] = Digest(path, ct);
        evidence.Sources = Search.Find(paths, question, ct, semantic);
        evidence.EnsureCurrent(ct);
        return evidence;
    }

    public void EnsureCurrent(CancellationToken ct)
    {
        foreach (var (path, hash) in fingerprints)
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(path) || !Digest(path, ct).SequenceEqual(hash))
                throw new IOException("파일이 변경되었거나 삭제되었습니다. 코드 목록에서 새로 고침하거나 문서를 다시 첨부하세요.");
        }
    }

    // Keep original source IDs even across multiple rounds of compression.
    record Segment(string Content, int First, int Last);
    public async Task<List<Turn>> Prepare(IInference model, string question, int context, Action<string> status, CancellationToken ct)
    {
        bool summary = Search.IsSummary(question);
        int room = context - Conversation.OutputLimit - 32;
        var segments = Sources.Select((p, i) => new Segment($"[{i + 1}] {p.FileName} · {p.Location}\n{p.Text}", i + 1, i + 1)).ToList();
        if (segments.Count == 0) throw new IOException("검색 근거가 없습니다.");
        string Render(int start, int count) => string.Join("\n\n", segments.GetRange(start, count).Select(x => x.Content));
        for (int round = 1; round <= 10; round++)
        {
            ct.ThrowIfCancellationRequested();
            // Bound sizing requests for very long imports. Never drop a summary segment.
            if (segments.Sum(x => (long)x.Content.Length) <= context * 5L)
            {
                var prompt = Conversation.Prompt(question, Render(0, segments.Count));
                if (await model.CountTokens(prompt, ct) <= room) return prompt;
            }
            if (!summary)
            {
                if (segments.Count == 1) break;
                segments.RemoveAt(segments.Count - 1);
                Sources.RemoveAt(Sources.Count - 1);
                continue;
            }
            var next = new List<Segment>();
            for (int start = 0; start < segments.Count;)
            {
                int take = 0, chars = 0;
                while (start + take < segments.Count && chars < room)
                    chars += segments[start + take++].Content.Length;
                List<Turn> prompt;
                while (true)
                {
                    prompt = Conversation.Prompt("다음 요청에 필요한 사실, 수치, 결론을 300토큰 이내로 압축하세요. 원문 인용 번호를 유지하세요. 요청: " + question, Render(start, take));
                    if (await model.CountTokens(prompt, ct) <= room) break;
                    if (take == 1) throw new IOException("한 구간이 문맥보다 큽니다. 질문을 줄이거나 문맥 길이를 늘리세요.");
                    take = (take + 1) / 2;
                }
                int first = segments[start].First, last = segments[start + take - 1].Last;
                status($"문서 요약 {round}단계   ·   원문 {first}~{last} / {Sources.Count}");
                var text = new StringBuilder();
                var end = await model.Stream(prompt, null, x => text.Append(x), ct, 640);
                if (end != TurnState.Complete || string.IsNullOrWhiteSpace(text.ToString()))
                    throw new IOException("구간 요약이 완료되지 않았습니다. 문서를 나누거나 문맥 길이를 늘리세요.");
                var ids = Parse(text.ToString(), first, last);
                if (ids.invalid) throw new IOException("구간 요약에 잘못된 출처 번호가 포함되었습니다. 다시 시도하세요.");
                next.Add(new($"원문 번호 {first}~{last}의 중간 요약\n{text}", first, last));
                start += take;
            }
            if (next.Count == segments.Count && next.Sum(x => x.Content.Length) >= segments.Sum(x => x.Content.Length)) break;
            segments = next;
        }
        throw new IOException("문맥에 전체 내용을 담을 수 없습니다. 문서를 나누거나 문맥 길이를 늘리세요.");
    }

    static IEnumerable<string> ProseLines(string answer)
    {
        string? open = null;
        foreach (var line in answer.ReplaceLineEndings("\n").Split('\n'))
        {
            var marker = Conversation.Fence.Match(line);
            if (open != null) { if (Conversation.Closes(marker, open)) open = null; continue; }
            if (marker.Success) { open = marker.Groups["fence"].Value; continue; }
            yield return line;
        }
    }

    internal static (HashSet<int> ids, bool invalid) Parse(string answer, int first, int last)
    {
        HashSet<int> ids = [];
        bool invalid = false;
        foreach (string line in ProseLines(answer))
        {
            // Array indices in inline code are not source references.
            var prose = Regex.Replace(line, @"\x60+[^\x60]*\x60+", "");
            foreach (Match group in Regex.Matches(prose, @"(?<![A-Za-z0-9_])\[\s*([+-]?\d+(?:\s*[,，]\s*[+-]?\d+)*)\s*\]"))
                foreach (var token in group.Groups[1].Value.Split(',', '，'))
                {
                    if (int.TryParse(token, out int id) && id >= first && id <= last) ids.Add(id);
                    else invalid = true;
                }
        }
        return (ids, invalid);
    }

    static readonly Regex LineLink = new(
        @"(?<![\w./\\:-])(?<file>[\w.-]+(?:[/\\][\w.-]+)*\.[a-zA-Z0-9]+):(?<line>[0-9]+)(?:[~–-](?<end>[0-9]+))?",
        RegexOptions.CultureInvariant);

    // Resolve against cited excerpts, not just any existing line in a loaded file.
    string? CheckLines(string answer)
    {
        if (!Sources.Any(p => p.FirstLine > 0)) return null;
        foreach (string line in ProseLines(answer))
        {
            if (!line.Contains(':')) continue;
            var local = Parse(line, 1, Sources.Count).ids;
            var ids = local.Count == 0 ? Cited : local;
            string normalized = line.Replace('\\', '/');
            foreach (Match m in LineLink.Matches(normalized))
            {
                var file = m.Groups["file"];
                if (!SourceLoader.Supported(file.Value)) continue;
                if (!int.TryParse(m.Groups["line"].Value, out int first) || first < 1) return m.Value;
                int last = first;
                if (m.Groups["end"].Success && (!int.TryParse(m.Groups["end"].Value, out last) || last < first)) return m.Value;
                var ranges = ids.Where(Cited.Contains).Select(id => (id, p: Sources[id - 1]))
                    .Where(x => x.p.FirstLine > 0 && CodeIndex.MatchesPath(x.p.FileName, file.Value, normalized, file.Index + file.Length))
                    .OrderBy(x => x.p.FirstLine).ToList();
                if (ranges.Select(x => x.p.Source).Distinct().Count() != 1) return m.Value;
                int next = first;
                foreach (var (id, p) in ranges)
                {
                    if (p.FirstLine > next || next > last) break;
                    if (p.LastLine < next) continue;
                    CodeLines.TryAdd(id, next);
                    next = p.LastLine + 1;
                }
                if (next <= last) return m.Value;
            }
        }
        return null;
    }

    public Turn Validate(string answer, TurnState state, string scope = "document", string? coverage = null)
    {
        var parsed = Parse(answer, 1, Sources.Count);
        Cited.Clear();
        Cited.UnionWith(parsed.ids);
        if (reviewSources != null && Cited.RemoveWhere(id => !reviewSources.Contains(id)) > 0)
            parsed.invalid = true;
        CodeLines.Clear();
        string? unsupported = state == TurnState.Complete ? CheckLines(answer) : null;
        if (state == TurnState.Complete && (parsed.invalid || Cited.Count == 0 || unsupported != null)) state = TurnState.InvalidReference;
        if (state == TurnState.Complete && partialReview) state = TurnState.PartialReview;
        var note = Cited.Count == 0 ? "일치하는 인용 번호가 없습니다." :
            "인용한 원문 위치\n" + string.Join("\n", Cited.Order().Select(i => $"[{i}] {Sources[i - 1].FileName}   {Sources[i - 1].Location}"));
        if (parsed.invalid) note = "범위를 벗어난 인용이 있습니다. 원문을 확인하세요.\n" + note;
        if (unsupported != null) note = $"인용한 원문에서 확인할 수 없는 코드 위치 · {unsupported}\n" + note;
        return new("assistant", answer, state, scope, coverage == null ? note : coverage + "\n" + note);
    }
}
