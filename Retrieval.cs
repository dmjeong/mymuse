using Microsoft.Data.Sqlite;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Tokenizers.HuggingFace.Tokenizer;
namespace MyMuse;

public static class Retrieval
{
    // Only the active request gets an index. Bound semantic work on large imports.
    public static List<Passage> Rank(List<(int score, Passage data)> hits, string[] words, string query, string? folder, CancellationToken ct)
    {
        if (hits.Count == 0) return [];
        var rank = new Dictionary<int, double>();
        void Add(int index, int order) => rank[index] = rank.GetValueOrDefault(index) + 1.0 / (30 + order);
        var lexical = hits.Select((x, i) => (x.score, i)).OrderByDescending(x => x.score).ToList();
        int order = 0;
        foreach (var x in lexical.Where(x => x.score > 0)) Add(x.i, ++order);
        var tokens = words.Where(w => w.Length >= 3).Select(w => "\"" + w + "\"").ToArray();
        if (tokens.Length > 0)
        {
            using var db = new SqliteConnection("Data Source=:memory:;Pooling=false"); db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA temp_store=MEMORY;CREATE VIRTUAL TABLE docs USING fts5(body,tokenize='trigram')";
            cmd.ExecuteNonQuery();
            using (var tx = db.BeginTransaction())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO docs(body) VALUES ($v)";
                var p = cmd.Parameters.Add("$v", SqliteType.Text);
                foreach (var x in hits) { ct.ThrowIfCancellationRequested(); p.Value = x.data.Text; cmd.ExecuteNonQuery(); }
                tx.Commit();
            }
            cmd.Transaction = null; cmd.Parameters.Clear();
            cmd.CommandText = "SELECT rowid FROM docs WHERE docs MATCH $q ORDER BY rank LIMIT 50";
            cmd.Parameters.AddWithValue("$q", string.Join(" OR ", tokens));
            using var rows = cmd.ExecuteReader(); order = 0;
            while (rows.Read()) Add(rows.GetInt32(0) - 1, ++order);
        }
        if (folder != null)
        {
            using var tok = Tokenizer.FromFile(Path.Combine(folder, "tokenizer.json"));
            using var session = new InferenceSession(Path.Combine(folder, "model.onnx"));
            double[] Embed(string value)
            {
                ct.ThrowIfCancellationRequested();
                var ids = tok.Encode(value, true).First().Ids.Select(i => (long)i).Take(512).ToArray();
                var inputs = session.InputMetadata.Keys.Select(k => NamedOnnxValue.CreateFromTensor(k,
                    new DenseTensor<long>(k == "input_ids" ? ids : Enumerable.Repeat(k == "attention_mask" ? 1L : 0L, ids.Length).ToArray(), new[] { 1, ids.Length }))).ToList();
                using var result = session.Run(inputs);
                var tensor = result.First().AsTensor<float>();
                int width = tensor.Dimensions[^1];
                var vec = new double[width]; int i = 0;
                foreach (float f in tensor) vec[i++ % width] += f;
                double norm = Math.Sqrt(vec.Sum(x => x * x));
                return vec.Select(x => x / norm).ToArray();
            }
            var q = Embed("query: " + query);
            var scores = lexical.Take(64).Select(x => (x.i, sim: Embed("passage: " + hits[x.i].data.Text).Zip(q, (a, b) => a * b).Sum())).OrderByDescending(x => x.sim);
            order = 0; foreach (var x in scores.Where(x => x.sim >= .75)) Add(x.i, ++order);
        }
        if (rank.Count == 0 && System.Text.RegularExpressions.Regex.IsMatch(query, "요약|정리|summarize"))
            return hits.Take(5).Select(x => x.data).ToList();
        return rank.OrderByDescending(k => k.Value).Take(5).Select(k => hits[k.Key].data).ToList();
    }
}
