using System;
using System.IO;
using System.Text;
using SwTplAddin;

namespace SwDotNetCtrlMcp
{
    internal static class Program
    {
        private const string ServerName = "SwDotNetCtrl-Mcp";
        private const string ServerVersion = "1.0.0";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (Has(args, "--selfcheck"))
                    return SelfCheck();
                var server = new McpServer(ServerName, ServerVersion);
                server.Run();
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine("fatal: " + exc);
                return 1;
            }
        }

        private static bool Has(string[] args, string token)
        {
            if (args == null) return false;
            foreach (string arg in args)
                if (string.Equals(arg, token, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static int SelfCheck()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            using (var tools = new SwDotNetTools())
            {
                string assemblyDir = Path.GetDirectoryName(typeof(Program).Assembly.Location);
                Console.WriteLine("server=" + ServerName + " version=" + ServerVersion);
                Console.WriteLine("assembly=" + assemblyDir);
                Console.WriteLine("direct_config=" + (File.Exists(Path.Combine(assemblyDir, "direct.json"))
                    ? "OK" : "MISSING"));
                Console.WriteLine("tool_count=" + new ToolRegistry(tools).All.Count);
                Console.WriteLine("templates=" + DirectJson.Get(tools.TplHealth(), "templates"));
                Console.WriteLine("sw=" + DirectJson.Get(tools.Status(), "connected"));
            }
            return 0;
        }
    }
}
