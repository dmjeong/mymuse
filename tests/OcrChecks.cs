using MyMuse;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Program
{
    // Synthetic UI strings, not a benchmark of model comprehension or actual user screenshots.
    static void OcrChecks()
    {
        string[] samples = [
            "ERROR 404", "OrderService.cs:42", "파일을 찾을 수 없습니다", "저장 실패",
            "HTTP 503", "NullReferenceException", "요청 시간이 초과되었습니다", "다시 시도",
            "로그인 오류", "Connection refused", "잘못된 입력입니다", "Build failed",
            "코드 500", "Invalid argument", "메모리 부족", "app.py:128",
            "서버 연결 실패", "Access denied", "TypeError", "변경 내용 저장"
        ];
        static string Normalize(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        int correct = 0;
        for (int index = 0; index < samples.Length; index++)
        {
            bool dark = index % 4 >= 2;
            int font = new[] { 16, 18, 22, 26, 32 }[index % 5];
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                dc.DrawRectangle(dark ? Brushes.Black : Brushes.White, null, new Rect(0, 0, 620, 100));
                dc.DrawText(new FormattedText(samples[index], System.Globalization.CultureInfo.GetCultureInfo("ko-KR"),
                    FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), font, dark ? Brushes.White : Brushes.Black, 1), new Point(24, 30));
            }
            var bitmap = new RenderTargetBitmap(620, 100, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(scene);
            var input = ScreenImage.Snapshot(bitmap);
            var image = Task.Run(() => ScreenImage.Create("UI", input, ScreenImage.Full(input), default)).GetAwaiter().GetResult();
            var ok = Normalize(samples[index]) == Normalize(image.Ocr);
            if (ok) correct++;
            Console.WriteLine($"{(ok ? "OK" : "MISS")} {image.Language} {font}px {(dark ? "dark" : "light")} {samples[index]} -> {image.Ocr}");
        }
        Console.WriteLine($"Synthetic UI OCR {correct}/{samples.Length} ignoring whitespace and case");
    }
}
