using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
namespace MyMuse;

public sealed class Engine : IInference, IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, byte[] info, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    IntPtr job;
    Process? child;
    HttpClient? api;
    string? file;
    public bool Ready => api != null && child is { HasExited: false };
    public async Task Start(string exe, string model, Options o, CancellationToken ct, string? projector = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        file = Path.Combine(Path.GetDirectoryName(exe)!, Guid.NewGuid() + ".key");
        File.WriteAllText(file, key);
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("LLAMA_ARG_", StringComparison.OrdinalIgnoreCase)).ToArray()) psi.Environment.Remove(k);
        foreach (string a in new[] { "-m", model, "-a", "glimmer", "--host", "127.0.0.1", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--api-key-file", file, "--offline", "--no-webui", "--no-slots", "-c", o.Context.ToString(System.Globalization.CultureInfo.InvariantCulture), "-np", "1", "-fa", "auto", "--fit", "on", "--fit-target", "1536" }) psi.ArgumentList.Add(a);
        if (o.Cpu) { psi.ArgumentList.Add("-ngl"); psi.ArgumentList.Add("0"); }
        if (o.Vision)
        {
            foreach (string a in new[] { "--mmproj", projector ?? Path.Combine(o.Folder, Assets.Vision), "--image-max-tokens", "1024", "--no-mmproj-offload" }) psi.ArgumentList.Add(a);
        }
        else psi.ArgumentList.Add("--no-mmproj");
        job = CreateJobObject(0, null);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, x64: KILL_ON_JOB_CLOSE
        byte[] info = new byte[144]; info[17] = 0x20;
        if (!SetInformationJobObject(job, 9, info, info.Length)) throw new IOException("엔진 관리 초기화 실패");
        child = Process.Start(psi)!;
        if (!AssignProcessToJobObject(job, child.Handle)) { child.Kill(); throw new IOException("프로세스 연결 실패"); }
        string last = "";
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) last = e.Data.Replace(key, "***"); };
        child.BeginErrorReadLine(); child.BeginOutputReadLine();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));
        var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        try
        {
            while (true)
            {
                await Task.Delay(350, timeout.Token);
                if (child.HasExited) throw new IOException($"엔진 종료 ({child.ExitCode}) {last}");
                try
                {
                    using var health = await client.GetAsync("health", timeout.Token);
                    if (!health.IsSuccessStatusCode) continue;
                    var models = await client.GetFromJsonAsync<JsonElement>("v1/models", timeout.Token);
                    if (!models.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetString() == "glimmer")) throw new IOException("모델 불일치");
                    File.Delete(file); api = client; return;
                }
                catch (HttpRequestException) { }
            }
        }
        catch { client.Dispose(); throw; }
    }
    public double Speed { get; private set; }
    static object TemplateOptions(bool deep) => new { reasoning_effort = deep ? "high" : "low" };
    static List<object> Messages(IEnumerable<Turn> turns) => turns.Select(t => (object)new { t.role, t.content }).ToList();

    internal static List<object> FormatMessages(List<Turn> turns, IReadOnlyList<string>? images)
    {
        var messages = Messages(turns);
        if (images is not { Count: > 0 }) return messages;
        if (images.Count > ScreenImage.MaxCount || images.Any(s => !s.StartsWith("data:image/png;base64,", StringComparison.Ordinal)))
            throw new IOException("로컬에서 준비한 PNG 이미지를 최대 4장까지 보낼 수 있습니다.");
        var parts = new List<object>();
        foreach (var url in images) parts.Add(new { type = "image_url", image_url = new { url } });
        parts.Add(new { type = "text", text = turns[^1].content });
        messages[^1] = new { role = "user", content = parts };
        return messages;
    }

    public async Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false)
    {
        var client = api ?? throw new IOException("엔진 연결이 끊어졌습니다.");
        using var template = await client.PostAsJsonAsync("apply-template",
            new { messages = Messages(turns), chat_template_kwargs = TemplateOptions(deep), add_generation_prompt = true }, ct);
        template.EnsureSuccessStatusCode();
        var rendered = await template.Content.ReadFromJsonAsync<JsonElement>(ct);
        using var tokens = await client.PostAsJsonAsync("tokenize",
            new { content = rendered.GetProperty("prompt").GetString(), add_special = true, parse_special = true }, ct);
        tokens.EnsureSuccessStatusCode();
        return (await tokens.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("tokens").GetArrayLength();
    }
    public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        => Generate(turns, images, receive, limit, deep, null, ct);

    public Task<TurnState> StreamJson(List<Turn> turns, IReadOnlyList<string> images, Action<string> receive,
        int limit, JsonElement schema, CancellationToken ct) => Generate(turns, images, receive, limit, false, schema, ct);

    async Task<TurnState> Generate(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, int limit, bool deep, JsonElement? schema, CancellationToken ct)
    {
        Speed = 0;
        var messages = FormatMessages(turns, images);
        var data = new Dictionary<string, object>
        {
            ["model"] = "glimmer", ["messages"] = messages, ["stream"] = true, ["max_tokens"] = limit,
            ["temperature"] = schema == null ? 1.0 : .25, ["top_p"] = .95, ["top_k"] = 64, ["chat_template_kwargs"] = TemplateOptions(deep)
        };
        if (schema != null) data["response_format"] = new { type = "json_object", schema };
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/chat/completions")
        {
            Content = JsonContent.Create(data)
        };
        using var response = await api!.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw new IOException($"추론 오류 {(int)response.StatusCode} • 입력 길이와 모델 설정을 확인하세요.");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        return await ReadStream(reader, receive, ct, speed => Speed = speed);
    }

    public static async Task<TurnState> ReadStream(TextReader reader, Action<string> receive, CancellationToken ct, Action<double>? updateSpeed = null)
    {
        TurnState end = TurnState.Interrupted;
        while (await reader.ReadLineAsync(ct) is string line)
        {
            ct.ThrowIfCancellationRequested();
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var body = line[5..].Trim();
            if (body == "[DONE]") return end;
            if (body.Length == 0) continue;
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.TryGetProperty("timings", out var tm) && tm.TryGetProperty("predicted_per_second", out var sp) && sp.ValueKind == JsonValueKind.Number) updateSpeed?.Invoke(sp.GetDouble());
            if (root.TryGetProperty("error", out _) || !root.TryGetProperty("choices", out var choices)) throw new IOException("응답 오류");
            if (choices.GetArrayLength() == 0) continue;
            var item = choices[0];
            if (item.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object &&
                delta.TryGetProperty("content", out var part) && part.ValueKind == JsonValueKind.String)
                receive(part.GetString()!);
            ct.ThrowIfCancellationRequested();
            if (item.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String)
                end = reason.GetString() switch
                {
                    "stop" => TurnState.Complete,
                    "length" => TurnState.Truncated,
                    _ => TurnState.Interrupted
                };
        }
        throw new IOException("응답 연결이 중단되었습니다.");
    }
    public void Dispose()
    {
        api?.Dispose(); api = null;

        try { if (child is { HasExited: false }) { child.Kill(true); child.WaitForExit(3000); } } catch { }
        if (job != 0) { CloseHandle(job); job = 0; }
        child?.Dispose(); child = null;
        if (file != null) try { File.Delete(file); } catch { }
    }
}
