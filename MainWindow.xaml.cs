using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Microsoft.Win32;
using System.Windows.Threading;
namespace MyMuse;

public partial class MainWindow : Window, IDisposable
{
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyMuse");
    readonly string Config;
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--verify-install"]) return CheckInstall();
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) => { MessageBox.Show(e.Exception.Message, "MyMuse"); e.Handled = true; };
        Directory.CreateDirectory(Home);
        using var main = new MainWindow();
        return app.Run(main);
    }

    static int CheckInstall()
    {
        try
        {
            // Verify WPF and native dependencies without opening the user's DB or starting a model.
            using var window = new MainWindow(null);
            window.Measure(new Size(1120, 770));
            using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:;Pooling=false");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE VIRTUAL TABLE check_fts USING fts5(body,tokenize='trigram')";
            cmd.ExecuteNonQuery();
            byte[] sample = [1, 2, 3];
            var encrypted = ProtectedData.Protect(sample, null, DataProtectionScope.CurrentUser);
            return ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser).SequenceEqual(sample) ? 0 : 1;
        }
        catch (Exception) { return 1; }
    }
    readonly History history;
    Options options = new(Path.Combine(Home, "models"));
    Engine engine = new();
    CancellationTokenSource? cancel;
    Chat chat = Chat.New();
    readonly CancellationTokenSource lifetime = new();
    bool allowActions;
    string? pendingQuestion;
    string[] docs = [];
    string? photo;
    Evidence? references;
    Edit? previous;
    bool closed;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(6) };
    public MainWindow() : this(Home) { }

    internal MainWindow(string? home)
    {
        Config = Path.Combine(home ?? Home, "settings.json");
        history = new History(home == null ? ":memory:" : Path.Combine(home, "history.db"));
        InitializeComponent();
        if (home == null) return;
        options = Configuration.Read(Config, options);
        Loaded += async (_, _) => { Refresh(); GpuInfo(); timer.Start(); if (options.Auto) await Load(false); };
        timer.Tick += (_, _) => GpuInfo();
        Closed += (_, _) => Dispose();
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        lifetime.Cancel();
        timer.Stop();
        cancel?.Cancel();
        engine.Dispose();
        Clean(runtime);
        lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
    async void GpuInfo()
    {
        try
        {
            var exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            using var p = Process.Start(new ProcessStartInfo(exe, "--query-gpu=name,memory.free,memory.total --format=csv,noheader,nounits") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
            var row = (await p.StandardOutput.ReadLineAsync())!.Split(',');
            Gpu.Text = $"{row[0]}\n여유 {row[1]} /{row[2]} MiB";
        }
        catch { Gpu.Text = "GPU 정보 확인 불가"; }
    }
    void Refresh()
    {
        try
        {
            Chats.ItemsSource = history.ListTitles();
            HistoryStatus.ToolTip = null;
            HistoryStatus.Text = history.Skipped > 0 ? $"읽을 수 없는 대화 {history.Skipped}건은 원본을 유지했습니다." : "";
        }
        catch (Exception ex)
        {
            HistoryStatus.Text = "목록을 읽지 못했습니다. 임시 대화를 사용할 수 있습니다.";
            HistoryStatus.ToolTip = ex.Message;
        }
    }
    bool Ask(string msg) => MessageBox.Show(this, msg, "MyMuse", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    void Info(string msg) => MessageBox.Show(this, msg, "MyMuse");
    void State(string msg) { Status.Text = msg; Status.ToolTip = msg; }
    void Busy(bool busy)
    {
        Power.IsEnabled = Side.IsEnabled = Tools.IsEnabled = Input.IsEnabled = Starters.IsEnabled = !busy;
        Send.Content = busy ? "중지 ■" : "전송 ↑";
        Power.Content = engine.Ready ? "모델 종료" : "모델 시작";
        Hint.Text = engine.Ready ? "질문을 입력하거나 문서를 첨부하세요." : "모델 및 설정에서 로컬 파일을 준비하세요.";
        if (!busy) Input.Focus();
    }
    async Task Run(Func<CancellationToken, Task> action)
    {
        if (cancel != null) return;
        using var token = new CancellationTokenSource(); cancel = token; Busy(true);
        try { await action(token.Token); }
        catch (OperationCanceledException) { State(token.IsCancellationRequested ? "중지됨" : "시간 초과 • 설정을 확인하세요."); }
        catch (Exception e) { State("작업 실패"); if (!closed) Info(e.Message); }
        finally { cancel = null; if (!closed) Busy(false); }
    }
    void Unload() { engine.Dispose(); Clean(runtime); runtime = null; engine = new(); }
    void Stop() { Unload(); State("모델 대기 중"); Busy(false); }
    async Task StartEngine(Options candidate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string dir = Directory.CreateTempSubdirectory("MyMuse-").FullName;
        try
        {
            State("엔진 준비 중");
            var exe = await Task.Run(() => Assets.Extract(candidate.Folder, dir), ct);
            ct.ThrowIfCancellationRequested();
            State("모델을 불러오는 중");
            await engine.Start(exe, Path.Combine(candidate.Folder, Assets.Model), candidate, ct);
            runtime = dir;
        }
        catch { engine.Dispose(); Clean(dir); throw; }
    }

    Task Load(bool download, Options? candidate = null) => Run(async ct =>
    {
        State("준비 중");
        var progress = new Progress<string>(State);
        var next = candidate ?? options;
        Task Prepare(Options choice, CancellationToken token) => Assets.Prepare(choice, download, progress, token);
        if (candidate != null)
        {
            await Configuration.Change(Config, engine.Ready ? options : null, next, Prepare, StartEngine, Unload, ct, lifetime.Token);
            options = next;
            Clear(this, null!);
        }
        else
        {
            await Prepare(next, ct);
            Unload();
            await StartEngine(next, ct);
        }
        State($"연결됨   /   {options.Context / 1024}K   /   {(options.Vision ? "이미지 + 텍스트" : "텍스트")}");
    });

    string? runtime;
    static void Clean(string? dir)
    {
        if (dir == null) return;
        try { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    async void PowerClick(object s, RoutedEventArgs e)
    {
        if (engine.Ready) Stop();
        else if (!File.Exists(Path.Combine(options.Folder, Assets.Model))) Settings(s, e);
        else await Load(false);
    }
    void NewChat(object s, RoutedEventArgs e)
    {
        chat = Chat.New(); Chats.SelectedIndex = -1; Draw();
    }
    void SelectChat(object s, SelectionChangedEventArgs e)
    {
        if (Chats.SelectedItem is not ChatHeader header) return;
        try
        {
            chat = history.Load(header.Id);
            Private.IsChecked = false;
            Draw();
        }
        catch (Exception ex) { Refresh(); Info(ex.Message); }
    }
    void Draw()
    {
        Clear(this, null!); Input.Clear(); Log.Children.Clear();
        Welcome.Visibility = chat.Turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in chat.Turns) Bubble(t.role == "user" ? "나" : "MyMuse", Conversation.Display(t));
        pendingQuestion = null;
        allowActions = true;
        Scroll.ScrollToEnd();
    }
    TextBox Bubble(string name, string value)
    {
        Welcome.Visibility = Visibility.Collapsed;
        var panel = new StackPanel { Margin = new Thickness(0, 5, 0, 10) };
        panel.Children.Add(new TextBlock { Text = name, Foreground = Brushes.DarkSlateGray, FontWeight = FontWeights.Bold, Margin = new Thickness(4) });
        var text = new TextBox { Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 15, Padding = new Thickness(3) };
        panel.Children.Add(text);
        Log.Children.Add(new Border { Child = panel, Background = name == "나" ? new SolidColorBrush(Color.FromRgb(237, 244, 239)) : Brushes.Transparent, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 2, 12, 2) });
        return text;
    }
    bool Save()
    {
        if (Private.IsChecked == true || chat.Turns.Count == 0) return true;
        try { history.Save(chat); Refresh(); return true; }
        catch (Exception ex)
        {
            // Detach changes. Never recreate an ID deleted by another window.
            chat = chat with { Id = Guid.NewGuid().ToString("N"), Snapshot = null };
            Private.IsChecked = true;
            Refresh();
            State("저장 실패 · 현재 대화는 임시로 유지됩니다.");
            Info(ex.Message + "\n변경 내용을 임시 대화로 유지합니다. 창을 닫거나 전환하기 전에 내보내세요.");
            return false;
        }
    }
    void Delete(object s, RoutedEventArgs e)
    {
        if (chat.Turns.Count == 0 || !Ask("현재 대화 기록을 삭제할까요? 내보낸 파일은 유지됩니다.")) return;
        try
        {
            if (Private.IsChecked != true) history.Delete(chat);
            NewChat(s, e);
        }
        catch (Exception ex) { Info(ex.Message); }
        finally { Refresh(); }
    }
    void Rename(object s, RoutedEventArgs e)
    {
        var title = Microsoft.VisualBasic.Interaction.InputBox("대화 제목", "MyMuse", chat.Title);
        if (title.Trim() != "") { chat = chat with { Title = title.Trim() }; Save(); }
    }
    void Export(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Filter = "Markdown (평문)|*.md" };
        if (d.ShowDialog() == true) File.WriteAllText(d.FileName, string.Join("\n\n", chat.Turns.Select(t => "## " + t.role + "\n\n" + Conversation.Display(t))));
    }
    void Prompt(object sender, RoutedEventArgs e)
    {
        Input.Text = ((Button)sender).Content.ToString() switch { "문서 요약" => "첨부 문서의 핵심을 요약하고 근거를 표시해 줘.", "코드 검토" => "아래 코드에서 개선할 점을 알려 줘.\n", _ => "다음 글을 명확하고 자연스럽게 다듬어 줘.\n" };
        Input.Focus(); Input.CaretIndex = Input.Text.Length;
    }
    void Key(object s, KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; SendClick(s, e); } }
    void Clear(object s, RoutedEventArgs e) { photo = null; docs = []; references = null; Files.Text = ""; Files.ToolTip = null; }
    void Docs(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "문서|*.txt;*.md;*.docx;*.xlsx;*.pdf" };
        if (d.ShowDialog() == true) { Clear(s, e); docs = d.FileNames; Files.Text = string.Join("   ", docs.Select(Path.GetFileName)); Files.ToolTip = string.Join("\n", docs); }
    }
    void Picture(object s, RoutedEventArgs e)
    {
        if (!options.Vision) { Info("모델 설정에서 이미지 입력을 켜고 모델을 다시 시작하세요."); return; }
        var d = new OpenFileDialog { Filter = "이미지|*.png;*.jpg;*.jpeg" };
        if (d.ShowDialog() != true) return;
        var bmp = new BitmapImage(); bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.UriSource = new Uri(d.FileName); bmp.DecodePixelWidth = 1024; bmp.EndInit();
        if (bmp.PixelHeight > 8192) throw new IOException("이미지가 너무 깁니다.");
        var enc = new JpegBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = new MemoryStream(); enc.Save(stream);
        Clear(s, e); photo = "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray()); Files.Text = d.SafeFileName;
    }
    void Retry(object s, RoutedEventArgs e)
    {
        if (pendingQuestion != null && pendingQuestion == Input.Text.Trim()) { SendClick(s, e); return; }
        if (chat.Turns.Count < 2) return;
        if (chat.Turns[^2].Scope != null && docs.Length == 0 && photo == null) { Input.Text = chat.Turns[^2].content; State("해당 질문에 사용할 자료를 다시 첨부하세요."); return; }
        Input.Text = chat.Turns[^2].content; SendClick(s, e);
    }

    async void SendClick(object s, RoutedEventArgs e)
    {
        if (cancel != null) { cancel.Cancel(); return; }
        if (!engine.Ready) { Info("먼저 모델을 시작하세요."); return; }
        string question = Input.Text.Trim();
        if (question.Length > 0) await Run(ct => Answer(engine, question, Ask, ct));
    }

    internal async Task Answer(IInference model, string question, Func<string, bool> keepPartial, CancellationToken ct)
    {
        State("입력 준비 중");
        references = null;
        allowActions = false;
        pendingQuestion = question;
        List<Turn> prompt;
        Evidence? evidence = null;
        if (docs.Length > 0)
        {
            State(options.Semantic && !Search.IsSummary(question) ? "전체 문서 의미 검색 중" : "문서 읽는 중");
            evidence = await Task.Run(() => Evidence.Find(docs, question, options.Semantic ? options.Folder : null, ct), ct);
            if (evidence.Sources.Count == 0) { State("근거를 찾지 못했습니다. 다른 검색어를 사용하세요."); return; }
            prompt = await evidence.Prepare(model, question, options.Context, State, ct);
            await Task.Run(() => evidence.EnsureCurrent(ct), ct);
        }
        else prompt = await Conversation.PlainPrompt(model, chat.Turns, question, photo != null, options.Context, ct);
        ct.ThrowIfCancellationRequested();
        State(prompt.Count - 2 < chat.Turns.Count ? "이전 대화 일부 제외 • 생성 중" : "답변 생성 중");
        Bubble("나", question);
        var box = Bubble("MyMuse", "");
        Scroll.ScrollToEnd();
        var watch = Stopwatch.StartNew();
        double delay = 0;
        string? scope = evidence != null ? "document" : photo != null ? "image" : null;
        Turn answer;
        try
        {
            var end = await model.Stream(prompt, photo, x =>
            {
                if (delay == 0) delay = watch.Elapsed.TotalSeconds;
                box.AppendText(x);
                Scroll.ScrollToEnd();
            }, ct);
            if (string.IsNullOrWhiteSpace(box.Text))
                throw new IOException(end == TurnState.Truncated ? "출력 한도까지 본문이 생성되지 않았습니다." : "빈 응답입니다. 다시 시도하세요.");
            if (evidence != null) await Task.Run(() => evidence.EnsureCurrent(ct), ct);
            ct.ThrowIfCancellationRequested();
            answer = evidence?.Validate(box.Text, end) ?? new("assistant", box.Text, end, scope);
            references = evidence;
        }
        catch (Exception error)
        {
            if (closed) return;
            var end = ct.IsCancellationRequested ? TurnState.Cancelled : TurnState.Interrupted;
            answer = new("assistant", box.Text, end, scope, end == TurnState.Interrupted ? error.Message : null);
        }

        box.Text = Conversation.Display(answer);
        Scroll.ScrollToEnd();
        if (answer.State is TurnState.Cancelled or TurnState.Interrupted or TurnState.Truncated)
        {
            State(Conversation.Label(answer.State) + " · 문맥과 파일 변경에서 제외");
            if (string.IsNullOrWhiteSpace(answer.content) || !keepPartial("미완성 답변을 이 대화에 보관할까요? 다음 질문과 파일 변경에는 사용하지 않습니다."))
            {
                box.AppendText("\n[기록 제외]");
                return;
            }
        }
        pendingQuestion = null;
        chat = Conversation.Append(chat, question, answer);
        allowActions = answer.State == TurnState.Complete;
        Input.Clear();
        if (!Save()) return;
        State(answer.State == TurnState.Complete
            ? $"첫 글자 {delay:F1}초   /   " + (engine.Speed > 0 ? $"{engine.Speed:F1} 토큰/초" : "완료")
            : Conversation.Label(answer.State) + " · 문맥과 파일 변경에서 제외");
    }
}
