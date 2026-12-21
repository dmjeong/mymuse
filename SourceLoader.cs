using System.Text.RegularExpressions;

namespace MyMuse;

internal sealed record SourceFile(string Path, string Name, string[] Lines, byte[] Digest);
internal sealed record SourceSelection(string[] Entries, SourceFile[] Files, int Skipped, bool Limited);

internal static class SourceLoader
{
    internal const int MaxFiles = 1500;
    const long MaxBytes = 16 * 1024 * 1024;
    const int FileLimit = 512 * 1024;
    internal const string Extensions = "*.cs;*.xaml;*.csproj;*.sln;*.vb;*.fs;*.py;*.pyi;*.js;*.jsx;*.ts;*.tsx;*.mjs;*.cjs;*.vue;*.svelte;*.html;*.css;*.scss;*.less;*.java;*.kt;*.kts;*.go;*.rb;*.php;*.rs;*.swift;*.dart;*.c;*.h;*.cpp;*.hpp;*.cc;*.cu;*.m;*.mm;*.sql;*.sh;*.ps1;*.lua;*.r;*.scala;*.xml;*.yaml;*.yml;*.json;*.toml;*.proto;*.graphql;*.gradle;*.cmake;*.razor;*.cshtml;*.ipynb;Dockerfile;Makefile;CMakeLists.txt";
    static readonly HashSet<string> Types = Extensions.Split(';').Select(x => x.TrimStart('*')).ToHashSet(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin","obj","node_modules","vendor","dist","build","target","out","coverage","artifacts",
        "__pycache__","venv","packages","bower_components","third_party","generated","debug","release","Pods"
    };
    static readonly Regex Excluded = new(@"(^\.|\.min\.|\.generated\.|\.g\.cs$|\.designer\.cs$|\.lock\.|^package-lock\.|^yarn\.lock|^pnpm-lock\.|secrets?|credentials?|private[-_.]?key|service[-_]?account|^appsettings[.]|^config[.]local|^launchSettings\.|^local\.settings|^id_rsa)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    internal static bool Supported(string path) => Types.Contains(Path.GetExtension(path)) || Types.Contains(Path.GetFileName(path));

    static bool Safe(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path) || path[2..].Contains(':')) return false;
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    // Common, directory-relative .gitignore rules. No git process, project code or build is run.
    record IgnoreRule(string Root, Regex Pattern, bool Negated);
    static List<IgnoreRule> Rules(string dir, List<IgnoreRule> inherited)
    {
        string path = Path.Combine(dir, ".gitignore");
        if (!File.Exists(path) || !Safe(path) || new FileInfo(path).Length > 64 * 1024) return inherited;
        var result = new List<IgnoreRule>(inherited);
        foreach (var line in File.ReadLines(path))
        {
            string rule = line.Trim();
            if (rule.Length is 0 or > 256 || rule[0] == '#') continue;
            bool negated = rule[0] == '!';
            if (negated) rule = rule[1..];
            rule = rule.TrimEnd('/');
            bool relative = rule.Contains('/');
            string regex = Regex.Escape(rule.TrimStart('/')).Replace(@"\*\*/", "(.*/)?", StringComparison.Ordinal)
                .Replace(@"\*\*", ".*", StringComparison.Ordinal).Replace(@"\*", "[^/]*", StringComparison.Ordinal)
                .Replace(@"\?", "[^/]", StringComparison.Ordinal);
            result.Add(new(dir, new Regex((relative ? "^" : "(^|/)") + regex + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100)), negated));
        }
        return result;
    }

    static bool IsIgnored(string path, List<IgnoreRule> rules)
    {
        bool skip = false;
        foreach (var rule in rules)
            if (rule.Pattern.IsMatch(Path.GetRelativePath(rule.Root, path).Replace('\\', '/'))) skip = !rule.Negated;
        return skip;
    }

    static string Decode(byte[] bytes)
    {
        using var sr = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
        string text = sr.ReadToEnd();
        if (text.Contains('\0') || text.Contains("-----BEGIN PRIVATE KEY-----", StringComparison.Ordinal))
            throw new InvalidDataException("바이너리 또는 개인 키 파일");
        return text;
    }

    internal static SourceSelection Load(IEnumerable<string> entries, CancellationToken ct)
    {
        var paths = entries.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var files = new List<SourceFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        int skipped = 0;
        bool limited = false;

        void Collect(string path, string root, string prefix, List<IgnoreRule> rules, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (limited) return;
            try
            {
                string name = Path.GetFileName(path);
                var attrs = File.GetAttributes(path);
                if (depth > 40 || (attrs & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden)) != 0 ||
                    Excluded.IsMatch(name) || IsIgnored(path, rules) || (depth == 0 && !Safe(path))) { skipped++; return; }
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (depth > 0 && Ignored.Contains(name)) { skipped++; return; }
                    var nested = Rules(path, rules);
                    foreach (var child in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.OrdinalIgnoreCase))
                    {
                        if (limited) break;
                        Collect(child, root, prefix, nested, depth + 1);
                    }
                    return;
                }
                if (!Supported(path) || !seen.Add(path)) { skipped++; return; }
                long length = new FileInfo(path).Length;
                if (length is > FileLimit or 0) { skipped++; return; }
                if (files.Count >= MaxFiles || bytes + length > MaxBytes) { limited = true; return; }
                using var stream = File.OpenRead(path);
                if (stream.Length != length) { skipped++; return; }
                byte[] raw = new byte[length];
                stream.ReadExactly(raw);
                var lines = Decode(raw).ReplaceLineEndings("\n").Split('\n');
                if (lines.All(string.IsNullOrWhiteSpace) || lines.Length > 30000) { skipped++; return; }
                string label = prefix + Path.GetRelativePath(root, path).Replace('\\', '/');
                files.Add(new(path, label, lines, SHA256.HashData(raw)));
                bytes += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException) { skipped++; }
        }

        int ordinal = 0;
        foreach (var p in paths)
        {
            ordinal++;
            bool folder = Directory.Exists(p);
            string prefix = paths.Length > 1 && (folder || paths.Count(x => string.Equals(Path.GetFileName(x), Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)) > 1)
                ? $"선택{ordinal}/" : "";
            Collect(p, folder ? p : Path.GetDirectoryName(p)!, prefix, [], 0);
        }
        if (files.Count == 0) throw new IOException("읽을 수 있는 소스 파일이 없습니다. 파일 형식, 제외 규칙과 용량을 확인하세요.");
        return new(paths, files.ToArray(), skipped, limited);
    }
}
