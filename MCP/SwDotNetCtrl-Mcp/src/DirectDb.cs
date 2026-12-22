using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;

namespace SwTplAddin
{
    /// <summary>直连 SQLite 台账；每次操作短连接，WAL 模式，结构与 tpl_lib/db.py 一致。</summary>
    public sealed class DirectDb : IDisposable
    {
        private readonly string _connectionString;

        public DirectDb(string dbPath)
        {
            string dir = System.IO.Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrEmpty(dir))
                System.IO.Directory.CreateDirectory(dir);
            _connectionString = "Data Source=" + dbPath + ";Version=3;Pooling=True;Default Timeout=30;";
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                cmd.ExecuteNonQuery();
            }
            EnsureSchema();
        }

        /// <summary>
        /// 模板源注册表迁移：允许维护多个导入来源地址，模板按 source_id 归属其一。
        /// 建表/加列均幂等，旧库首次打开时自动升级；source_path 历史值保留不动。
        /// </summary>
        private void EnsureSchema()
        {
            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText =
                        "CREATE TABLE IF NOT EXISTS template_source (" +
                        " id INTEGER PRIMARY KEY," +
                        " code TEXT NOT NULL UNIQUE," +
                        " label TEXT NOT NULL," +
                        " root_path TEXT NOT NULL," +
                        " note TEXT," +
                        " created_at TEXT);";
                    cmd.ExecuteNonQuery();
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA table_info(template);";
                    bool hasSourceId = false;
                    using (var reader = cmd.ExecuteReader())
                        while (reader.Read())
                            if (string.Equals(Convert.ToString(reader["name"]), "source_id",
                                    StringComparison.OrdinalIgnoreCase))
                                hasSourceId = true;
                    if (!hasSourceId)
                    {
                        using (var alter = conn.CreateCommand())
                        {
                            alter.CommandText = "ALTER TABLE template ADD COLUMN source_id INTEGER;";
                            alter.ExecuteNonQuery();
                        }
                    }
                }
            }
        }

        private SQLiteConnection Open()
        {
            var conn = new SQLiteConnection(_connectionString);
            conn.Open();
            return conn;
        }

        private static SQLiteParameter Param(string name, object value)
        {
            return new SQLiteParameter(name, value ?? DBNull.Value);
        }

        public Dictionary<string, object> One(string sql, params object[] args)
        {
            var rows = Query(sql, args);
            return rows.Count > 0 ? rows[0] : null;
        }

        public List<Dictionary<string, object>> Query(string sql, params object[] args)
        {
            var result = new List<Dictionary<string, object>>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++)
                    cmd.Parameters.Add(Param("@p" + i.ToString(CultureInfo.InvariantCulture), args[i]));
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var row = new Dictionary<string, object>();
                        for (int i = 0; i < reader.FieldCount; i++)
                        {
                            object value = reader.IsDBNull(i) ? null : reader.GetValue(i);
                            row[reader.GetName(i)] = value;
                        }
                        result.Add(row);
                    }
                }
            }
            return result;
        }

        public long Execute(string sql, params object[] args)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; i++)
                    cmd.Parameters.Add(Param("@p" + i.ToString(CultureInfo.InvariantCulture), args[i]));
                cmd.ExecuteNonQuery();
                return conn.LastInsertRowId;
            }
        }

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
        }
    }
}
