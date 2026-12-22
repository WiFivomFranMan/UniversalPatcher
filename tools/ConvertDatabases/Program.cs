using System.Data;
using Microsoft.Data.Sqlite;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: ConvertDatabases <export.xml> <output.sqlite>");
    return 2;
}

var export = new DataSet();
export.ReadXml(args[0], XmlReadMode.ReadSchema);
string temp = args[1] + ".new";
File.Delete(temp);

using (var conn = new SqliteConnection($"Data Source={temp};Pooling=False"))
{
    conn.Open();
    foreach (DataTable table in export.Tables)
    {
        var columns = table.Columns.Cast<DataColumn>().ToList();
        string names = string.Join(", ", columns.Select(c => c.ColumnName));
        // "position" keeps the Access row order. The engine uses the first match, and some part numbers
        // are listed more than once with different CVNs, so the order decides [stock] or [modded].
        Run(conn, $"CREATE TABLE {table.TableName} (position INTEGER PRIMARY KEY, " + string.Join(", ", columns.Select(c =>
            c.ColumnName + (c.ColumnName == "id" ? " INTEGER NOT NULL UNIQUE" : c.DataType == typeof(int) ? " INTEGER" : " TEXT"))) + ")");
        using var tx = conn.BeginTransaction();
        using var insert = conn.CreateCommand();
        insert.CommandText = $"INSERT INTO {table.TableName} ({names}) VALUES ({string.Join(", ", columns.Select(c => "$" + c.ColumnName))})";
        foreach (DataRow row in table.Rows)
        {
            insert.Parameters.Clear();
            foreach (var c in columns)
                insert.Parameters.AddWithValue("$" + c.ColumnName, row[c]);
            insert.ExecuteNonQuery();
        }
        tx.Commit();

        // Read everything back and compare before the file is trusted.
        using var select = conn.CreateCommand();
        select.CommandText = $"SELECT {names} FROM {table.TableName} ORDER BY position";
        using var reader = select.ExecuteReader();
        foreach (DataRow row in table.Rows)
        {
            if (!reader.Read())
                throw new InvalidDataException($"{table.TableName} id {row["id"]} is missing.");
            for (int i = 0; i < columns.Count; i++)
            {
                string expected = row[columns[i]] is DBNull ? "<null>" : Convert.ToString(row[columns[i]])!;
                string actual = reader.IsDBNull(i) ? "<null>" : Convert.ToString(reader.GetValue(i))!;
                if (expected != actual)
                    throw new InvalidDataException($"{table.TableName} id {row["id"]} {columns[i].ColumnName}: \"{expected}\" became \"{actual}\".");
            }
        }
        Console.WriteLine($"{table.TableName}: {table.Rows.Count} rows written and verified");
    }
    
}
File.Move(temp, args[1], overwrite: true);
return 0;

static void Run(SqliteConnection conn, string sql)
{
    using var cmd = conn.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
}
