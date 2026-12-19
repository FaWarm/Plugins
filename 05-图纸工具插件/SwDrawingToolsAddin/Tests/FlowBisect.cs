using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SolidWorks.Interop.sldworks;
using SwDrawingToolsAddin;

/// <summary>诊断：复现 PaneLive 各步（分析/检查/批量失败/区域扫描）后保存图纸，定位哪一步导致保存后的图纸丢失视图几何。</summary>
class FlowBisect
{
    static void Inject(ToolPaneView view, string field, object value)
    {
        typeof(ToolPaneView).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(view, value);
    }
    static T Get<T>(ToolPaneView view, string name) where T : FrameworkElement { return (T)view.FindName(name); }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string file = Path.GetFullPath(args[0]);
            string mode = args[1];
            var sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            var doc = sw.ActiveDoc as ModelDoc2;
            if (doc == null || !string.Equals(doc.GetPathName(), file, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Active document is not the test copy: " + file);
            if (mode == "plain")
            {
                int e0 = 0, w0 = 0;
                bool ok0 = doc.Save3((int)SolidWorks.Interop.swconst.swSaveAsOptions_e.swSaveAsOptions_Silent, ref e0, ref w0);
                Console.WriteLine("PLAIN SAVE ok=" + ok0 + " err=" + e0 + " size=" + new FileInfo(file).Length);
                return 0;
            }
            typeof(ToolConfig).GetField("_installDir", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, ToolConfig.AssemblyDir);
            ToolConfig.EnsureDirectories();
            if (mode == "svconly")
            {
                var l0 = new DimLayoutService(sw);
                var p0 = new PageScopeService(sw, l0);
                var c0 = new DrawingCheckService(sw);
                var r0 = new DrawingRegionService(sw);
                int e1 = 0, w1 = 0;
                bool ok1 = doc.Save3((int)SolidWorks.Interop.swconst.swSaveAsOptions_e.swSaveAsOptions_Silent, ref e1, ref w1);
                Console.WriteLine("SVCONLY SAVE ok=" + ok1 + " err=" + e1 + " size=" + new FileInfo(file).Length);
                return 0;
            }
            var view = new ToolPaneView();
            var layout = new DimLayoutService(sw);
            Inject(view, "_pages", new PageScopeService(sw, layout));
            Inject(view, "_checker", new DrawingCheckService(sw));
            Inject(view, "_region", new DrawingRegionService(sw));
            var tabs = Get<TabControl>(view, "ToolTabs");
            string[] steps = mode == "saveonly" ? new string[0] : mode.Split('+');
            foreach (string step in steps)
            {
                if (step == "analyze")
                {
                    Get<Expander>(view, "PageSection").IsExpanded = true;
                    Click(view, "AnalyzePagesButton");
                    Console.WriteLine("ANALYZE dims=" + Get<DataGrid>(view, "DimGrid").Items.Count);
                }
                else if (step == "check")
                {
                    tabs.SelectedIndex = 2;
                    Click(view, "CheckButton");
                    Console.WriteLine("CHECK items=" + Get<DataGrid>(view, "CheckGrid").Items.Count);
                }
                else if (step == "region")
                {
                    Get<Expander>(view, "RegionSection").IsExpanded = true;
                    Click(view, "RegionScanButton");
                    Console.WriteLine("REGION views=" + Get<DataGrid>(view, "RegionGrid").Items.Count);
                }
                else if (step == "batch")
                {
                    tabs.SelectedIndex = 1;
                    Get<TextBox>(view, "ProfileBox").Text = args[2];
                    Get<TextBox>(view, "OutputBox").Text = Path.GetDirectoryName(file);
                    Get<TextBox>(view, "BatchFilesBox").Text = Path.Combine(Path.GetDirectoryName(file), "missing-for-ui-test.SLDDRW");
                    Click(view, "BatchStartButton");
                    var frame = new DispatcherFrame();
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    timer.Tick += (s, e) => { if (Get<Button>(view, "BatchStartButton").IsEnabled || DateTime.UtcNow >= deadline) frame.Continue = false; };
                    timer.Start();
                    Dispatcher.PushFrame(frame);
                    timer.Stop();
                    Console.WriteLine("BATCH done");
                }
                else if (step == "map")
                {
                    tabs.SelectedIndex = 1;
                    Get<TextBox>(view, "ProfileBox").Text = args[2];
                    Click(view, "BuildMapButton");
                    Console.WriteLine("MAP ok");
                }
                else throw new Exception("unknown step " + step);
            }
            if (mode != "none" && mode != "nosave")
            {
                Console.WriteLine("PRE_SAVE size=" + new FileInfo(file).Length);
                int e2 = 0, w2 = 0;
                bool ok = doc.Save3((int)SolidWorks.Interop.swconst.swSaveAsOptions_e.swSaveAsOptions_Silent, ref e2, ref w2);
                Console.WriteLine("SAVE ok=" + ok + " err=" + e2 + " warn=" + w2 + " size=" + new FileInfo(file).Length);
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("ERR " + ex.Message); return 1; }
    }

    static void Click(ToolPaneView view, string name)
    {
        var btn = Get<Button>(view, name);
        if (!btn.IsEnabled) throw new InvalidOperationException(name + " disabled");
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, btn));
    }
}
