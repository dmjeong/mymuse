using System.IO;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using MyMuse;

partial class Program
{
    static bool Rejects<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }
    static void HistoryTests(string dir)
    {
        var db = Path.Combine(dir, "history.db");
        var h = new History(db);
        var other = new History(db);
        var initial = new Chat("a", "secretTitle", [new("user", "secretBody"), new("assistant", "result")]);
        h.Save(initial);
        Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(db)).Contains("secret") && h.Load("a").Turns[0].content == "secretBody", "DPAPI roundtrip");
        Assert(Rejects<HistoryConflictException>(() => other.Save(new("a", "overwrite", []))), "duplicate insert refused");
        var left = h.Load("a");
        var right = other.Load("a");
        left = left with { Title = "winner" };
        h.Save(left);
        Assert(Rejects<HistoryConflictException>(() => other.Save(right)) && other.Load("a").Title == "winner", "lost update blocked");
        Assert(Rejects<HistoryConflictException>(() => other.Delete(right)), "stale delete blocked");
        var stale = other.Load("a");
        h.Delete(left);
        Assert(Rejects<HistoryConflictException>(() => other.Save(stale)) && other.ListTitles().Count == 0, "deleted chat cannot reappear");
        h.Save(new("race", "start", []));
        var writers = new[] { h, other };
        var loaded = writers.Select(x => x.Load("race")).ToArray();
        int wins = 0, conflicts = 0;
        Parallel.For(0, 2, i =>
        {
            try { writers[i].Save(loaded[i] with { Title = $"writer {i}" }); Interlocked.Increment(ref wins); }
            catch (HistoryConflictException) { Interlocked.Increment(ref conflicts); }
        });
        Assert(wins == 1 && conflicts == 1, "simultaneous writers produce one explicit conflict");
        h.Delete(h.Load("race"));
        h.Save(new("b", "healthy", []));
        h.Save(new("c", "corrupt", []));
        h.Save(new("d", "invalid", []));
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        static byte[] Protect(string text) => ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser);
        cmd.CommandText = "UPDATE chats SET data=X'1234' WHERE id='c'; UPDATE chats SET data=$bad WHERE id='d'; INSERT INTO chats VALUES('old',$legacy)";
        cmd.Parameters.AddWithValue("$bad", Protect("{"));
        cmd.Parameters.AddWithValue("$legacy", Protect("""{"Id":"old","Title":"legacy","Turns":[{"role":"user","content":"q"},{"role":"assistant","content":"old answer"}]}"""));
        cmd.ExecuteNonQuery();
        Assert(h.ListTitles().Count == 2 && h.Skipped == 2 && h.Load("b").Title == "healthy", "damaged ciphertext and JSON isolated");
        var legacy = h.Load("old");
        Assert(legacy.Turns.Last().State == TurnState.Legacy && Conversation.Draft(legacy.Turns.Last()) == null, "v0.1 history read without trusting finish state");
        var updated = Conversation.Append(legacy, "again", new("assistant", "partial", TurnState.Truncated));
        h.Save(updated);
        Assert(h.Load("old").Turns.Last().State == TurnState.Truncated && h.ListTitles().First().Id == "old", "status roundtrip and title order");
        cmd.CommandText = "SELECT COUNT(*) FROM chats WHERE id IN ('c','d')";
        Assert((long)cmd.ExecuteScalar()! == 2, "unreadable rows preserved");
    }

    static void FileTests(string dir)
    {
        var root = Directory.CreateDirectory(Path.Combine(dir, "project")).FullName;
        var file = Path.Combine(root, "a.cs");
        File.WriteAllText(file, "first\r\nsecond", new UTF8Encoding(true));
        var before = File.ReadAllBytes(file);
        var edit = new Edit(root, file);
        Assert(Rejects<IOException>(() => new Edit(root, Path.Combine(root, "..", "test.txt"))), "project boundary");
        Assert(edit.Changes("first\r\nthird").StartsWith("2행"), "changed line range");
        Assert(Rejects<IOException>(() => edit.Apply("bad", (_, _) => false)) && File.ReadAllBytes(file).SequenceEqual(before), "failed verification rolls back");
        edit.Apply("valid");
        Assert(File.ReadAllBytes(edit.Backup!).SequenceEqual(before) && File.ReadAllBytes(file).AsSpan().StartsWith(Encoding.UTF8.Preamble), "backup and BOM preserved");
        File.WriteAllText(file, "external");
        Assert(Rejects<IOException>(edit.Undo) && File.ReadAllText(file) == "external", "undo respects external edits");
    }

    static async Task ConfigurationTests(string dir)
    {
        var path = Path.Combine(dir, "config.json");
        var old = new Options(dir);
        var next = old with { Context = 8192 };
        Configuration.Commit(path, old);
        List<string> events = [];
        void Stop() => events.Add("stop");
        Task Pass(Options _, CancellationToken ct) => Task.CompletedTask;
        Task Fail(Options _, CancellationToken ct) => throw new IOException("intentional failure");
        Task Start(Options o, CancellationToken ct)
        {
            events.Add(o.Context.ToString());
            return o == next ? Fail(o, ct) : Task.CompletedTask;
        }
        try { await Configuration.Change(path, old, next, Fail, Start, Stop, default, default); throw new Exception(); } catch (IOException) { }
        Assert(events.Count == 0 && Configuration.Read(path, next) == old, "preflight preserves running model");
        try { await Configuration.Change(path, old, next, Pass, Start, Stop, default, default); throw new Exception(); } catch (IOException) { }
        Assert(events.SequenceEqual(["stop", "8192", "stop", "16384"]) && Configuration.Read(path, next) == old, "failed startup restores old model and options");
        await Configuration.Change(path, old, next, Pass, Pass, Stop, default, default);
        Assert(Configuration.Read(path, old) == next, "settings committed on success");
        File.WriteAllText(path, "broken");
        Assert(Configuration.Read(path, next) == old, "invalid config falls back to backup");
        var part = path + ".part";
        File.WriteAllText(part, "damaged");
        try { await Assets.FinishDownload(part, path, "invalid", default); throw new Exception(); } catch (HashMismatchException) { throw; } catch (IOException) { }
        Assert(!File.Exists(part) && Directory.GetFiles(dir, "*.bad").Length == 1 && File.ReadAllText(path) == "broken", "corrupt partial quarantined for retry");
    }
}
