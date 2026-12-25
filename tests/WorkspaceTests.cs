using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyMuse;

partial class Program
{
    sealed class CheckoutModel(int badResponses = 0) : IInference
    {
        internal int Calls { get; private set; }
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(400);
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            string prompt = turns.Last().content;
            bool badRange = ++Calls <= badResponses;
            if (Calls > 1 && (!deep || !turns[0].content.Contains("재검토") || prompt.Contains("~999")))
                throw new InvalidOperationException("retry did not preserve the original input");
            string Id(string file)
            {
                var found = Regex.Match(prompt, @"\[(\d+)\] " + Regex.Escape(file) + " · ");
                if (!found.Success) throw new InvalidOperationException("missing " + file);
                return found.Groups[1].Value;
            }
            string order = Id("src/api/orders.ts"), routes = Id("server/routes.ts");
            var fence = new string((char)96, 3);
            receive($"""
                주문 API 경로가 한 글자 다릅니다.

                주문 확인 화면에는 HTTP 404가 표시됩니다. [1]
                orders.ts:12에서 요청하는 경로는 /api/order인데, routes.ts:6에 등록된 주소는 /api/orders입니다. [{order}] [{routes}]

                src/api/orders.ts:12~{(badRange ? 999 : 12)} [{order}]
                {fence}ts
                    '/api/orders',
                {fence}

                수정 후 같은 상품으로 다시 주문해 응답 코드와 주문 내역을 확인하세요.
                """);
            return Task.FromResult(TurnState.Complete);
        }
    }

    static async Task Snapshot(Window ui, string path, int width = 1440, int height = 900)
    {
        var grid = (Grid)ui.Content;
        grid.Background = ui.Background;
        for (int i = 0; i < 2; i++)
        {
            grid.Measure(new Size(width, height));
            grid.Arrange(new Rect(0, 0, width, height));
            grid.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }
        var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        frame.Render(grid);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        using var file = File.Create(path);
        png.Save(file);
    }
    static async Task WorkspaceTests(string dir)
    {
        string mixed = Path.Combine(dir, "mixed.tsx");
        File.WriteAllText(mixed, "a\nb\r\nc\r\nd\n", new System.Text.UTF8Encoding(true));
        var patch = new Edit(dir, mixed);
        var originalBytes = File.ReadAllBytes(mixed);
        string preview = patch.WithSelection("a\nb\nc\nd\n", 4, 5, "new\n");
        Assert(preview == "a\nb\r\nnew\r\nd\n", "single-line replacement keeps mixed line endings");
        patch.Apply(preview);
        Assert(File.ReadAllBytes(mixed).AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) && File.ReadAllText(mixed) == preview, "selected-range edit preserves BOM");
        patch.Undo();
        Assert(File.ReadAllBytes(mixed).SequenceEqual(originalBytes), "selected-range edit restores original bytes");
        string home = Directory.CreateDirectory(Path.Combine(dir, "workspace")).FullName;
        Configuration.Commit(Path.Combine(home, "settings.json"), new Options(home, 16384, Vision: true));
        string project = Path.Combine(home, "orbit-store");
        string Put(string name, string text)
        {
            string path = Path.Combine(project, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text.ReplaceLineEndings("\r\n"));
            return path;
        }
        Put("src/api/client.ts", "export const client = createClient();");
        Put("src/types.ts", "export interface Order { id: string; }");
        Put("src/views/Checkout.tsx", "export const Checkout = () => <button>주문</button>;");
        Put("server/handlers.ts", "export const createOrder = (req, res) => res.sendStatus(201);");
        Put("server/routes.ts", "import { createOrder } from './handlers';\nimport { Router } from 'express';\n\nexport const router = Router();\n\nrouter.post('/api/orders', createOrder);");
        string source = Put("src/api/orders.ts", """
            import { client } from './client';
            import type { Order, OrderInput } from '../types';

            export async function submitOrder(input: OrderInput) {
              const payload = {
                productId: input.productId,
                quantity: input.quantity,
                color: input.color,
              };

              const response = await client.post<Order>(
                '/api/order',
                payload,
              );

              return response.data;
            }
            """);
        var original = File.ReadAllText(source);
        using var ui = new MainWindow(home);
        await ui.AddFiles([project, Path.GetFullPath("tests/fixtures/checkout-error.png")]);
        var explorer = ui.FileTree;
        void Choose(string name) => explorer.SelectedItem = explorer.Items.OfType<MainWindow.Entry>().Single(row => row.Name == name);
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Choose("orders.ts");
        Choose("Checkout.tsx");
        Choose("routes.ts");
        Choose("orders.ts");
        Assert(ui.Tabs.Children.Count >= 3 && ui.Editor.Text.Contains("submitOrder") && ui.Editor.IsReadOnly, "workspace source tabs and read-only editor");
        int start = ui.Editor.Document.GetLineByNumber(12).Offset;
        ui.Editor.Select(start, 8);
        Click(ui.AskCode);
        Assert(ui.Input.Text.Contains("orders.ts:12"), "selected line is addressable in a question");
        ui.Editor.Select(start, 0);
        await ui.Answer(new CheckoutModel(), "주문 버튼을 누르면 404가 떠. 화면과 코드를 같이 보고 원인을 찾아줘.", _ => false, default);
        var result = ui.Log.Children.OfType<StackPanel>().Last();
        var links = result.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToList();
        Button Link(string file) => links.Single(b => ((TextBlock)b.Content).Text.Contains(file));
        async Task Follow(string name)
        {
            Click(Link(name));
            for (int i = 0; i < 300 && !ui.Side.IsEnabled; i++) await Task.Delay(10);
            Assert(ui.Side.IsEnabled, "source verification completes for " + name);
        }
        await Follow("routes.ts:6");
        Assert(ui.Editor.Text.Contains("router.post") && ui.Editor.TextArea.Caret.Line == 6, "answer jumps to verified server line");
        await Follow("orders.ts:12");
        Assert(ui.Editor.Text.Contains("'/api/order'") && ui.Editor.TextArea.Caret.Line == 12, "answer jumps to verified client line");
        await Snapshot(ui, Path.Combine(dir, "workspace.png"));
        Click(ui.ThemeButton);
        await Snapshot(ui, Path.Combine(dir, "narrow.png"), 1120, 770);
        Assert(ui.Editor.ActualWidth > 380 && ui.ImageStage.ActualHeight > 160 && ui.Composer.ActualWidth > 260,
            "compact layout retains editor, preview and question input");
        ui.Scroll.ScrollToTop();
        await Snapshot(ui, Path.Combine(dir, "light.png"));
        Assert(((SolidColorBrush)ui.Background).Color.R > 240, "light workspace theme renders and persists");
        Click(ui.ThemeButton);
        Click(result.Children.OfType<Button>().Single());
        Assert(ui.ReviewBar.Visibility == Visibility.Visible && ui.Editor.Text.Contains("-     '/api/order',") &&
            ui.Editor.Text.Contains("+     '/api/orders',") && ui.Editor.Text.Contains("return response.data") && File.ReadAllText(source) == original,
            "range diff preserves surrounding source without writing");
        await Snapshot(ui, Path.Combine(dir, "review.png"));
        Choose("routes.ts");
        Assert(ui.ReviewBar.Visibility == Visibility.Collapsed, "switching files clears a pending diff");
        File.AppendAllText(source, "\n// changed");
        await Follow("orders.ts:12");
        Assert(ui.Editor.Text.Contains("router.post") && !ui.Log.Children.Contains(result) && ui.ViewSources.Visibility == Visibility.Collapsed,
            "stale citations cannot navigate or propose a change");
        await ui.AddFiles([project], true);
        var retry = new CheckoutModel(1);
        await ui.Answer(retry, "다시 확인", _ => false, default);
        var history = new History(Path.Combine(home, "history.db"));
        Turn Last() => history.Load(history.ListTitles().First().Id).Turns.Last();
        Assert(retry.Calls == 2 && Last().State == TurnState.Complete && Last().Note!.Contains("인용 재검토") &&
            !Last().content.Contains("~999"), "one retry corrects a bad code location, saving only the supported reply");
        var repeated = new CheckoutModel(2);
        await ui.Answer(repeated, "근거 확인", _ => false, default);
        Assert(repeated.Calls == 2 && Last().State == TurnState.InvalidReference && Last().Note!.Contains("orders.ts:12~999") &&
            Conversation.Draft(Last()) == null && ui.Log.Children[^1] is TextBox && ui.ReviewBar.Visibility == Visibility.Collapsed &&
            File.ReadAllText(source).EndsWith("// changed", StringComparison.Ordinal),
            "repeated out-of-range suggestion stays flagged with all patch actions disabled");
        Click(ui.ClearButton);
        Assert(ui.Tabs.Children.Count == 0 && ui.Editor.Text.Length == 0 && ui.PictureGrid.Children.Count == 0,
            "clearing removes editor content and thumbnails");
        string legacy = Path.Combine(home, "한글.cpp");
        File.WriteAllBytes(legacy, LegacyCpp());
        await ui.AddFiles([legacy]);
        Assert(ui.Editor.Text.Contains("// 한글똠") && ui.LanguageLabel.Text.Contains("CP949"),
            "workspace displays Korean C++ text and CP949 encoding");
    }
}
