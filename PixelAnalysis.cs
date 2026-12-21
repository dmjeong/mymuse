using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyMuse;

internal record PixelChange(double Fraction, Int32Rect Bounds)
{
    public override string ToString() => Bounds.IsEmpty ? "변경 픽셀 없음 (RGB 차이 24 이상 기준)" :
        $"변경 {Fraction:P1} · 변경 범위 x={Bounds.X}, y={Bounds.Y}, {Bounds.Width}×{Bounds.Height}px (RGB 차이 24 이상)";
}

internal static class PixelAnalysis
{
    static byte[] Pixels(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var data = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(data, bgra.PixelWidth * 4, 0);
        return data;
    }

    internal static string Palette(BitmapSource source)
    {
        var data = Pixels(source);
        // Quantize to 4 bits per component for ranking, report each bin's observed mean.
        var bins = new (int count, long r, long g, long b)[4096];
        for (int i = 0; i < data.Length; i += 4)
        {
            int red = data[i + 2], green = data[i + 1], blue = data[i];
            int key = ((red >> 4) << 8) | ((green >> 4) << 4) | (blue >> 4);
            ref var bin = ref bins[key];
            bin.count++;
            bin.r += red;
            bin.g += green;
            bin.b += blue;
        }
        static string ColorName(long r, long g, long b)
        {
            if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 12)
                return r > 244 ? "흰색 " : r < 12 ? "검정 " : "회색 ";
            if (r > 165 && g < 75 && b < 75) return "빨강 ";
            if (b > 165 && r < 75 && g < 75) return "파랑 ";
            if (g > 110 && r < 75 && b < 75) return "초록 ";
            return "";
        }
        return string.Join(", ", bins.Where(x => x.count > 0).OrderByDescending(x => x.count).Take(3)
            .Select(x => $"{ColorName(x.r / x.count, x.g / x.count, x.b / x.count)}#{x.r / x.count:X2}{x.g / x.count:X2}{x.b / x.count:X2} {4.0 * x.count / data.Length:P1}"));
    }

    internal static PixelChange? Compare(ScreenImage first, ScreenImage next)
    {
        if (first.Region.Width != next.Region.Width || first.Region.Height != next.Region.Height) return null;
        int w = first.Preview.PixelWidth, h = first.Preview.PixelHeight;
        if (w != next.Preview.PixelWidth || h != next.Preview.PixelHeight) return null;
        var a = Pixels(first.Preview);
        var b = Pixels(next.Preview);
        int left = w, top = h, right = -1, bottom = -1, count = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) < 24 && Math.Abs(a[i + 1] - b[i + 1]) < 24 && Math.Abs(a[i + 2] - b[i + 2]) < 24) continue;
            int x = i / 4 % w, y = i / 4 / w;
            count++;
            left = Math.Min(x, left);
            right = Math.Max(x, right);
            top = Math.Min(y, top);
            bottom = Math.Max(y, bottom);
        }
        return new((double)count / (w * h), count == 0 ? Int32Rect.Empty : new(left, top, right - left + 1, bottom - top + 1));
    }

    internal static string Describe(IReadOnlyList<ScreenImage> images, int index)
    {
        var source = images[index].Preview;
        string description = $"분석용 {source.PixelWidth}×{source.PixelHeight}px · 주요 색상(근사) {images[index].Palette}";
        if (index > 0 && Compare(images[0], images[index]) is PixelChange change)
            description += $"\n첫 이미지와 비교 · {change}";
        return description;
    }
}
