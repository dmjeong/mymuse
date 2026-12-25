using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MyMuse;

// A frozen, metadata-free snapshot. Only the selected area is passed to OCR or generation.
internal sealed record ScreenImage(string Name, BitmapSource Original, Int32Rect Region, BitmapSource Preview,
    string DataUrl, string Ocr, string Language, string Palette)
{
    internal const int MaxCount = 4;
    // Up to two large inputs can each have two additional detail views.
    internal const int MaxViews = 6;
    internal const int ImageBudget = 1024 + 96;
    internal const string Filter = "*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff";
    public bool IsCropped => Region.Width != Original.PixelWidth || Region.Height != Original.PixelHeight;
    internal const string Edited = "사용자 확인";
    internal string TextOrigin => Language == Edited ? "직접 수정한 문자" : "Windows 자동 OCR";
    public string Size => $"{Region.Width}×{Region.Height}" + (IsCropped ? " · 선택 영역" : "");
    public static bool Supports(string path) => Filter.Split(';').Any(x => path.EndsWith(x[1..], StringComparison.OrdinalIgnoreCase));
    static void Check(BitmapSource source)
    {
        if (source.PixelWidth < 1 || source.PixelHeight < 1 || source.PixelWidth > 20000 || source.PixelHeight > 20000 ||
            (long)source.PixelHeight * source.PixelWidth > 25_000_000) throw new IOException("이미지는 2,500만 화소와 한 변 20,000픽셀 이하여야 합니다.");
    }

    static BitmapSource Fit(BitmapSource source, int longest)
    {
        double scale = Math.Min(1, (double)longest / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale == 1) return source;
        var fitted = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        fitted.Freeze();
        return fitted;
    }

    internal static BitmapSource Snapshot(BitmapSource bitmap)
    {
        // Keep 1:1 coordinates for OpenCV and ROI export. Only the model and OCR get smaller copies.
        Check(bitmap);
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
        int stride = bitmap.PixelWidth * 4;
        byte[] pixels = new byte[stride * bitmap.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int bg = 255 - pixels[i + 3];
            for (int j = i; j < i + 3; j++) pixels[j] = (byte)Math.Min(255, pixels[j] + bg);
            pixels[i + 3] = 255;
        }
        var copy = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        copy.Freeze();
        return copy;
    }

    internal static BitmapSource Read(string path)
    {
        using var file = File.OpenRead(path);
        if (!Supports(path) || file.Length > 25 * 1024 * 1024) throw new IOException("PNG, JPEG, BMP, TIFF 이미지 한 장당 25 MB까지 지원합니다.");
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
        if (decoder.Frames.Count != 1) throw new IOException("여러 페이지 이미지입니다. 분석할 페이지를 한 장씩 내보내세요.");
        var frame = decoder.Frames[0];
        Check(frame);
        int orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("/app1/ifd/{ushort=274}") is ushort value) orientation = value;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        BitmapSource source = frame;
        if (orientation is >= 2 and <= 8)
        {
            var transform = new TransformGroup();
            if (orientation is 2 or 4 or 5 or 7) transform.Children.Add(new ScaleTransform(-1, 1));
            transform.Children.Add(new RotateTransform(orientation switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 }));
            source = new TransformedBitmap(frame, transform);
        }
        return Snapshot(source);
    }

    internal static Int32Rect Full(BitmapSource bitmap) => new(0, 0, bitmap.PixelWidth, bitmap.PixelHeight);
    internal static Int32Rect Selection(Point from, Point to, Size displayed, BitmapSource original)
    {
        if (displayed.Width <= 0 || displayed.Height <= 0) return Int32Rect.Empty;
        double sx = original.PixelWidth / displayed.Width, sy = original.PixelHeight / displayed.Height;
        int x = Math.Clamp((int)Math.Floor(Math.Min(from.X, to.X) * sx), 0, original.PixelWidth);
        int y = Math.Clamp((int)Math.Floor(Math.Min(from.Y, to.Y) * sy), 0, original.PixelHeight);
        int w = Math.Clamp((int)Math.Ceiling(Math.Max(from.X, to.X) * sx), x, original.PixelWidth) - x;
        int h = Math.Clamp((int)Math.Ceiling(Math.Max(from.Y, to.Y) * sy), y, original.PixelHeight) - y;
        return w >= 8 && h >= 8 ? new(x, y, w, h) : Int32Rect.Empty;
    }

    internal static async Task<ScreenImage> Create(string name, BitmapSource original, Int32Rect area, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (area.IsEmpty || !original.IsFrozen || area.X < 0 || area.Y < 0 ||
            area.X + (long)area.Width > original.PixelWidth || area.Y + (long)area.Height > original.PixelHeight)
            throw new IOException("다시 영역을 선택하세요.");
        var crop = new CroppedBitmap(original, area);
        crop.Freeze();
        var preview = Fit(crop, 1600);
        string url = Encode(preview);
        var (text, language) = await Recognize(crop, ct);
        ct.ThrowIfCancellationRequested();
        return new(name, original, area, preview, url, text, language, PixelAnalysis.Palette(preview));
    }

    static string Encode(BitmapSource preview)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
        using var stream = new MemoryStream();
        png.Save(stream);
        return "data:image/png;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }

    // Coordinates are relative to the selected region, never to the rest of a cropped screenshot.
    internal sealed record Detail(int Source, Int32Rect Area)
    {
        internal string Description => $"[{Source + 1}] x={Area.X}, y={Area.Y}, {Area.Width}×{Area.Height}";

        internal string Render(IReadOnlyList<ScreenImage> images, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var image = images[Source];
            var rect = Area;
            if (rect.X < 0 || rect.Y < 0 || rect.X + rect.Width > image.Region.Width || rect.Y + rect.Height > image.Region.Height)
                throw new IOException("확대 영역이 선택 범위를 벗어났습니다.");
            rect.X += image.Region.X;
            rect.Y += image.Region.Y;
            var crop = new CroppedBitmap(image.Original, rect);
            crop.Freeze();
            return Encode(Fit(crop, 1600));
        }
    }

    internal IEnumerable<Detail> Details(int index, int count)
    {
        int w = Region.Width, h = Region.Height;
        if (Math.Max(w, h) < 1280 || Math.Min(w, h) < 64) yield break;
        if (count == 4 && (long)w * h < 2_400_000 && Math.Max(w, h) < 2600) yield break;
        // Overlap at seams so a small label or flaw straddling an edge stays visible.
        bool grid = count == 4 && Math.Max(w, h) < 2.4 * Math.Min(w, h);
        int cols = grid ? 2 : w >= h ? count : 1, rows = count / cols;
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            int dx = Math.Min(64, w / cols / 16), dy = Math.Min(64, h / rows / 16);
            int left = Math.Max(0, col * w / cols - dx), top = Math.Max(0, row * h / rows - dy);
            int right = Math.Min(w, (col + 1) * w / cols + dx), bottom = Math.Min(h, (row + 1) * h / rows + dy);
            yield return new(index, new(left, top, right - left, bottom - top));
        }
    }

    static async Task<(string text, string language)> Recognize(BitmapSource source, CancellationToken ct)
    {
        try
        {
            var languages = OcrEngine.AvailableRecognizerLanguages;
            var language = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? (languages.Count > 0 ? languages[0] : null);
            if (language == null || OcrEngine.TryCreateFromLanguage(language) is not OcrEngine reader) return ("", "OCR 언어 팩 없음");
            int maxDimension = Math.Min(3200, (int)OcrEngine.MaxImageDimension);
            var bitmap = Fit(source, maxDimension);
            // Enlarge UI glyphs for OCR only. Cropping and vision keep the original geometry.
            if (Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) <= maxDimension / 2)
            {
                var scaled = new TransformedBitmap(bitmap, new ScaleTransform(2, 2));
                scaled.Freeze();
                bitmap = scaled;
            }
            var bgra = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
            using var software = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                bgra.PixelWidth, bgra.PixelHeight, BitmapAlphaMode.Ignore);
            var result = await reader.RecognizeAsync(software).AsTask(ct);
            return (string.Join("\n", result.Lines.Select(line => line.Text)).Trim(), language.LanguageTag);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ("", "Windows OCR 사용 불가");
        }
    }
}
