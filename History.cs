using Microsoft.Data.Sqlite;
using System.Text.Json.Serialization;

namespace MyMuse;

public enum TurnState { Legacy, Complete, Truncated, Cancelled, Interrupted, InvalidReference, PartialReview }

public record Turn(string role, string content, TurnState State = TurnState.Legacy,
    string? Scope = null, string? Note = null);

public record Chat(string Id, string Title, List<Turn> Turns)
{
    // Exact ciphertext read by this window, not a user-controlled ID or timestamp.
    // Copying a record with "with" preserves its concurrency token.
    [JsonIgnore] internal byte[]? Snapshot { get; set; }
    public static Chat New() => new(Guid.NewGuid().ToString("N"), "", []);
}

public record ChatHeader(string Id, string Title);
public sealed class HistoryConflictException() : IOException("다른 창에서 변경했거나 삭제한 대화입니다.");

public sealed class History(string file)
{
    // Cache only titles. A different ciphertext always invalidates the cached title.
    readonly Dictionary<string, (string Fingerprint, ChatHeader Header)> titles = new();
    public int Skipped { get; private set; }

    SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS chats(id TEXT PRIMARY KEY, data BLOB)";
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    // The 0.1 schema stays intact. SQLite checks the previous blob and updates in one statement.
    public void Save(Chat chat)
    {
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(chat), null, DataProtectionScope.CurrentUser);
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$id", chat.Id);
        cmd.Parameters.AddWithValue("$new", bytes);
        if (chat.Snapshot is null)
            cmd.CommandText = "INSERT INTO chats(id,data) VALUES($id,$new) ON CONFLICT(id) DO NOTHING";
        else
        {
            cmd.CommandText = """
                UPDATE chats SET data=$new, rowid=(SELECT MAX(rowid)+1 FROM chats)
                WHERE id=$id AND data=$previous
                """;
            cmd.Parameters.AddWithValue("$previous", chat.Snapshot);
        }
        if (cmd.ExecuteNonQuery() != 1) throw new HistoryConflictException();
        chat.Snapshot = bytes;
        titles[chat.Id] = (Fingerprint(bytes), new(chat.Id, chat.Title));
    }

    public void Delete(Chat chat)
    {
        if (chat.Snapshot is null) throw new HistoryConflictException();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM chats WHERE id=$id AND data=$previous";
        cmd.Parameters.AddWithValue("$id", chat.Id);
        cmd.Parameters.AddWithValue("$previous", chat.Snapshot);
        if (cmd.ExecuteNonQuery() != 1) throw new HistoryConflictException();
        titles.Remove(chat.Id);
    }

    static string Fingerprint(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    static Chat? Decode(string id, byte[] bytes)
    {
        try
        {
            if (bytes.Length == 0) return null;
            var plain = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            var chat = JsonSerializer.Deserialize<Chat>(plain);
            if (chat is null || chat.Id != id || chat.Title is null || chat.Turns is null ||
                chat.Turns.Count % 2 != 0 || chat.Turns.Where((t, i) => t?.content is null ||
                    t.role != (i % 2 == 0 ? "user" : "assistant")).Any()) return null;
            chat.Snapshot = bytes;
            return chat;
        }
        catch (Exception e) when (e is CryptographicException or JsonException or ArgumentException)
        {
            // Leave the unreadable row untouched so the user can still restore it.
            return null;
        }
    }

    public Chat Load(string id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT data FROM chats WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() is byte[] data && Decode(id, data) is Chat chat
            ? chat : throw new IOException("대화가 삭제되었거나 읽을 수 없습니다. 목록을 새로 고칩니다.");
    }

    public List<ChatHeader> ListTitles()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,data FROM chats ORDER BY rowid DESC";
        using var r = cmd.ExecuteReader();
        List<ChatHeader> result = [];
        Skipped = 0;
        while (r.Read())
        {
            if (r[0] is not string id || r[1] is not byte[] data) { Skipped++; continue; }
            var fingerprint = Fingerprint(data);
            if (!titles.TryGetValue(id, out var cached) || cached.Fingerprint != fingerprint)
            {
                if (Decode(id, data) is not Chat chat) { Skipped++; continue; }
                titles[id] = cached = (fingerprint, new(id, chat.Title));
            }
            result.Add(cached.Header);
        }
        foreach (var removed in titles.Keys.Except(result.Select(t => t.Id)).ToList()) titles.Remove(removed);
        return result;
    }
}
