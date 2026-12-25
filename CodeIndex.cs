using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MyMuse;

internal sealed record CodeBlock(int File, int First, int Last, string Name, string Text, string[] Definitions, string[] Terms,
    string[] Errors)
{
    public string Location => $"{First}~{Last}행" + (Definitions.Length == 0 ? "" : " · " + string.Join(", ", Definitions.Take(4)));
    public string Title => $"{(Errors.Length == 0 ? "" : "⚠ ")}{Name}   {Location}";
    public string Content => Errors.Length == 0 ? Text : $"C# 구문 진단\n{string.Join('\n', Errors)}\n{Text}";
}

internal sealed class CodeIndex
{
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    static readonly Regex Token = new(@"[\p{L}_][\p{L}\p{N}_]{1,100}|\d{3,10}", RegexOptions.CultureInvariant);
    static readonly Regex Declaration = new(
        @"^\s*(?:(?:public|private|protected|internal|export|default|static|virtual|override|async|final|abstract|sealed|open|pub|inline|suspend|unsafe|partial|const|readonly)\s+)*(?:(?:class|def|interface|enum|struct|record|function|func|fn|fun|type|trait|module|let|var|namespace|object|protocol)\s+|(?:[\w<>\[\],?.:*&]+\s+){0,3}(?=[\w$]+\s*(?:\(|=\s*(?:async\s*)?\(?[^;]*=>)))(?<name>[\w$]+)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    static readonly Regex CppMethod = new(
        @"^\s*(?!(?:return|throw|if|while|for|switch|case|else|new|delete|co_return)\b)(?:(?:[\w:<>,*&]+\s+){1,8}[*&]*(?:[\w<>]+::)*(?<name>~?\w+)|(?:\w+::)*(?<type>\w+)::(?<name>~?\k<type>))\s*\(",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    static readonly Regex StackLocation = new(@"(?<![\w./-])/?(?<file>(?:[\w.-]+/)*[\w.-]+\.\w{1,10})(?::(?:line\s*)?|\(|,\s*line\s+)(?<line>\d+)(?:\s*[~–-]\s*(?<end>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Qualified = new(@"\b(?:[a-zA-Z_]\w*?::)+[a-zA-Z_][a-zA-Z_0-9]*", RegexOptions.CultureInvariant);
    static readonly Regex HangulBoundary = new(@"(?<=[a-zA-Z_0-9])(?=[가-힣])|(?<=[가-힣])(?=[a-zA-Z_])");
    static readonly HashSet<string> Noise = new(Names)
    {
        "if","for","do","while","try","new","get","set","return","else","switch","using","foreach","case","catch","in","of",
        "from","int","bool","string","void","object","task","async","await","true","false","null","class","function","const",
        "let","var","def","public","private","internal","static","this","self","the","and","to","is","at","or","as","file",
        "분석","검토","코드","원인","관련","오류","있어","위해","찾아","있는","수정","해주세요","알려줘","이미지","파일","프로젝트"
    };
    public SourceSelection Selection { get; }
    public List<CodeBlock> Blocks { get; } = [];
    public int Errors { get; private set; }
    public int Symbols { get; private set; }
    readonly Dictionary<string, List<int>> definitions = new(Names);
    readonly Dictionary<string, List<int>> references = new(Names);

    static string[] Words(string text, int count) => Token.Matches(text).Select(m => m.Value)
        .Where(w => !Noise.Contains(w)).Distinct(Names).Take(count).ToArray();

    internal CodeIndex(SourceSelection selection, CancellationToken ct)
    {
        Selection = selection;
        for (int i = 0; i < selection.Files.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            Index(i, selection.Files[i], ct);
        }
        static void Add(Dictionary<string, List<int>> map, string name, int i)
        {
            if (!map.TryGetValue(name, out var items)) map[name] = items = [];
            items.Add(i);
        }
        for (int i = 0; i < Blocks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var b = Blocks[i];
            foreach (var name in b.Definitions) Add(definitions, name, i);
            foreach (var name in b.Terms) Add(references, name, i);
        }
        Symbols = Blocks.Sum(b => b.Definitions.Length);
    }

    void Index(int index, SourceFile file, CancellationToken ct)
    {
        var defs = new List<(int line, string name)>();
        var issues = new List<(int line, string error)>();
        if (file.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var tree = CSharpSyntaxTree.ParseText(string.Join('\n', file.Lines), cancellationToken: ct);
            foreach (var member in tree.GetRoot(ct).DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                var names = member switch
                {
                    BaseTypeDeclarationSyntax t => new[] { t.Identifier },
                    MethodDeclarationSyntax m => [m.Identifier],
                    ConstructorDeclarationSyntax c => [c.Identifier],
                    PropertyDeclarationSyntax p => [p.Identifier],
                    FieldDeclarationSyntax f => f.Declaration.Variables.Select(v => v.Identifier).ToArray(),
                    DelegateDeclarationSyntax d => [d.Identifier],
                    _ => []
                };
                foreach (var token in names.Where(t => !t.IsMissing))
                    defs.Add((token.GetLocation().GetLineSpan().StartLinePosition.Line + 1, token.ValueText));
            }
            foreach (var diagnostic in tree.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).Take(30))
            {
                int line = diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;
                issues.Add((line, $"{line}행 {diagnostic.Id} {diagnostic.GetMessage(System.Globalization.CultureInfo.CurrentCulture)}"));
            }
        }
        else
        {
            bool cpp = Path.GetExtension(file.Name).ToUpperInvariant() is ".CPP" or ".H" or ".HPP" or ".C" or ".CC" or ".CU";
            for (int i = 0; i < file.Lines.Length; i++)
            {
                var row = file.Lines[i];
                if (row.Length > 500) continue;
                var match = Declaration.Match(row);
                // Calls such as "return Detect(frame);" aren't function definitions.
                if (cpp && row.Contains('(') && (!match.Success ||
                    row.AsSpan(match.Length).TrimStart().StartsWith("(", StringComparison.Ordinal)))
                    match = CppMethod.Match(row);
                if (match.Success && !Noise.Contains(match.Groups["name"].Value))
                    defs.Add((i + 1, match.Groups["name"].Value));
            }
        }
        Errors += issues.Count;
        var starts = defs.Select(d => d.line).ToHashSet();
        var byLine = defs.ToLookup(d => d.line, d => d.name);
        var text = new StringBuilder();
        int first = 1;
        void Flush(int last)
        {
            if (text.Length == 0) return;
            string content = text.ToString().TrimEnd();
            string[] symbols = Enumerable.Range(first, last - first + 1).SelectMany(i => byLine[i]).Distinct(Names).ToArray();
            string[] diagnostics = issues.Where(x => x.line >= first && x.line <= last).Select(x => x.error).ToArray();
            string raw = Regex.Replace(content, @"(?m)^\d+ \| ", "");
            Blocks.Add(new(index, first, last, file.Name, content, symbols, Words(raw, 350), diagnostics));
            text.Clear();
        }
        for (int i = 1; i <= file.Lines.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var line = file.Lines[i - 1];
            if (text.Length > 0 && (i - first >= 52 || text.Length + line.Length > 2200 || (i - first >= 12 && starts.Contains(i))))
            {
                Flush(i - 1);
                first = i;
            }
            while (line.Length > 2000)
            {
                int cut = char.IsHighSurrogate(line[1999]) ? 1999 : 2000;
                text.Append(i).Append(" | ").Append(line.AsSpan(0, cut));
                Flush(i);
                first = i;
                line = line[cut..];
            }
            text.Append(i).Append(" | ").AppendLine(line);
        }
        Flush(file.Lines.Length);
    }

    public IEnumerable<CodeBlock> Related(CodeBlock block)
    {
        var found = new HashSet<int>();
        foreach (var name in block.Terms)
            if (definitions.TryGetValue(name, out var matches) && matches.Count <= 16)
                foreach (var i in matches) if (Blocks[i] != block && found.Add(i)) yield return Blocks[i];
        foreach (var name in block.Definitions)
            if (references.TryGetValue(name, out var matches))
                foreach (var i in matches.Take(30)) if (Blocks[i] != block && found.Add(i)) yield return Blocks[i];
    }

    internal static int OcrFocus(string text, string question)
    {
        var location = StackLocation.Match(text.Replace('\\', '/'));
        if (location.Success) return location.Index;
        foreach (string word in Words(HangulBoundary.Replace(question, " "), 30).OrderByDescending(w => w.Length))
        {
            int offset = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (offset >= 0) return offset;
        }
        return -1;
    }

    // The regex finds the last path token. Match names containing spaces against the original
    // text up to the line separator so surrounding Korean prose never becomes part of the path.
    internal static bool MatchesPath(string source, string token, string text, int end)
    {
        if (Names.Equals(source, token) || source.EndsWith("/" + token, StringComparison.OrdinalIgnoreCase)) return true;
        if (!source.Contains(' ')) return false;
        bool EndsWith(string name) => end >= name.Length && text.AsSpan(0, end).EndsWith(name, StringComparison.OrdinalIgnoreCase) &&
            (end == name.Length || !char.IsLetterOrDigit(text[end - name.Length - 1]));
        if (EndsWith(source)) return true;
        string basename = Path.GetFileName(source);
        return EndsWith(basename) && (end == basename.Length || text[end - basename.Length - 1] != '/');
    }

    readonly record struct Location(string Name, int First, int Last, string Text, int PathEnd);
    static IEnumerable<Location> Locations(string text)
    {
        text = text.Replace('\\', '/');
        foreach (Match m in StackLocation.Matches(text).Take(20))
            if (int.TryParse(m.Groups["line"].Value, out int first) && first > 0)
            {
                var file = m.Groups["file"];
                yield return new(file.Value, first, int.TryParse(m.Groups["end"].Value, out int last) ? Math.Max(first, last) : first,
                    text, file.Index + file.Length);
            }
    }

    public List<CodeBlock> Rank(string question, string ocr, CancellationToken ct)
    {
        // OCR often renders a small period between a basename and extension as a middle dot.
        // Only normalize a search copy. The original transcription remains available for inspection.
        ocr = Regex.Replace(ocr, @"(?<=[\w-])[•·](?=[A-Za-z]{1,10}(?:\b|:))", ".");
        string[] terms = Words(HangulBoundary.Replace(question, " ") + "\n" + question, 45);
        string[] qualified = Qualified.Matches(question).Select(m => m.Value).Distinct(Names).Take(10).ToArray();
        string[] visual = Words(ocr, 96);
        var locations = Locations(ocr).ToArray();
        var requested = Locations(question).ToArray();
        var scores = new double[Blocks.Count];
        void Score(string[] words, double weight)
        {
            foreach (string word in words)
            {
                ct.ThrowIfCancellationRequested();
                if (definitions.TryGetValue(word, out var d)) foreach (int i in d) scores[i] += weight * 18;
                if (references.TryGetValue(word, out var r))
                    foreach (int i in r) scores[i] += weight * (4 + 8 / Math.Sqrt(r.Count));
            }
        }
        Score(terms, 1);
        Score(visual, .7);
        for (int i = 0; i < Blocks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var b = Blocks[i];
            if (locations.Any(x => Matches(b, x))) scores[i] += 85;
            if (qualified.Any(name => b.Text.Contains(name, StringComparison.Ordinal))) scores[i] += 150;
            foreach (string word in terms)
                if (b.Name.Contains(word, StringComparison.OrdinalIgnoreCase)) scores[i] += 6;
                else if (word.Length >= 3 && b.Text.Contains(word, StringComparison.OrdinalIgnoreCase)) scores[i] += 1.4;
            if (b.Errors.Length > 0) scores[i] += 9;
            if (b.Definitions.Length > 0) scores[i] += 1;
            if (b.First == 1) scores[i] += .4;
        }
        var sorted = Enumerable.Range(0, Blocks.Count).OrderByDescending(i => scores[i]).ToList();
        var result = new List<CodeBlock>();
        var included = new HashSet<CodeBlock>();
        void Include(CodeBlock b) { if (included.Add(b)) result.Add(b); }
        // Preserve explicit editor selections in source order, even across many blocks.
        static bool Matches(CodeBlock b, Location x) =>
            b.First <= x.Last && b.Last >= x.First && (MatchesPath(b.Name, x.Name, x.Text, x.PathEnd) ||
                x.Name.EndsWith("/" + b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var x in requested)
            foreach (var block in Blocks.Where(b => Matches(b, x)).OrderByDescending(b => Names.Equals(b.Name, x.Name)))
                Include(block);
        foreach (int i in sorted.Where(i => scores[i] >= 6).Take(3)) Include(Blocks[i]);
        foreach (int i in sorted.Where(i => scores[i] >= 6).Take(3))
        {
            var b = Blocks[i];
            foreach (var other in Related(b).OrderByDescending(x => x.File != b.File).Take(4)) Include(other);
            if (i > 0 && Blocks[i - 1].File == b.File) Include(Blocks[i - 1]);
            if (i + 1 < Blocks.Count && Blocks[i + 1].File == b.File) Include(Blocks[i + 1]);
        }
        foreach (int i in sorted.DistinctBy(i => Blocks[i].File)) Include(Blocks[i]);
        foreach (int i in sorted) Include(Blocks[i]);
        return result;
    }
}
