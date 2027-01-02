using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ExperimentController;

public record Activity(long Id, DateTimeOffset At, string Type, string? Agent, string Detail, string? TaskId);

// Single local writer. A domain update and its timeline entry always commit together.
public sealed class Store : IDisposable
{
    readonly object gate = new();
    readonly SqliteConnection connection;
    readonly FileStream lease;
    public bool TestMode { get; }
    public string Root { get; }
    internal volatile bool Emergency;
    public bool Stopped => Emergency || Read("control", new Control()).Stopped;

    public Store(string root, bool testMode)
    {
        Root = Path.GetFullPath(root);
        TestMode = testMode;
        Directory.CreateDirectory(Root);
        lease = File.Open(Path.Combine(Root, "runner.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Root, "experiment.sqlite"), Pooling = false
        }.ToString());
        try { Initialize(); }
        catch { Dispose(); throw; }
    }

    void Initialize()
    {
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            CREATE TABLE IF NOT EXISTS documents (key TEXT PRIMARY KEY, body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS events (
              id INTEGER PRIMARY KEY, at INTEGER NOT NULL, type TEXT NOT NULL,
              agent TEXT, detail TEXT NOT NULL, taskId TEXT);
            CREATE INDEX IF NOT EXISTS events_time ON events(at);
            CREATE INDEX IF NOT EXISTS events_agent ON events(agent,type);
            """;
        cmd.ExecuteNonQuery();
        if (Read<bool?>("testMode", null) is bool existing && existing != TestMode)
            throw new InvalidOperationException("실험 모드별로 저장 경로를 분리하세요.");
        if (Read<bool?>("testMode", null) is null)
            Change("testMode", TestMode, _ => TestMode, "CREATED", null, TestMode ? "TEST" : "LIVE");
    }

    public T Read<T>(string key, T fallback)
    {
        lock (gate) return Load(key, fallback, null);
    }

    T Load<T>(string key, T fallback, SqliteTransaction? tx)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT body FROM documents WHERE key=$key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json)! : fallback;
    }

    public T Change<T>(string key, T fallback, Func<T,T> update, string type, string? agent, string detail,
        string? taskId = null) =>
        Edit(key, fallback, (before, log) =>
        {
            var after = update(before);
            log(type, agent, detail, taskId);
            return after;
        });

    public delegate void Audit(string type, string? agent, string detail, string? taskId = null);

    public T Edit<T>(string key, T fallback, Func<T, Audit, T> update)
    {
        lock (gate)
        {
            using var tx = connection.BeginTransaction();
            var after = update(Load(key, fallback, tx), (type, agent, detail, taskId) =>
                Insert(tx, type, agent, detail, taskId));
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO documents VALUES ($key,$body)";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$body", JsonSerializer.Serialize(after));
            cmd.ExecuteNonQuery();
            tx.Commit();
            return after;
        }
    }

    public void Log(string type, string? agent, string detail)
    {
        lock (gate) Insert(null, type, agent, detail, null);
    }

    void Insert(SqliteTransaction? tx, string type, string? agent, string detail, string? taskId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO events(at,type,agent,detail,taskId) VALUES($at,$type,$agent,$detail,$task)";
        cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$type", type);
        cmd.Parameters.AddWithValue("$agent", (object?)agent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$detail", Clean(detail, 1000));
        cmd.Parameters.AddWithValue("$task", (object?)taskId ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<Activity> Events(string? agent = null, string? type = null, DateTimeOffset? from = null,
        DateTimeOffset? to = null, int limit = 500, long? before = null)
    {
        lock (gate)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT id,at,type,agent,detail,taskId FROM events
                WHERE ($agent IS NULL OR agent=$agent) AND ($type IS NULL OR type=$type)
                  AND at BETWEEN $start AND $end AND id < $before ORDER BY id DESC LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$agent", string.IsNullOrEmpty(agent) ? DBNull.Value : agent);
            cmd.Parameters.AddWithValue("$type", string.IsNullOrEmpty(type) ? DBNull.Value : type);
            cmd.Parameters.AddWithValue("$start", from?.ToUnixTimeMilliseconds() ?? 0);
            cmd.Parameters.AddWithValue("$end", to?.ToUnixTimeMilliseconds() ?? long.MaxValue);
            cmd.Parameters.AddWithValue("$before", before ?? long.MaxValue);
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100000));
            using var r = cmd.ExecuteReader();
            var list = new List<Activity>();
            while (r.Read())
                list.Add(new(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)), r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
            return list;
        }
    }

    static readonly Regex Sensitive = new(
        @"(?i)(?:[a-f0-9]{64}|-----BEGIN .*PRIVATE KEY|(?:private[ _-]?key|mnemonic|seed[ _-]?phrase|시드\s*문구|개인\s*키|비밀\s*번호|password|authorization|api[ _-]?key|access[ _-]?token)\s*[:=]|bearer\s+\S+|sk-[A-Za-z0-9_-]{12,}|AIza[\w-]{24,}|discord(?:app)?\.com/api/webhooks/|(?:\b[a-z]{3,8}\s+){11}[a-z]{3,8}\b)",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(300));

    public static string Clean(string? value, int max = 500)
    {
        var text = value?.Trim() ?? "";
        if (text.Length > max) throw new ArgumentException($"최대 {max}자까지 입력하세요.");
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\t' or '\r')) || Sensitive.IsMatch(text))
            throw new ArgumentException("민감 정보로 의심되는 입력을 저장하지 않았습니다.");
        return text;
    }

    public void Dispose()
    {
        connection.Dispose();
        lease.Dispose();
    }
}
