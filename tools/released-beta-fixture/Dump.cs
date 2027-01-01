using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ReleasedBetaFixture;

// A database as a SQL script: its own schema, its migration history, every row and the id counters.
internal static class Dump
{
    public static async Task<string> ScriptAsync(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        async Task<List<string>> Query(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                rows.Add(reader.GetString(0));
            }

            return rows;
        }

        var text = new StringBuilder("PRAGMA journal_mode = wal;\nPRAGMA foreign_keys = OFF;\nBEGIN;\n");
        foreach (var statement in await Query("SELECT sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY rowid"))
        {
            text.Append(statement.ReplaceLineEndings("\n")).Append(";\n");
        }

        var tables = await Query("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND name <> '__EFMigrationsLock' ORDER BY name <> '__EFMigrationsHistory', name");
        foreach (var table in tables)
        {
            var names = await Query($"SELECT name FROM pragma_table_info('{table}') ORDER BY cid");
            var columns = string.Join(", ", names.Select(n => $"\"{n}\""));
            var values = string.Join(" || ', ' || ", names.Select(n => $"quote(\"{n}\")"));
            foreach (var row in await Query($"SELECT {values} FROM \"{table}\" ORDER BY 1"))
            {
                text.Append(CultureInfo.InvariantCulture, $"INSERT INTO \"{table}\" ({columns}) VALUES ({row});\n");
            }
        }

        // Filled by the inserts above already; replaced, so that the counters are the ones of the released build.
        text.Append("DELETE FROM sqlite_sequence;\n");
        foreach (var row in await Query("SELECT quote(name) || ', ' || seq FROM sqlite_sequence ORDER BY name"))
        {
            text.Append(CultureInfo.InvariantCulture, $"INSERT INTO sqlite_sequence (name, seq) VALUES ({row});\n");
        }

        return text.Append("COMMIT;\n").ToString();
    }
}
