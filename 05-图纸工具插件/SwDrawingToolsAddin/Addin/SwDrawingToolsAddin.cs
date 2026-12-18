using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

[assembly: AssemblyTitle("SwDrawingToolsAddin")]
[assembly: AssemblyDescription("工程图尺寸布局优化 + DWG 映射导出")]
// AssemblyVersion is part of the COM registration identity and stays stable at 1.0.0.0
// so existing HKLM registration keeps binding. AssemblyFileVersion tracks the build.
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: ComVisible(false)]

namespace SwDrawingToolsAddin
{
    [ComVisible(true)]
    [Guid("8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37")]
    [ProgId("SwDrawingToolsAddin.Connect")]
    public class SwDrawingToolsConnect : ISwAddin
    {
        public const string AddinGuid = "8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37";
        public const string PaneProgId = "SwDrawingToolsAddin.Pane";

        private ISldWorks _sw;
        private int _cookie;
        private ITaskpaneView _pane;
        private bool _connected;

        public static SwDrawingToolsConnect Instance { get; private set; }
        public ISldWorks SwApp { get { return _sw; } }

        private static void Log(string message)
        {
            try
            {
                ToolConfig.EnsureDirectories();
                string path = Path.Combine(ToolConfig.WorkspaceDir, "addin.log");
                // 日志轮转：超过 512KB 时归档为 addin-<timestamp>.log，避免无限增长。
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 512L * 1024L)
                {
                    string archive = Path.Combine(ToolConfig.WorkspaceDir,
                        "addin-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                    File.Move(path, archive);
                }
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + System.Environment.NewLine);
            }
            catch (Exception) { }
        }

        private static string IconPath(string file)
        {
            var candidates = new System.Collections.Generic.List<string>();
            try
            {
                string loc = typeof(SwDrawingToolsConnect).Assembly.Location;
                if (!string.IsNullOrEmpty(loc))
                    candidates.Add(Path.GetDirectoryName(loc));
            }
            catch (Exception) { }
            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            candidates.Add(ToolConfig.InstallDir);
            foreach (string dir in candidates)
            {
                if (string.IsNullOrEmpty(dir))
                    continue;
                string path = Path.Combine(dir, "icons", file);
                if (File.Exists(path))
                    return path;
            }
            return Path.Combine(candidates.Count > 0 ? candidates[0] : ".", "icons", file);
        }

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            Log("ConnectToSW start");
            // 运行时兜底：缺失字体自动补齐（用户级，无需管理员）。失败不阻断插件加载。
            try
            {
                var fontResult = FontProvisionService.EnsureAll(false);
                Log("FontProvision: " + fontResult.Summary);
            }
            catch (Exception fontExc) { Log("FontProvision skipped: " + fontExc.Message); }
            try
            {
                string asmLocation = typeof(SwDrawingToolsConnect).Assembly.Location;
                string asmStamp = "";
                try { asmStamp = File.GetLastWriteTime(asmLocation).ToString("yyyy-MM-dd HH:mm:ss"); } catch (Exception) { }
                Log("ConnectToSW asm=" + asmLocation + " mtime=" + asmStamp);
            }
            catch (Exception) { }
            try
            {
                _sw = (ISldWorks)ThisSW;
                _cookie = Cookie;
                _sw.SetAddinCallbackInfo2(0, this, _cookie);
                Log("Callback registered");
                _sw.AddMenuItem4((int)swDocumentTypes_e.swDocDRAWING, _cookie,
                    "图纸工具(&D)", -1, "ShowToolsPane@SwDrawingToolsAddin", "",
                    "打开图纸工具面板（尺寸布局 / DWG 映射导出）", IconPath("plugin_menu.bmp"));
                Log("Menu added");
                Instance = this;
                _connected = true;
                ShowToolsPane();
                Log("ConnectToSW done");
                return true;
            }
            catch (Exception exc)
            {
                Log("ConnectToSW failed: " + exc.ToString());
                throw;
            }
        }

        public bool DisconnectFromSW()
        {
            _connected = false;
            if (_pane != null)
            {
                try { _pane.DeleteView(); }
                catch (Exception) { }
                try { Marshal.ReleaseComObject(_pane); }
                catch (Exception) { }
                _pane = null;
            }
            Instance = null;
            _sw = null;
            return true;
        }

        public void ShowToolsPane()
        {
            Log("ShowToolsPane called");
            try
            {
                if (!_connected || _sw == null)
                {
                    Log("ShowToolsPane skipped: not connected");
                    return;
                }
                if (_pane != null)
                {
                    _pane.ShowView();
                    return;
                }
                string[] icons = new string[]
                {
                    IconPath("plugin_20.png"), IconPath("plugin_32.png"), IconPath("plugin_40.png"),
                    IconPath("plugin_64.png"), IconPath("plugin_96.png"), IconPath("plugin_128.png")
                };
                try
                {
                    _pane = _sw.CreateTaskpaneView3(icons, "图纸工具");
                }
                catch (Exception)
                {
                    _pane = _sw.CreateTaskpaneView2(IconPath("plugin_tab.bmp"), "图纸工具");
                }
                Log("Taskpane view created");
                if (_pane == null)
                {
                    Log("Taskpane view is null");
                    _sw.SendMsgToUser2("图纸工具面板创建失败。",
                        (int)swMessageBoxIcon_e.swMbStop, (int)swMessageBoxBtn_e.swMbOk);
                    return;
                }
                if (_pane.AddControl(PaneProgId, "") == null)
                {
                    Log("Taskpane AddControl failed: " + PaneProgId);
                    _sw.SendMsgToUser2("图纸工具面板控件加载失败：" + PaneProgId,
                        (int)swMessageBoxIcon_e.swMbStop, (int)swMessageBoxBtn_e.swMbOk);
                }
                else
                {
                    Log("Taskpane AddControl OK");
                    try { _pane.ShowView(); Log("Taskpane ShowView OK"); }
                    catch (Exception excShow) { Log("Taskpane ShowView failed: " + excShow.Message); }
                }
            }
            catch (Exception exc)
            {
                Log("ShowToolsPane failed: " + exc.ToString());
                if (_sw != null)
                    _sw.SendMsgToUser2("图纸工具面板打开失败：" + exc.Message,
                        (int)swMessageBoxIcon_e.swMbStop, (int)swMessageBoxBtn_e.swMbOk);
            }
        }
    }
}
