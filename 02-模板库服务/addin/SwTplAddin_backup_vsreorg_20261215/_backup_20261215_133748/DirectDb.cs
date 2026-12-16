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
        private readonly string _libraryRoot;

        public DirectDb(string dbPath)
        {
            string dir = System.IO.Path.GetDirectoryName(dbPath);
            _libraryRoot = string.IsNullOrEmpty(dir)
                ? System.IO.Path.GetFullPath(".")
                : System.IO.Path.GetFullPath(dir);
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
                // 默认根目录也是一个模板源：新增模板/图纸未指定其它源时归入它。
                // 用固定 code 保证幂等；root_path 始终指向当前库根目录（配置可能改变）。
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT id, root_path FROM template_source WHERE code = @p0";
                    cmd.Parameters.Add(Param("@p0", "DEFAULT"));
                    string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            object id = reader["id"];
                            string stored = Convert.ToString(reader["root_path"]);
                            reader.Close();
                            if (!string.Equals(stored, _libraryRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                using (var upd = conn.CreateCommand())
                                {
                                    upd.CommandText = "UPDATE template_source SET root_path=@p0 WHERE id=@p1";
                                    upd.Parameters.Add(Param("@p0", _libraryRoot));
                                    upd.Parameters.Add(Param("@p1", id));
                                    upd.ExecuteNonQuery();
                                }
                            }
                        }
                        else
                        {
                            reader.Close();
                            using (var ins = conn.CreateCommand())
                            {
                                ins.CommandText =
                                    "INSERT INTO template_source (code, label, root_path, note, created_at) " +
                                    "VALUES (@p0,@p1,@p2,@p3,@p4)";
                                ins.Parameters.Add(Param("@p0", "DEFAULT"));
                                ins.Parameters.Add(Param("@p1", "默认根目录（模板库）"));
                                ins.Parameters.Add(Param("@p2", _libraryRoot));
                                ins.Parameters.Add(Param("@p3", "新导入模板/图纸默认复制到此目录，未指定源时归入"));
                                ins.Parameters.Add(Param("@p4", now));
                                ins.ExecuteNonQuery();
                            }
                        }
                    }
                }
                // 历史模板文件都在库根下，DEFAULT 源就绪后把未指定源的统一归入它。
                using (var backfill = conn.CreateCommand())
                {
                    backfill.CommandText =
                        "UPDATE template SET source_id = (SELECT id FROM template_source WHERE code='DEFAULT') " +
                        "WHERE source_id IS NULL;";
                    backfill.ExecuteNonQuery();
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
