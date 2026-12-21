using System.IO;
using System.Windows.Controls;
using MyMuse;

partial class Program
{
    sealed class StreamModel(string finish) : IInference
    {
        public List<Turn> Request { get; private set; } = [];
        public Task<int> CountTokens(List<Turn> turns, CancellationToken ct, bool deep = false) => Task.FromResult(100);
        public Task<TurnState> Stream(List<Turn> turns, IReadOnlyList<string>? images, Action<string> receive, CancellationToken ct, int limit = 2048, bool deep = false)
        {
            Request = turns;
            string sse = "data: {\"choices\":[{\"delta\":{\"content\":\"sample\"},\"finish_reason\":\"" + finish + "\"}]}\ndata: [DONE]\n";
            return Engine.ReadStream(new StringReader(sse), receive, ct);
        }
    }

    static void WindowTests(string dir)
    {
        string root = Directory.CreateDirectory(Path.Combine(dir, "ui")).FullName;
        using var ui = new MainWindow(root);
        var status = (TextBlock)ui.FindName("Status");
        var db = new History(Path.Combine(root, "history.db"));
        var partial = new StreamModel("length");
        int choices = 0;
        ui.Answer(partial, "discard", _ => { choices++; return false; }, default).GetAwaiter().GetResult();
        Assert(choices == 1 && db.ListTitles().Count == 0 && status.Text.Contains("잘림"), "WPF discard leaves no truncated history");
        ui.Answer(partial, "keep", _ => { choices++; return true; }, default).GetAwaiter().GetResult();
        var saved = db.Load(db.ListTitles().Single().Id);
        Assert(choices == 2 && status.Text.Contains("잘림") && saved.Turns.Last().State == TurnState.Truncated &&
            Conversation.Draft(saved.Turns.Last()) == null, "WPF keep persists flagged answer without edit access");
        var normal = new StreamModel("stop");
        ui.Answer(normal, "regular", _ => throw new Exception("unexpected partial"), default).GetAwaiter().GetResult();
        Assert(normal.Request.Count == 2 && status.Text.Contains("완료") && db.Load(saved.Id).Turns.Last().State == TurnState.Complete,
            "WPF next prompt excludes saved partial");
        ((CheckBox)ui.FindName("Private")).IsChecked = true;
        ui.Answer(normal, "private", _ => false, default).GetAwaiter().GetResult();
        Assert(db.Load(saved.Id).Turns.Count == 4, "WPF private send does not write history");
    }
}
