using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace SwTplAddin
{
    /// <summary>
    /// 管理窗数据层：从旧 LibraryManagerForm 抽出的所有台账/路径/CRUD 逻辑，
    /// 不依赖任何 WinForms/WPF 控件，供 WPF ManagerWindow 调用。
    /// SQL 与语义与原管理窗逐条一致（DESIGN.md §9 保持数据链路不变）。
    /// </summary>
    public sealed class ManagerData : IDisposable
    {
        private readonly TplDirectConfig _config;
        private readonly DirectDb _db;
        private readonly Dictionary<string, string> _fileStateCache = new Dictionary<string, string>();

        public TplDirectConfig Config { get { return _config; } }

        public ManagerData()
        {
            _config = TplDirectConfig.Load();
            _db = new DirectDb(_config.DbPath);
        }

        public void Dispose() { if (_db != null) _db.Dispose(); }

        // ---------- 通用 ----------
        internal static string S(object value)
        { return value == null || value == DBNull.Value ? "" : Convert.ToString(value); }

        public static string StatusText(string code)
        {
            switch (code)
            {
                case "active": return "启用";
                case "retired": return "停用";
                case "draft": return "草稿";
                default: return string.IsNullOrEmpty(code) ? "—" : code;
            }
        }

        internal static string Now() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); }

        // ---------- 查询 ----------
        public List<Dictionary<string, object>> Categories()
        {
            return _db.Query(
                "SELECT c.id, c.code, c.name, c.sort_order, " +
                "(SELECT COUNT(*) FROM template t WHERE t.category_id = c.id) AS template_count " +
                "FROM category c ORDER BY c.sort_order, c.name");
        }

        public List<Dictionary<string, object>> Sources()
        {
            return _db.Query(
                "SELECT s.id, s.label, s.root_path, s.code, s.note, " +
                "(SELECT COUNT(*) FROM template t WHERE t.source_id=s.id) AS templates " +
                "FROM template_source s ORDER BY s.id");
        }

        public List<Dictionary<string, object>> Templates(string search, long categoryId, int sourceMode, long sourceId)
        {
            var args = new List<object>();
            string sql =
                "SELECT t.*, c.name AS category, s.label AS source_label, s.root_path AS source_root, " +
                "(SELECT COUNT(*) FROM template_param p WHERE p.template_id = t.id) AS params " +
                "FROM template t LEFT JOIN category c ON c.id = t.category_id " +
                "LEFT JOIN template_source s ON s.id = t.source_id WHERE 1=1";
            if (!string.IsNullOrEmpty(search))
            {
                sql += " AND (t.code LIKE @p0 OR t.name LIKE @p0)";
                args.Add("%" + search + "%");
            }
            if (categoryId > 0)
            {
                string param = "@p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                sql += " AND t.category_id = " + param;
                args.Add(categoryId);
            }
            // sourceMode: 0=全部 1=指定源 2=未指定源
            if (sourceMode == 1 && sourceId > 0)
            {
                string param = "@p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                sql += " AND t.source_id = " + param;
                args.Add(sourceId);
            }
            else if (sourceMode == 2)
                sql += " AND t.source_id IS NULL";
            sql += " ORDER BY t.code";
            return _db.Query(sql, args.ToArray());
        }

        public List<Dictionary<string, object>> Drawings()
        {
            var rows = _db.Query(
                "SELECT t.*, c.name AS category FROM template t " +
                "LEFT JOIN category c ON c.id = t.category_id " +
                "WHERE t.drawing_path IS NOT NULL AND t.drawing_path <> '' ORDER BY t.code");
            foreach (var row in rows)
            {
                long id = Convert.ToInt64(row["id"]);
                var session = _db.One(
                    "SELECT drawing_no, ended_at, drawing_sync_json, sync_result_json " +
                    "FROM edit_session WHERE template_id = @p0 " +
                    "AND (drawing_no IS NOT NULL OR drawing_sync_json IS NOT NULL) " +
                    "ORDER BY id DESC LIMIT 1", id);
                row["session"] = session;
                string lastNo = session == null ? "" : S(session["drawing_no"]);
                string lastTime = session == null ? "" : S(session["ended_at"]);
                string syncState = "未同步";
                if (session != null)
                {
                    var sync = DirectJson.Parse(S(session["drawing_sync_json"]));
                    var actions = DirectJson.AsDict(DirectJson.Get(sync, "actions"));
                    bool insertOk = actions == null || DirectJson.Bool(actions, "insert_ok");
                    syncState = string.IsNullOrEmpty(lastTime) ? "进行中" : (insertOk ? "已同步" : "部分失败");
                }
                row["_lastNo"] = lastNo;
                row["_lastTime"] = lastTime;
                row["_syncState"] = syncState;
            }
            return rows;
        }

        public Dictionary<string, object> TemplateSyncDetail(long id)
        {
            var session = _db.One(
                "SELECT drawing_no, ended_at, drawing_sync_json, sync_result_json " +
                "FROM edit_session WHERE template_id = @p0 " +
                "AND (drawing_no IS NOT NULL OR drawing_sync_json IS NOT NULL) " +
                "ORDER BY id DESC LIMIT 1", id);
            if (session == null) return null;
            return new Dictionary<string, object>
            {
                { "drawing_no", S(session["drawing_no"]) },
                { "ended_at", S(session["ended_at"]) },
                { "drawing_sync_json", S(session["drawing_sync_json"]) },
                { "sync_result_json", S(session["sync_result_json"]) }
            };
        }

        // ---------- 文件状态 ----------
        public string ThumbState(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return "无";
            string full = ResolveLibraryPath(relative);
            return (full == null || !File.Exists(full)) ? "缺失" : "有";
        }

        public string FileState(string relative, string expected)
        {
            if (string.IsNullOrEmpty(relative)) return "无";
            string full = ResolveLibraryPath(relative);
            if (full == null) return "越界";
            if (!File.Exists(full)) return "缺失";
            string key = relative + "|" + S(expected);
            string cached;
            if (_fileStateCache.TryGetValue(key, out cached)) return cached;
            string state;
            try
            {
                string actual = Sha256(full);
                state = string.Equals(actual, S(expected), StringComparison.OrdinalIgnoreCase) ? "有效" : "哈希不符";
            }
            catch (Exception) { state = "读取失败"; }
            _fileStateCache[key] = state;
            return state;
        }

        // ---------- 路径工具 ----------
        public List<string> AllowedRoots()
        {
            char sep = Path.DirectorySeparatorChar;
            var roots = new List<string>();
            roots.Add(Path.GetFullPath(_config.LibraryRoot).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep);
            foreach (var row in _db.Query("SELECT root_path FROM template_source"))
            {
                string rp = S(row["root_path"]);
                if (string.IsNullOrWhiteSpace(rp)) continue;
                try
                {
                    string prefix = Path.GetFullPath(rp).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep;
                    if (!roots.Exists(r => string.Equals(r, prefix, StringComparison.OrdinalIgnoreCase)))
                        roots.Add(prefix);
                }
                catch (Exception) { }
            }
            return roots;
        }

        public bool IsAllowedPath(string full)
        {
            foreach (string prefix in AllowedRoots())
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public string ResolveLibraryPath(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            string full = Path.IsPathRooted(stored)
                ? Path.GetFullPath(stored)
                : Path.GetFullPath(Path.Combine(_config.LibraryRoot, stored));
            return IsAllowedPath(full) ? full : null;
        }

        public string ToStoredPath(string fullPath)
        {
            string root = Path.GetFullPath(_config.LibraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(fullPath);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
            if (IsAllowedPath(full)) return full;
            throw new InvalidOperationException("文件不在模板库或模板源目录内：" + fullPath);
        }

        public bool TryRelative(string text, out string relative, out string error)
        {
            relative = null;
            error = null;
            if (string.IsNullOrEmpty(text)) return true;
            try
            {
                relative = Path.IsPathRooted(text)
                    ? (IsAllowedPath(Path.GetFullPath(text)) ? Path.GetFullPath(text) : null)
                    : text.Replace('\\', '/');
                if (relative == null || ResolveLibraryPath(relative) == null)
                {
                    error = "路径越出模板库/模板源目录";
                    return false;
                }
                return true;
            }
            catch (Exception exc) { error = exc.Message; return false; }
        }

        public static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static string SourceDisplay(Dictionary<string, object> row)
        {
            string label = row.ContainsKey("source_label") ? S(row["source_label"]) : null;
            if (!string.IsNullOrEmpty(label)) return label;
            string original = row.ContainsKey("source_path") ? S(row["source_path"]) : null;
            if (string.IsNullOrEmpty(original)) return "—";
            try { string dir = Path.GetDirectoryName(original); return string.IsNullOrEmpty(dir) ? original : Path.GetFileName(dir); }
            catch (Exception) { return original; }
        }

        // ---------- 分类 CRUD ----------
        public long CreateCategoryByName(string name)
        {
            if (_db.One("SELECT id FROM category WHERE name = @p0", name) != null)
                return Convert.ToInt64(_db.One("SELECT id FROM category WHERE name = @p0", name)["id"]);
            string prefix = "CAT";
            int max = 0;
            foreach (var row in _db.Query("SELECT code FROM category"))
            {
                string c = S(row["code"]);
                if (c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    int n;
                    if (int.TryParse(c.Substring(prefix.Length), out n) && n > max) max = n;
                }
            }
            string code = prefix + (max + 1).ToString("D3");
            var sortRow = _db.One("SELECT COALESCE(MAX(sort_order), 0) AS m FROM category");
            int sort = sortRow == null ? 1 : Convert.ToInt32(sortRow["m"]) + 1;
            return _db.Execute("INSERT INTO category (code, name, sort_order) VALUES (@p0, @p1, @p2)", code, name, sort);
        }

        public void SaveCategory(long id, string code, string name, int sort)
        {
            var dup = _db.One("SELECT id FROM category WHERE (code = @p0 OR name = @p1) AND id <> @p2", code, name, id);
            if (dup != null) throw new InvalidOperationException("编码或名称已被其他分类占用：" + code);
            if (id <= 0)
                _db.Execute("INSERT INTO category (code, name, sort_order) VALUES (@p0, @p1, @p2)", code, name, sort);
            else
                _db.Execute("UPDATE category SET code=@p0, name=@p1, sort_order=@p2 WHERE id=@p3", code, name, sort, id);
        }

        public void DeleteCategory(long id)
        {
            var used = _db.One("SELECT COUNT(*) AS n FROM template WHERE category_id = @p0", id);
            if (used != null && Convert.ToInt64(used["n"]) > 0)
                throw new InvalidOperationException("该分类下仍有模板，不能删除。");
            _db.Execute("DELETE FROM category WHERE id = @p0", id);
        }

        public void MoveCategory(long id, int delta)
        {
            var row = _db.One("SELECT sort_order FROM category WHERE id = @p0", id);
            if (row == null) return;
            int fromSort = Convert.ToInt32(row["sort_order"]);
            int toSort = fromSort + delta;
            var other = _db.One("SELECT id FROM category WHERE sort_order = @p0", toSort);
            if (other == null) return;
            long otherId = Convert.ToInt64(other["id"]);
            _db.Execute("UPDATE category SET sort_order=@p0 WHERE id=@p1", toSort, id);
            _db.Execute("UPDATE category SET sort_order=@p0 WHERE id=@p1", fromSort, otherId);
        }

        // ---------- 模板批量 ----------
        public void SetTemplateStatus(long id, string status)
        {
            _db.Execute("UPDATE template SET status=@p0, updated_at=@p1 WHERE id=@p2", status, Now(), id);
        }

        public void DeleteTemplate(long id)
        {
            _db.Execute("DELETE FROM param_shot WHERE param_id IN (SELECT id FROM template_param WHERE template_id=@p0)", id);
            _db.Execute("DELETE FROM template_param WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template_feature WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template_tag WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM edit_session WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template WHERE id=@p0", id);
        }

        public int RepairSha(long id)
        {
            var row = _db.One("SELECT * FROM template WHERE id = @p0", id);
            if (row == null) return 0;
            object modelSha = row.ContainsKey("model_sha256") ? row["model_sha256"] : DBNull.Value;
            object drawingSha = row.ContainsKey("drawing_sha256") ? row["drawing_sha256"] : DBNull.Value;
            string modelRel = S(row["model_path"]);
            string drawingRel = S(row["drawing_path"]);
            int fixedCount = 0;
            if (!string.IsNullOrEmpty(modelRel))
            {
                string full = ResolveLibraryPath(modelRel);
                if (full != null && File.Exists(full)) { modelSha = Sha256(full); fixedCount++; }
            }
            if (!string.IsNullOrEmpty(drawingRel))
            {
                string full = ResolveLibraryPath(drawingRel);
                if (full != null && File.Exists(full)) { drawingSha = Sha256(full); fixedCount++; }
            }
            if (fixedCount > 0)
                _db.Execute("UPDATE template SET model_sha256=@p0, drawing_sha256=@p1, updated_at=@p2 WHERE id=@p3",
                    modelSha, drawingSha, Now(), id);
            return fixedCount;
        }

        public void ClearDrawingPath(long id)
        {
            _db.Execute("UPDATE template SET drawing_path=NULL, drawing_sha256=NULL, updated_at=@p0 WHERE id=@p1", Now(), id);
        }

        // ---------- 模板源 CRUD ----------
        public Dictionary<string, object> AddSource(string label, string rootPath, string note)
        {
            using (var service = new TplDirectService())
                return service.AddSource(label, rootPath, note);
        }

        public Dictionary<string, object> UpdateSource(long id, string label, string rootPath, string note)
        {
            using (var service = new TplDirectService())
                return service.UpdateSource(id, label, rootPath, note);
        }

        public Dictionary<string, object> DeleteSource(long id)
        {
            using (var service = new TplDirectService())
                return service.DeleteSource(id);
        }

        public int TemplateCountForSource(long id)
        {
            var row = _db.One("SELECT COUNT(*) AS n FROM template WHERE source_id = @p0", id);
            return row == null ? 0 : Convert.ToInt32(row["n"]);
        }
    }
}
