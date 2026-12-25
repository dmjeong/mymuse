using System.Windows;
using System.Windows.Controls;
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
        if (home != null) options = Configuration.Read(Config, options);
        InitWorkspace(home);
        if (home == null) return;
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
            Gpu.Text = $"{row[0].Replace("NVIDIA ", "", StringComparison.Ordinal)} · 여유 {row[1].Trim()} MiB";
            Gpu.ToolTip = $"{row[0]}   {row[1]} / {row[2]} MiB";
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
        Power.IsEnabled = Side.IsEnabled = Attachments.IsEnabled = Tools.IsEnabled = Input.IsEnabled = Starters.IsEnabled = AnalysisStarters.IsEnabled = !busy;
        ReviewBar.IsEnabled = AnalysisModes.IsEnabled = CropButton.IsEnabled = InspectionButton.IsEnabled = ModelSetup.IsEnabled = !busy;
        OpenProject.IsEnabled = CommandSearch.IsEnabled = ResultActions.IsEnabled = ChatActions.IsEnabled = AskCode.IsEnabled = !busy;
        if (busy) ShowAgent();
        Send.Content = new Glyph { Symbol = busy ? "stop" : "up" };
        Send.ToolTip = busy ? "중지" : "전송 · Enter";
        System.Windows.Automation.AutomationProperties.SetName(Send, (string)Send.ToolTip);
        PowerText.Text = engine.Ready ? "모델 종료" : "모델 시작";
        PowerDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, engine.Ready ? "Green" : "Quiet");
        Power.ToolTip = engine.Ready ? "로컬 모델 실행 중 · 클릭하여 종료" : "로컬 모델을 시작하세요.";
        RetryButton.Visibility = ShowIf(chat.Turns.Count >= 2 || pendingQuestion != null);
        SetHint();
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
            RenderAttachments();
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
        ShowAgent(); Clear(this, null!); Input.Clear(); Log.Children.Clear();
        Welcome.Visibility = chat.Turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in chat.Turns) Bubble(t.role == "user" ? "나" : "MyMuse", Conversation.Display(t));
        pendingQuestion = null;
        ChatTitle.ToolTip = ChatTitle.Text = chat.Turns.Count == 0 ? "분석" : chat.Title;
        RetryButton.Visibility = ShowIf(chat.Turns.Count >= 2);
        allowActions = true;
        Scroll.ScrollToEnd();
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
        if (title.Trim() != "") { chat = chat with { Title = title.Trim() }; ChatTitle.Text = chat.Title; Save(); }
    }
    void Export(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Filter = "Markdown (평문)|*.md" };
        if (d.ShowDialog() == true) File.WriteAllText(d.FileName, string.Join("\n\n", chat.Turns.Select(t => "## " + t.role + "\n\n" + Conversation.Display(t))));
    }
    void Key(object s, KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; SendClick(s, e); } }
    void Retry(object s, RoutedEventArgs e)
    {
        if (pendingQuestion != null && pendingQuestion == Input.Text.Trim()) { SendClick(s, e); return; }
        if (chat.Turns.Count < 2) return;
        if (chat.Turns[^2].Scope != null && !HasAttachments) { Input.Text = chat.Turns[^2].content; State("해당 질문에 사용할 자료를 다시 첨부하세요."); return; }
        Input.Text = chat.Turns[^2].content; SendClick(s, e);
    }

    async void SendClick(object s, RoutedEventArgs e)
    {
        if (cancel != null) { cancel.Cancel(); return; }
        if (!engine.Ready)
        {
            ShowAgent();
            if (!File.Exists(Path.Combine(options.Folder, Assets.Model))) { Settings(s, e); return; }
            await Load(false);
            if (closed || !engine.Ready) return;
        }
        string question = Input.Text.Trim();
        if (question.Length == 0 && HasAttachments) question = Suggested();
        if (question.Length > 0) await Run(ct => Answer(engine, question, Ask, ct));
    }

    internal async Task Answer(IInference model, string question, Func<string, bool> keepPartial, CancellationToken ct)
    {
        State("입력 준비 중");
        references = null;
        ViewSources.Visibility = Visibility.Collapsed;
        allowActions = false;
        EndResult();
        StopReview();
        pendingQuestion = question;
        List<Turn> prompt;
        int limit = Conversation.OutputLimit;
        bool deep = false;
        Evidence? evidence = null;
        AnalysisPlan? plan = null;
        if (codeIndex != null || pictures.Count > 0)
        {
            plan = await AnalysisPlan.Build(model, options, question, codeIndex, pictures, docs, HighEffort.IsChecked == true,
                codeIndex != null && ReviewAll.IsChecked == true, State, ct);
            evidence = plan.Evidence;
            prompt = plan.Prompt;
            limit = plan.Limit;
            deep = plan.Deep;
        }
        else if (docs.Length > 0)
        {
            State(options.Semantic && !Search.IsSummary(question) ? "전체 문서 의미 검색 중" : "문서 읽는 중");
            evidence = await Task.Run(() => Evidence.Find(docs, question, options.Semantic ? options.Folder : null, ct), ct);
            if (evidence.Sources.Count == 0) { State("근거를 찾지 못했습니다. 다른 검색어를 사용하세요."); return; }
            prompt = await evidence.Prepare(model, question, options.Context, State, ct);
            await Task.Run(() => evidence.EnsureCurrent(ct), ct);
        }
        else (prompt, limit, deep) = await Conversation.PrepareChat(model, chat.Turns, question, false, options.Context, ct);
        ct.ThrowIfCancellationRequested();
        State(plan != null ? plan.Coverage + " · 분석 중" : prompt.Count - 2 < chat.Turns.Count ? "이전 대화 일부 제외 • 생성 중" : "답변 생성 중");
        Bubble("나", question);
        var box = Bubble("MyMuse", "");
        Scroll.ScrollToEnd();
        var watch = Stopwatch.StartNew();
        double delay = 0;
        string? scope = plan != null ? "analysis" : evidence != null ? "document" : null;
        Turn answer;
        try
        {
            var end = await model.Stream(prompt, plan?.Images, x =>
            {
                if (delay == 0) delay = watch.Elapsed.TotalSeconds;
                box.AppendText(x);
                Scroll.ScrollToEnd();
            }, ct, limit, deep);
            if (string.IsNullOrWhiteSpace(box.Text))
                throw new IOException(end == TurnState.Truncated ? "출력 한도까지 본문이 생성되지 않았습니다." : "빈 응답입니다. 다시 시도하세요.");
            ct.ThrowIfCancellationRequested();
            answer = plan != null ? await plan.CheckAnswer(model, box.Text, end, options.Context, State, ct)
                : evidence?.Validate(box.Text, end) ?? new("assistant", box.Text, end, scope);
            if (evidence != null) await Task.Run(() => evidence.EnsureCurrent(ct), ct);
            ct.ThrowIfCancellationRequested();
            references = evidence;
            ViewSources.Visibility = evidence == null ? Visibility.Collapsed : Visibility.Visible;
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
        ChatTitle.ToolTip = ChatTitle.Text = chat.Title;
        allowActions = answer.State == TurnState.Complete;
        Input.Clear();
        PresentResult(answer);
        Scroll.ScrollToEnd();
        if (!Save()) return;
        State(answer.State == TurnState.Complete
            ? (plan != null ? plan.Coverage + "   /   " : "") + $"첫 글자 {delay:F1}초   /   " + (engine.Speed > 0 ? $"{engine.Speed:F1} 토큰/초" : "완료")
            : Conversation.Label(answer.State) + " · 문맥과 파일 변경에서 제외");
    }
}
