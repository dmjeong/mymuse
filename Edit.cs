using System.Text.RegularExpressions;
namespace MyMuse;

public sealed class Edit
{
    public string PathName { get; }
    public string Original { get; }
    public string? Backup { get; private set; }
    readonly byte[] raw;
    byte[]? applied;

    static void Check(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path[2..].Contains(':')) throw new IOException("로컬 파일만 허용합니다.");
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("연결 경로는 수정할 수 없습니다.");
    }

    public Edit(string projectRoot, string path)
    {
        PathName = Path.GetFullPath(path);
        var root = Path.GetFullPath(projectRoot);
        var relative = Path.GetRelativePath(root, PathName);
        if (!Directory.Exists(root) || Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("선택한 프로젝트 폴더 안의 파일만 변경할 수 있습니다.");
        Check(PathName);
        if (!Regex.IsMatch(PathName, @"\.(cs|py|txt|md|jsx?|tsx?|xaml|json|css|html|xml)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || new FileInfo(PathName).Length > 64000) throw new IOException("64 KB 이하 텍스트 소스만 허용합니다.");
        raw = File.ReadAllBytes(PathName);
        Original = new UTF8Encoding(false, true).GetString(raw).TrimStart('\ufeff');
        if (Original.Contains('\0')) throw new IOException("바이너리 파일은 수정할 수 없습니다.");
    }

    internal bool MatchesSnapshot(byte[] digest) => SHA256.HashData(raw).SequenceEqual(digest);

    internal string WithSelection(string snapshot, int from, int to, string draft)
    {
        if (from < 0 || to <= from || to > snapshot.Length || Original.ReplaceLineEndings("\n") != snapshot)
            throw new IOException("원본과 편집기의 범위를 대조할 수 없습니다. 새로 고침 후 다시 선택하세요.");
        // WPF uses normalized offsets. Preserve untouched bytes, including mixed CRLF and LF.
        int start = -1, end = 0;
        for (int i = 0; i < to; i++)
        {
            if (i == from) start = end;
            if (Original.AsSpan(end).StartsWith("\r\n", StringComparison.Ordinal)) end++;
            end++;
        }
        string newline = Original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (snapshot[to - 1] != '\n' && draft.EndsWith('\n')) draft = draft[..^1];
        return Original[..start] + draft.ReplaceLineEndings(newline) + Original[end..];
    }

    public string Changes(string value)
    {
        if (value == Original) return "변경 사항 없음";
        var a = Original.ReplaceLineEndings("\n").Split('\n');
        var b = value.ReplaceLineEndings("\n").Split('\n');
        int first = 0, end = 0;
        while (first < Math.Min(a.Length, b.Length) && a[first] == b[first]) first++;
        if (first == a.Length && first == b.Length) return "줄바꿈 형식 변경";
        while (end < Math.Min(a.Length, b.Length) - first && a[^(end + 1)] == b[^(end + 1)]) end++;
        return $"{first + 1}행부터 변경된 구간   ·   원본 {a.Length - first - end}줄 → 새 내용 {b.Length - first - end}줄";
    }

    void Replace(byte[] expected, byte[] data, Func<string, byte[], bool> verify)
    {
        Check(PathName);
        string prefix = PathName + "." + Guid.NewGuid().ToString("N");
        string temp = prefix + ".tmp", backup = prefix + ".bak";
        try
        {
            File.WriteAllBytes(temp, data);
            Check(PathName);
            using (var current = new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (current.Length != expected.Length) throw new IOException("원본이 변경되어 중단했습니다.");
                var bytes = new byte[expected.Length];
                current.ReadExactly(bytes);
                if (!bytes.SequenceEqual(expected)) throw new IOException("원본이 변경되어 중단했습니다.");
                File.Replace(temp, PathName, backup);
            }
            Backup = backup;
            try
            {
                if (Matches(backup, expected) && verify(PathName, data)) return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try
            {
                Check(PathName);
                if (!Matches(PathName, data))
                    throw new IOException("교체 후 파일이 달라졌습니다. 다른 변경을 보존합니다.");
                var before = File.ReadAllBytes(backup);
                File.WriteAllBytes(temp, before);
                File.Replace(temp, PathName, prefix + ".failed");
                if (!Matches(PathName, before)) throw new IOException("복원 검증 실패");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"변경 검증과 자동 복원 실패 • 백업을 확인하세요.\n{backup}\n{ex.Message}", ex);
            }
            throw new IOException("변경 검증에 실패해 교체 직전 파일을 복원했습니다.\n" + backup);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    static bool Matches(string path, byte[] expected) => File.ReadAllBytes(path).SequenceEqual(expected);
    public void Apply(string value) => Apply(value, Matches);
    internal void Apply(string value, Func<string, byte[], bool> verify)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\0')) throw new IOException("비어 있거나 잘못된 텍스트입니다.");
        var data = new UTF8Encoding(false, true).GetBytes((raw.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? "\ufeff" : "") + value);
        if (data.Length > 64000) throw new IOException("새 파일은 64 KB 이하여야 합니다.");
        Replace(raw, data, verify);
        applied = data;
    }
    public void Undo()
    {
        Replace(applied ?? throw new IOException("복구할 변경 없음"), raw, Matches);
        applied = null;
    }
}
