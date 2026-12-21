namespace MyMuse;

public static class Configuration
{
    static bool Valid(Options? value) => value is { Context: 8192 or 16384 or 32768 } &&
        !string.IsNullOrWhiteSpace(value.Folder) && Path.IsPathFullyQualified(value.Folder);

    public static Options Read(string path, Options fallback)
    {
        foreach (string file in new[] { path, path + ".bak" })
        {
            if (!File.Exists(file)) continue;
            try
            {
                var value = JsonSerializer.Deserialize<Options>(File.ReadAllText(file));
                if (Valid(value)) return value!;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return fallback;
    }

    public static void Commit(string path, Options value)
    {
        if (!Valid(value)) throw new IOException("모델 경로와 문맥 길이를 확인하세요.");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static async Task Change(string path, Options? running, Options candidate,
        Func<Options, CancellationToken, Task> prepare, Func<Options, CancellationToken, Task> start,
        Action stop, CancellationToken ct, CancellationToken lifetime)
    {
        if (!Valid(candidate)) throw new IOException("모델 경로와 문맥 길이를 확인하세요.");
        // Keep a working engine available until all candidate files pass verification.
        await prepare(candidate, ct);
        ct.ThrowIfCancellationRequested();
        stop();
        try
        {
            await start(candidate, ct);
            ct.ThrowIfCancellationRequested();
            Commit(path, candidate);
        }
        catch (Exception error)
        {
            stop();
            if (running == null || lifetime.IsCancellationRequested) throw;
            try { await start(running, lifetime); }
            catch (Exception rollback)
            {
                stop();
                throw new IOException($"기존 설정은 보존했습니다. 모델 재시작에 실패했습니다.\n{error.Message}\n{rollback.Message}", error);
            }
            throw new IOException($"이전 설정과 모델을 복구했습니다.\n{error.Message}", error);
        }
    }
}
