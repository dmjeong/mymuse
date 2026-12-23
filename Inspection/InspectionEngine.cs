using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyMuse;

// Values and order form the worker protocol. Only validated integers cross it.
internal enum InspectMode { Local, Dark, Bright, Reference, Below, Above, Scratch, SplitBelow, SplitAbove }

internal sealed record Recipe(InspectMode Mode, int Threshold, int Radius, int MinArea, int MaxArea, int CloseRadius, int OpenRadius = 0)
{
    internal static readonly string[] Labels = ["밝고 어두운 결함", "어두운 점 · 얼룩", "밝은 점 · 이물", "정상 영상과 차이", "어두운 영역 전체", "밝은 영역 전체", "길쭉한 긁힘", "붙은 원형 물체 · 어두움", "붙은 원형 물체 · 밝음"];
    internal static Recipe Default => new(InspectMode.Local, 28, 12, 12, 0, 0);
    internal bool UsesRadius => Mode is not (InspectMode.Reference or InspectMode.Below or InspectMode.Above);
    internal void Validate(bool hasReference)
    {
        if (!Enum.IsDefined(Mode) || Threshold is < 1 or > 254 || Radius is < 1 or > 63 ||
            MinArea is < 1 or > 25000000 || MaxArea is < 0 or > 25000000 || (MaxArea > 0 && MaxArea < MinArea) ||
            CloseRadius is < 0 or > 6 || OpenRadius is < 0 or > 12)
            throw new InvalidDataException("임계값 1~254, 반경 1~63, 최소 면적 1 이상, 최대 면적 0 또는 최소 이상, 열기 0~12, 닫기 0~6을 입력하세요.");
        if (Mode == InspectMode.Reference && !hasReference)
            throw new InvalidDataException("정상 영상을 선택하세요. 검사 영역 크기와 위치가 일치해야 합니다.");
    }
    internal string Label => $"{Labels[(int)Mode]} · 임계 {Threshold} · 면적 {MinArea}~{(MaxArea == 0 ? "∞" : MaxArea)}" +
        (UsesRadius ? $" · 반경 {Radius}" : "") + $" · 열기 {OpenRadius} · 닫기 {CloseRadius}";
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Detection(int X, int Y, int Width, int Height, int Pixels);

internal sealed record InspectionResult(Recipe Recipe, Detection[] Regions, byte[] Mask)
{
    internal int Pixels => Regions.Sum(r => r.Pixels);
}

internal sealed record InspectionFrame(int Width, int Height, byte[] Bgra)
{
    internal static InspectionFrame From(ScreenImage source)
    {
        Int32Rect rect = source.Region;
        var data = new byte[checked(rect.Width * rect.Height * 4)];
        source.Original.CopyPixels(rect, data, rect.Width * 4, 0);
        return new(rect.Width, rect.Height, data);
    }

    internal void Check()
    {
        if (Width is < 1 or > 20000 || Height is < 1 or > 20000 || Width * Height > 25000000 || Bgra.Length != Width * Height * 4)
            throw new InvalidDataException("검사 영역 크기를 확인하세요.");
    }

    internal BitmapSource Bitmap(byte[]? data = null, bool mask = false)
    {
        var image = BitmapSource.Create(Width, Height, 96, 96, mask ? PixelFormats.Gray8 : PixelFormats.Bgra32,
            null, data ?? Bgra, Width * (mask ? 1 : 4));
        image.Freeze();
        return image;
    }

    internal BitmapSource Overlay(InspectionResult result)
    {
        var data = (byte[])Bgra.Clone();
        void Paint(int i, bool box)
        {
            int offset = 4 * i;
            data[offset] = box ? (byte)40 : (byte)(data[offset] / 3);
            data[offset + 1] = box ? (byte)202 : (byte)(data[offset + 1] / 3);
            data[offset + 2] = box ? (byte)255 : (byte)(170 + data[offset + 2] / 3);
        }
        foreach (var r in result.Regions)
        {
            int padding = Math.Max(2, Math.Max(Width, Height) / 600);
            int x1 = Math.Max(0, r.X - padding), x2 = Math.Min(Width - 1, r.X + r.Width - 1 + padding);
            int y1 = Math.Max(0, r.Y - padding), y2 = Math.Min(Height - 1, r.Y + r.Height - 1 + padding);
            for (int x = x1; x <= x2; x++) { Paint(y1 * Width + x, true); Paint(y2 * Width + x, true); }
            for (int y = y1; y <= y2; y++) { Paint(y * Width + x1, true); Paint(y * Width + x2, true); }
        }
        for (int i = 0; i < result.Mask.Length; i++) if (result.Mask[i] != 0) Paint(i, false);
        return Bitmap(data);
    }

    internal static string ModelImage(BitmapSource source)
    {
        double scale = Math.Min(1, 1280d / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        using var stream = new MemoryStream();
        SavePng(stream, source);
        return "data:image/png;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }

    internal static void SavePng(Stream stream, BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
    }
}

internal sealed class InspectionEngine : IDisposable
{
    internal const string OpenCvVersion = "5.0.0";
    readonly Process process;
    readonly int width, height;
    readonly bool hasReference;
    readonly Stream input, output;
    internal static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(InspectionEngine).Assembly.GetManifestResourceStream("MyMuse." + name)
            ?? throw new IOException("검사 구성 파일이 없습니다. 최신 소스로 다시 빌드하세요."));
        return reader.ReadToEnd().Trim();
    }

    InspectionEngine(InspectionFrame frame, bool reference)
    {
        width = frame.Width;
        height = frame.Height;
        hasReference = reference;
        string file = Path.Combine(AppContext.BaseDirectory, "native", "win-x64", "MyMuse.Inspect.exe");
        using var source = File.OpenRead(file);
        if (Convert.ToHexString(SHA256.HashData(source)) != Resource("worker.sha256"))
            throw new IOException("검사 엔진이 빌드와 일치하지 않습니다. 원본을 복원한 뒤 다시 빌드하세요.");
        process = Process.Start(new ProcessStartInfo(file)
        {
            WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new IOException("OpenCV 검사 엔진을 시작할 수 없습니다.");
        input = process.StandardInput.BaseStream;
        output = process.StandardOutput.BaseStream;
    }

    internal static async Task<InspectionEngine> Start(InspectionFrame frame, InspectionFrame? reference, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        frame.Check();
        reference?.Check();
        if (reference != null && (reference.Width != frame.Width || reference.Height != frame.Height))
            throw new InvalidDataException("정상 영상과 검사 대상의 크기가 다릅니다.");
        var engine = new InspectionEngine(frame, reference != null);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            using var stop = timeout.Token.Register(engine.Kill);
            await engine.Send([0x4d4d4901, frame.Width, frame.Height, reference == null ? 0 : 1], timeout.Token);
            await engine.input.WriteAsync(frame.Bgra, timeout.Token);
            if (reference != null) await engine.input.WriteAsync(reference.Bgra, timeout.Token);
            await engine.input.FlushAsync(timeout.Token);
            return engine;
        }
        catch { engine.Dispose(); ct.ThrowIfCancellationRequested(); throw; }
    }

    ValueTask Send(int[] values, CancellationToken ct) =>
        input.WriteAsync(MemoryMarshal.AsBytes(values.AsSpan()).ToArray(), ct);

    internal async Task<InspectionResult?> Inspect(Recipe p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        p.Validate(hasReference);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var stop = timeout.Token.Register(Kill);
        try
        {
            await Send([(int)p.Mode, p.Threshold, p.Radius, p.MinArea, p.MaxArea, p.CloseRadius, p.OpenRadius], timeout.Token);
            await input.FlushAsync(timeout.Token);
            var header = new byte[4];
            await output.ReadExactlyAsync(header, timeout.Token);
            int count = BitConverter.ToInt32(header);
            if (count == -1) return null;
            if (count is < 0 or > 8192) throw new IOException("검사 엔진 응답 오류");
            var boxes = new byte[20 * count];
            await output.ReadExactlyAsync(boxes, timeout.Token);
            var detections = MemoryMarshal.Cast<byte, Detection>(boxes).ToArray();
            var mask = new byte[width * height];
            await output.ReadExactlyAsync(mask, timeout.Token);
            ct.ThrowIfCancellationRequested();
            return new(p, detections, mask);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new IOException(timeout.IsCancellationRequested ? "검사 시간 초과 · 영역을 줄여 주세요." : "OpenCV 검사 엔진 연결이 끊겼습니다.", ex);
        }
    }
    void Kill()
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    public void Dispose()
    {
        Kill();
        input.Dispose();
        output.Dispose();
        process.Dispose();
    }
}
