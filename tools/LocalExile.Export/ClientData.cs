using System.Buffers;
using System.Text.Json;
using Microsoft.Data.Sqlite;

/// <summary>
/// Reads LocalExile's client game data from either the current <c>data/client.db</c> SQLite database
/// (built from <c>sql/</c> by LocalExile releases and <c>live.ps1</c>) or legacy extracted JSON files
/// (<c>data/tables/*.json</c>, <c>data/item-types.json</c>, <c>data/passive-skill-graphs.json</c>).
/// When both are present, <c>client.db</c> is preferred because LocalExile updates it automatically.
/// </summary>
static class ClientData
{
    static readonly string[] SupportedPassiveGraphRevisions = ["3.29.3b", "3.29.3c", "3.29.3d"];

    public static bool IsSupportedRevision(string? revision) =>
        revision is not null && SupportedPassiveGraphRevisions.Contains(revision, StringComparer.Ordinal);

    public static string ClientDatabasePath(string folder) => Path.Combine(folder, "client.db");

    public static bool IsDataFolder(string folder) =>
        File.Exists(ClientDatabasePath(folder))
        || (Directory.Exists(Path.Combine(folder, "tables")) && File.Exists(Path.Combine(folder, "item-types.json")));

    public static bool HasTable(string folder, string table)
    {
        if (File.Exists(ClientDatabasePath(folder)))
        {
            using var db = OpenReadOnly(ClientDatabasePath(folder));
            if (HasSqliteTable(db, table)) return true;
        }
        return File.Exists(Path.Combine(folder, "tables", table + ".json"));
    }

    public static JsonDocument? TryReadTable(string folder, string table)
    {
        ValidateIdentifier(table);
        string dbPath = ClientDatabasePath(folder);
        if (File.Exists(dbPath))
        {
            using var db = OpenReadOnly(dbPath);
            if (HasSqliteTable(db, table))
                return ReadSqliteTableAsJson(db, table);
        }
        string jsonPath = Path.Combine(folder, "tables", table + ".json");
        return File.Exists(jsonPath) ? JsonDocument.Parse(File.ReadAllBytes(jsonPath)) : null;
    }

    public static bool TryReadItemTypes(string folder,
        out Dictionary<string, IReadOnlyList<string>> components,
        out Dictionary<string, IReadOnlyList<string>> tags)
    {
        components = new Dictionary<string, IReadOnlyList<string>>();
        tags = new Dictionary<string, IReadOnlyList<string>>();
        string dbPath = ClientDatabasePath(folder);
        if (File.Exists(dbPath))
        {
            using var db = OpenReadOnly(dbPath);
            if (HasSqliteTable(db, "item_types"))
            {
                using var c = db.CreateCommand();
                c.CommandText = "SELECT \"type\", \"components\", \"read\", \"tags\" FROM \"item_types\" ORDER BY \"_row\"";
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    if (r.IsDBNull(0)) continue;
                    string type = r.GetString(0);
                    int readCount = r.IsDBNull(2) ? 0 : checked((int)r.GetInt64(2));
                    if (!r.IsDBNull(1))
                    {
                        using var compDoc = JsonDocument.Parse(r.GetString(1));
                        components[type] = [.. compDoc.RootElement.EnumerateArray().Take(readCount).Select(x => x.GetString()!)];
                    }
                    else
                    {
                        components[type] = [];
                    }
                    if (!r.IsDBNull(3))
                    {
                        using var tagDoc = JsonDocument.Parse(r.GetString(3));
                        tags[type] = [.. tagDoc.RootElement.EnumerateArray().Select(x => x.GetString()!)];
                    }
                }
                return true;
            }
        }
        string typesPath = Path.Combine(folder, "item-types.json");
        if (!File.Exists(typesPath)) return false;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(typesPath));
        foreach (var t in doc.RootElement.GetProperty("types").EnumerateArray())
        {
            string type = t.GetProperty("type").GetString()!;
            components[type] = [.. t.GetProperty("components").EnumerateArray().Take(t.GetProperty("read").GetInt32()).Select(c => c.GetString()!)];
            if (t.TryGetProperty("tags", out var tg))
                tags[type] = [.. tg.EnumerateArray().Select(x => x.GetString()!)];
        }
        return true;
    }

    public static IReadOnlyDictionary<uint, uint[]> LoadNormalPassiveGraph(string folder)
    {
        string dbPath = ClientDatabasePath(folder);
        if (File.Exists(dbPath))
        {
            using var db = OpenReadOnly(dbPath);
            if (HasSqliteTable(db, "passive_graphs_info")
                && HasSqliteTable(db, "passive_graphs")
                && HasSqliteTable(db, "passive_graph_nodes"))
            {
                string? revision;
                using (var c = db.CreateCommand())
                {
                    c.CommandText = "SELECT \"revision\" FROM \"passive_graphs_info\" ORDER BY \"_row\" LIMIT 1";
                    revision = c.ExecuteScalar() as string;
                }
                if (!IsSupportedRevision(revision))
                    throw new ArgumentException($"Passive graph data must be 3.29.3b, 3.29.3c or 3.29.3d (found '{revision ?? "none"}').");

                long normalGraph;
                using (var c = db.CreateCommand())
                {
                    c.CommandText = "SELECT \"_row\" FROM \"passive_graphs\" WHERE \"graph\" = 'normal' LIMIT 1";
                    if (c.ExecuteScalar() is not long row)
                        throw new ArgumentException("client.db is missing the 'normal' passive skill graph.");
                    normalGraph = row;
                }

                var nodes = new Dictionary<uint, uint[]>();
                using (var c = db.CreateCommand())
                {
                    c.CommandText = "SELECT \"id\", \"adjacent\" FROM \"passive_graph_nodes\" WHERE \"graph\" = $g";
                    c.Parameters.AddWithValue("$g", normalGraph);
                    using var r = c.ExecuteReader();
                    while (r.Read())
                    {
                        uint id = checked((uint)r.GetInt64(0));
                        using var adjDoc = JsonDocument.Parse(r.GetString(1));
                        nodes[id] = [.. adjDoc.RootElement.EnumerateArray().Select(v => v.GetUInt32())];
                    }
                }
                return nodes;
            }
        }

        string jsonPath = Path.Combine(folder, "passive-skill-graphs.json");
        if (!File.Exists(jsonPath))
            throw new ArgumentException($"Missing passive graph data: expected {dbPath} or {jsonPath}.");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(jsonPath));
        string? jsonRevision = doc.RootElement.GetProperty("revision").GetString();
        if (!IsSupportedRevision(jsonRevision))
            throw new ArgumentException($"Passive graph data must be 3.29.3b, 3.29.3c or 3.29.3d (found '{jsonRevision ?? "none"}').");
        return doc.RootElement.GetProperty("normal").GetProperty("nodes").EnumerateArray()
            .ToDictionary(n => n.GetProperty("id").GetUInt32(), n => n.GetProperty("adjacent").EnumerateArray().Select(v => v.GetUInt32()).ToArray());
    }

    static SqliteConnection OpenReadOnly(string path) => ExportCommand.Open(path, write: false);

    static bool HasSqliteTable(SqliteConnection connection, string table)
    {
        using var c = connection.CreateCommand();
        c.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name";
        c.Parameters.AddWithValue("$name", table);
        return c.ExecuteScalar() is not null;
    }

    static void ValidateIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new ArgumentException($"Invalid client table name '{name}'.");
    }

    static JsonDocument ReadSqliteTableAsJson(SqliteConnection connection, string table)
    {
        var columns = new List<(string Name, string Type)>();
        bool hasRowOrder = false;
        using (var info = connection.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info(\"{table}\")";
            using var r = info.ExecuteReader();
            while (r.Read())
            {
                string colName = r.GetString(1);
                if (colName == "_row") { hasRowOrder = true; continue; }
                columns.Add((colName, r.GetString(2).ToUpperInvariant()));
            }
        }

        var buffer = new ArrayBufferWriter<byte>(64 * 1024);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            if (columns.Count > 0)
            {
                using var cmd = connection.CreateCommand();
                string selectCols = string.Join(", ", columns.Select(c => $"\"{c.Name}\""));
                cmd.CommandText = hasRowOrder
                    ? $"SELECT {selectCols} FROM \"{table}\" ORDER BY \"_row\""
                    : $"SELECT {selectCols} FROM \"{table}\"";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    writer.WriteStartObject();
                    for (int i = 0; i < columns.Count; i++)
                    {
                        var (name, type) = columns[i];
                        writer.WritePropertyName(name);
                        if (reader.IsDBNull(i))
                        {
                            writer.WriteNullValue();
                        }
                        else if (type == "BOOLEAN")
                        {
                            writer.WriteBooleanValue(reader.GetInt64(i) != 0);
                        }
                        else if (type == "JSON")
                        {
                            writer.WriteRawValue(reader.GetString(i), skipInputValidation: false);
                        }
                        else if (type == "INTEGER")
                        {
                            writer.WriteNumberValue(reader.GetInt64(i));
                        }
                        else if (type == "REAL")
                        {
                            writer.WriteNumberValue(reader.GetDouble(i));
                        }
                        else
                        {
                            writer.WriteStringValue(reader.GetString(i));
                        }
                    }
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndArray();
        }
        return JsonDocument.Parse(buffer.WrittenMemory);
    }
}
