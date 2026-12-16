using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

[assembly: AssemblyTitle("SwTplAddin")]
[assembly: AssemblyDescription("零件模板库 TaskPane（M2）")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: ComVisible(false)]

namespace SwTplAddin
{
    /// <summary>
    /// SolidWorks Add-in 入口：注册 TaskPane、菜单项，菜单可切换任务窗格。
    /// CLSID 必须与 install.ps1 中写入的注册表 GUID 一致。
    /// </summary>
    [ComVisible(true)]
    [Guid("7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31")]
    [ProgId("SwTplAddin.SwTplConnect")]
    public class SwTplConnect : ISwAddin
    {
        public const string AddinGuid = "7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31";
        public const string PaneProgId = "SwTplAddin.SwTplPane";

        public static SwTplConnect Instance { get; private set; }

        // 插件图标：相对插件 DLL 所在目录。SolidWorks 以 COM 方式加载 Add-in 时
        // AppDomain.BaseDirectory 可能指向 SW 安装目录，必须用程序集自身位置。
        private static string IconPath(string fileName)
        {
            var candidates = new System.Collections.Generic.List<string>();
            try
            {
                string loc = typeof(SwTplConnect).Assembly.Location;
                if (!string.IsNullOrEmpty(loc)) candidates.Add(Path.GetDirectoryName(loc));
            }
            catch { }
            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            candidates.Add(Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                "SwTplAddin"));
            foreach (string dir in candidates)
            {
                if (!string.IsNullOrEmpty(dir) &&
                    File.Exists(Path.Combine(dir, "icons", fileName)))
                    return Path.Combine(dir, "icons", fileName);
            }
            return Path.Combine(candidates[0] ?? ".", "icons", fileName);
        }

        /// <summary>
        /// 优先用 CreateTaskpaneView3 提供六个分辨率的图标，解决旧版 32x32 BMP
        /// 被 SolidWorks 忽略而显示成默认文件夹图标的问题；低版本回退到合规的
        /// 16x18/16 色 BMP。
        /// </summary>
        private ITaskpaneView CreatePaneView()
        {
            try
            {
                var icons = new string[]
                {
                    IconPath("plugin_20.png"),
                    IconPath("plugin_32.png"),
                    IconPath("plugin_40.png"),
                    IconPath("plugin_64.png"),
                    IconPath("plugin_96.png"),
                    IconPath("plugin_128.png")
                };
                var view = _swApp.CreateTaskpaneView3(icons, "零件模板库");
                if (view != null)
                    return view;
            }
            catch
            {
                // 旧版 SolidWorks 不支持 CreateTaskpaneView3 时静默回退。
            }
            return _swApp.CreateTaskpaneView2(IconPath("plugin_tab.bmp"), "零件模板库");
        }

        private ISldWorks _swApp;
        private int _addinCookie;
        private ITaskpaneView _paneView;

        public ISldWorks SwApp { get { return _swApp; } }

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            _swApp = (ISldWorks)ThisSW;
            _addinCookie = Cookie;
            _swApp.SetAddinCallbackInfo2(0, this, _addinCookie);
            _swApp.AddMenuItem4(
                (int)swDocumentTypes_e.swDocPART, _addinCookie,
                "零件模板库(&T)", -1, "ShowTplPane@SwTplAddin", "",
                "打开零件模板库面板", IconPath("plugin_menu.bmp"));
            Instance = this;
            ShowTplPane();
            return true;
        }

        public bool DisconnectFromSW()
        {
            if (_paneView != null)
            {
                _paneView.DeleteView();
                Marshal.ReleaseComObject(_paneView);
                _paneView = null;
            }
            Instance = null;
            return true;
        }

        /// <summary>菜单回调：显示/聚焦任务窗格。</summary>
        public void ShowTplPane()
        {
            try
            {
                if (_paneView != null)
                {
                    _paneView.ShowView();
                    return;
                }
                _paneView = CreatePaneView();
                if (_paneView == null)
                {
                    _swApp.SendMsgToUser2("任务窗格创建失败：请确认 Add-in 注册完整（install.ps1）。",
                        (int)swMessageBoxIcon_e.swMbStop,
                        (int)swMessageBoxBtn_e.swMbOk);
                    return;
                }
                if (_paneView.AddControl(PaneProgId, "") == null)
                {
                    _swApp.SendMsgToUser2("任务窗格控件加载失败：" + PaneProgId,
                        (int)swMessageBoxIcon_e.swMbStop,
                        (int)swMessageBoxBtn_e.swMbOk);
                }
            }
            catch (Exception exc)
            {
                _swApp.SendMsgToUser2("模板库面板打开失败：" + exc.Message,
                    (int)swMessageBoxIcon_e.swMbStop,
                    (int)swMessageBoxBtn_e.swMbOk);
            }
        }
    }
}
