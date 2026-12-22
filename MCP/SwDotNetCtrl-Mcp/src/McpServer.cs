using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using SwTplAddin;

namespace SwDotNetCtrlMcp
{
    /// <summary>最小 MCP stdio 服务端：JSON-RPC 2.0 + tools/list + tools/call。</summary>
    internal sealed class McpServer
    {
        private const string DefaultProtocol = "2024-11-05";

        private readonly string _name;
        private readonly string _version;
        private readonly SwDotNetTools _impl;
        private readonly ToolRegistry _registry;
        private readonly JavaScriptSerializer _json;
        private readonly string _logFile;

        public McpServer(string name, string version)
        {
            _name = name;
            _version = version;
            _impl = new SwDotNetTools();
            _registry = new ToolRegistry(_impl);
            _json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 100 };

            string projectDir = Path.GetFullPath(Path.Combine(
                Path.GetDirectoryName(typeof(McpServer).Assembly.Location), ".."));
            string logDir = Path.Combine(projectDir, "logs");
            Directory.CreateDirectory(logDir);
            _logFile = Path.Combine(logDir, "tool_calls.jsonl");
        }

        public void Run()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            Console.Error.WriteLine(_name + " " + _version + " ready (stdio, dotnet-direct)");

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string response;
                try { response = Handle(line); }
                catch (Exception exc)
                {
                Console.Error.WriteLine("request failed: " + exc.Message);
                response = ErrorResponse(null, -32603, TplGuard.Describe(exc));
                }
                if (response == null) continue;
                Console.Out.WriteLine(response);
                Console.Out.Flush();
            }
        }

        private string Handle(string line)
        {
            object decoded = _json.DeserializeObject(line);
            var request = decoded as Dictionary<string, object>;
            if (request == null)
                return ErrorResponse(null, -32700, "Parse error: expected JSON object");

            bool hasId = request.ContainsKey("id");
            object id = hasId ? request["id"] : null;
            string method = DirectJson.Str(request, "method");
            if (string.IsNullOrEmpty(method))
                return hasId ? ErrorResponse(id, -32600, "Invalid Request: missing method") : null;

            var p = DirectJson.AsDict(DirectJson.Get(request, "params"));
            if (p == null) p = new Dictionary<string, object>();

            if (method.StartsWith("notifications/", StringComparison.Ordinal))
                return null;

            if (method == "initialize")
                return Success(id, Initialize(p));
            if (method == "ping")
                return Success(id, new Dictionary<string, object>());
            if (method == "tools/list")
                return Success(id, ListTools());
            if (method == "tools/call")
                return Success(id, CallTool(p));
            if (method == "resources/list")
                return Success(id, DirectJson.Dict("resources", new object[0]));
            if (method == "prompts/list")
                return Success(id, DirectJson.Dict("prompts", new object[0]));

            return hasId ? ErrorResponse(id, -32601, "Method not found: " + method) : null;
        }

        private Dictionary<string, object> Initialize(Dictionary<string, object> p)
        {
            string protocol = DirectJson.Str(p, "protocolVersion");
            if (string.IsNullOrEmpty(protocol)) protocol = DefaultProtocol;
            var capabilities = DirectJson.Dict(
                "tools", DirectJson.Dict("listChanged", false),
                "resources", DirectJson.Dict("subscribe", false, "listChanged", false),
                "prompts", DirectJson.Dict("listChanged", false));
            return DirectJson.Dict(
                "protocolVersion", protocol,
                "capabilities", capabilities,
                "serverInfo", DirectJson.Dict("name", _name, "version", _version),
                "instructions",
                "SwDotNetCtrl-Mcp 直接复用 SolidWorks .NET 直连层。先调用 swdotnet_server_info 确认 workspace 边界；" +
                "模板链路用 swdotnet_tpl_*；低级 SolidWorks 写操作只允许 template_lib/workspace 下的副本。");
        }

        private Dictionary<string, object> ListTools()
        {
            var tools = new List<object>();
            foreach (ToolSpec tool in _registry.All)
            {
                tools.Add(DirectJson.Dict(
                    "name", tool.Name,
                    "description", tool.Description,
                    "inputSchema", DirectJson.ParseAny(tool.InputSchema)));
            }
            return DirectJson.Dict("tools", tools.ToArray());
        }

        private Dictionary<string, object> CallTool(Dictionary<string, object> p)
        {
            string name = DirectJson.Str(p, "name");
            var args = DirectJson.AsDict(DirectJson.Get(p, "arguments"));
            if (args == null) args = new Dictionary<string, object>();

            ToolSpec tool = name == null ? null : _registry.Find(name);
            if (tool == null)
                return ToolResult(true, "Unknown tool: " + (name ?? "<null>"));

            var watch = Stopwatch.StartNew();
            try
            {
                object result = tool.Handler(args);
                watch.Stop();
                LogToolCall(name, args, true, null, watch.ElapsedMilliseconds);
                return ToolResult(false, DirectJson.Stringify(result));
            }
            catch (Exception exc)
            {
                watch.Stop();
                LogToolCall(name, args, false, TplGuard.Describe(exc), watch.ElapsedMilliseconds);
                return ToolResult(true, TplGuard.Describe(exc));
            }
        }

        private static Dictionary<string, object> ToolResult(bool isError, string text)
        {
            return DirectJson.Dict(
                "content", new object[] { DirectJson.Dict("type", "text", "text", text) },
                "isError", isError);
        }

        private void LogToolCall(string name, Dictionary<string, object> args, bool ok,
                                 string error, long milliseconds)
        {
            try
            {
                var entry = DirectJson.Dict(
                    "ts", DateTime.UtcNow.ToString("o"),
                    "tool", name,
                    "ok", ok,
                    "ms", milliseconds,
                    "args", args,
                    "error", error);
                File.AppendAllText(_logFile, DirectJson.Stringify(entry) + Environment.NewLine, Encoding.UTF8);
                Console.Error.WriteLine(string.Format(
                    "tool {0} ok={1} ms={2} error={3}", name, ok, milliseconds, error ?? "-"));
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine("audit failed: " + exc.Message);
            }
        }

        private string Success(object id, object result)
        {
            return _json.Serialize(DirectJson.Dict(
                "jsonrpc", "2.0", "id", id, "result", result));
        }

        private string ErrorResponse(object id, int code, string message)
        {
            return _json.Serialize(DirectJson.Dict(
                "jsonrpc", "2.0",
                "id", id,
                "error", DirectJson.Dict("code", code, "message", message)));
        }
    }
}
