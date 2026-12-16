using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SwTplAddin;

namespace LinkSmoke
{
    /// <summary>
    /// 验证“新增模板自动校验关联尺寸 + 调整为参数关联状态”：
    /// 复制模板库到临时目录（避免污染真实台账），用 TPLLIB_ROOT 指向副本，
    /// 对一个 basic 模板调用 LinkTemplateParams，检查 template_param 写入与 param_level=full。
    /// 依赖运行中的 SolidWorks（与 DirectSmoke 同样的 COM 链路）。
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string code = args.Length > 0
                ? args[0]
                : "RP-11-16(马达90W,1350转)_20261214193204";
            string realRoot = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "template_lib"));
            string tempRoot = Path.Combine(Path.GetTempPath(),
                "swtpl_linksmoke_" + Guid.NewGuid().ToString("N"));

            var watch = Stopwatch.StartNew();
            try
            {
                CopyDir(realRoot, tempRoot);
                Environment.SetEnvironmentVariable("TPLLIB_ROOT", tempRoot);

                using (var svc = new TplDirectService())
                {
                    var before = svc.TemplateDetail(code);
                    int beforeParams = DirectJson.Rows(before, "params").Count;
                    var beforeTemplate = DirectJson.Get(before, "template") as Dictionary<string, object>;
                    string beforeLevel = beforeTemplate == null ? null : DirectJson.Str(beforeTemplate, "param_level");

                    var result = svc.LinkTemplateParams(code);
                    Console.WriteLine("link result: dims={0} keys={1} level={2}",
                        DirectJson.Num(result, "dimensions"),
                        DirectJson.Num(result, "key_params"),
                        DirectJson.Str(result, "param_level"));

                    var after = svc.TemplateDetail(code);
                    int afterParams = DirectJson.Rows(after, "params").Count;
                    var afterTemplate = DirectJson.Get(after, "template") as Dictionary<string, object>;
                    string afterLevel = afterTemplate == null ? null : DirectJson.Str(afterTemplate, "param_level");
                    int keys = DirectJson.Rows(after, "params").Count(
                        p => DirectJson.Bool(p, "is_key"));

                    Console.WriteLine("before: params={0} level={1}; after: params={2} keys={3} level={4}",
                        beforeParams, beforeLevel, afterParams, keys, afterLevel);

                    bool ok = DirectJson.Num(result, "dimensions") > 0 &&
                              afterParams > beforeParams &&
                              afterParams == (int)DirectJson.Num(result, "dimensions") &&
                              keys > 0 &&
                              string.Equals(afterLevel, "full", StringComparison.Ordinal);
                    Console.WriteLine("check: linked={0} params_added={1} keys={2} level_full={3} => {4}",
                        DirectJson.Num(result, "dimensions") > 0,
                        afterParams > beforeParams, keys > 0,
                        string.Equals(afterLevel, "full", StringComparison.Ordinal),
                        ok ? "PASS" : "FAIL");
                    return ok ? 0 : 2;
                }
            }
            catch (Exception exc)
            {
                Console.WriteLine("EXCEPTION: " + exc);
                return 3;
            }
            finally
            {
                Environment.SetEnvironmentVariable("TPLLIB_ROOT", null);
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); }
                catch (Exception) { }
                Console.WriteLine("elapsed: {0} ms", watch.ElapsedMilliseconds);
            }
        }

        private static void CopyDir(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar);
                string target = Path.Combine(dest, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
        }
    }
}
