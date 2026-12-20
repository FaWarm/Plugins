using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SolidWorks.Interop.sldworks;
using SwDrawingToolsAddin;

class PaneLive
{
    static void Inject(ToolPaneView view,string field,object value)
    {
        typeof(ToolPaneView).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(view,value);
    }
    static T Get<T>(ToolPaneView view,string name) where T:FrameworkElement
    { return (T)view.FindName(name); }
    static void Click(ToolPaneView view,string name)
    {
        var btn=Get<Button>(view,name);
        if(!btn.IsEnabled)throw new InvalidOperationException(name+" disabled");
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var sw=(ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            var doc=sw.ActiveDoc as ModelDoc2;
            if(doc==null || !string.Equals(doc.GetPathName(),Path.GetFullPath(args[0]),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Active document is not the UI test copy.");
            typeof(ToolConfig).GetField("_installDir",BindingFlags.Static|BindingFlags.NonPublic)
                .SetValue(null,ToolConfig.AssemblyDir);
            ToolConfig.EnsureDirectories();
            var view=new ToolPaneView();
            var layout=new DimLayoutService(sw);
            Inject(view,"_pages",new PageScopeService(sw,layout));
            Inject(view,"_checker",new DrawingCheckService(sw));
            Inject(view,"_region",new DrawingRegionService(sw));
            var tabs=Get<TabControl>(view,"ToolTabs");
            Get<Expander>(view,"PageSection").IsExpanded=true;
            Click(view,"AnalyzePagesButton");
            if(Get<DataGrid>(view,"DimGrid").Items.Count==0)throw new Exception("No analyzed dimensions");
            Console.WriteLine("Layout menu: "+Get<DataGrid>(view,"DimGrid").Items.Count+" visible dimensions");
            tabs.SelectedIndex=2;
            Click(view,"CheckButton");
            var check=Get<DataGrid>(view,"CheckGrid");
            if(check.Items.Count==0 || !Get<Button>(view,"SaveCheckReportButton").IsEnabled)
                throw new Exception("No check results");
            check.SelectedIndex=0;
            if(!Get<Button>(view,"LocateIssueButton").IsEnabled)throw new Exception("Locate did not enable");
            Console.WriteLine("Check menu: "+check.Items.Count+" items and locate enabled");
            if (!args.Contains("--skip-region"))
            {
                Get<Expander>(view,"RegionSection").IsExpanded=true;
                Click(view,"RegionScanButton");
                if(Get<DataGrid>(view,"RegionGrid").Items.Count==0)throw new Exception("No view ranges");
                Console.WriteLine("View scope: "+Get<DataGrid>(view,"RegionGrid").Items.Count+" views");
            }
            tabs.SelectedIndex=1;
            var modes=Get<TabControl>(view,"ExportModeTabs");
            Get<TextBox>(view,"ProfileBox").Text=args[1];
            Click(view,"BuildMapButton");
            string map=Get<TextBox>(view,"LiveLogBox").Text;
            if(!map.Contains("字体片段"))throw new Exception("Mapping button failed");
            modes.SelectedIndex=1;
            Get<TextBox>(view,"OutputBox").Text=Path.GetDirectoryName(Path.GetFullPath(args[0]));
            Get<TextBox>(view,"BatchFilesBox").Text=Path.Combine(Path.GetDirectoryName(args[0]),"missing-for-ui-test.SLDDRW");
            Click(view,"BatchStartButton");
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
            var deadline=DateTime.UtcNow.AddSeconds(45);
            timer.Tick+=(sender,e)=>
            {
                if(Get<Button>(view,"BatchStartButton").IsEnabled || DateTime.UtcNow>=deadline)
                    frame.Continue=false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            var row=Get<DataGrid>(view,"BatchGrid").Items.OfType<BatchItemResult>().Single();
            Console.WriteLine("Batch diag: status="+row.Status+" summary="+Get<TextBlock>(view,"BatchSummaryText").Text+
                " reportEnabled="+Get<Button>(view,"BatchReportButton").IsEnabled+
                " layoutEnabled="+Get<TabItem>(view,"LayoutTab").IsEnabled+
                " detailsLen="+Get<TextBox>(view,"BatchDetailsBox").Text.Length+
                " resultChanged="+(map!=Get<TextBox>(view,"LiveLogBox").Text));
            if(!row.Status.Contains("失败")) throw new Exception("Batch failure isolation failed: status="+row.Status);
            if(!Get<Button>(view,"BatchReportButton").IsEnabled) throw new Exception("Batch report button disabled");
            if(!Get<TabItem>(view,"LayoutTab").IsEnabled) throw new Exception("Layout tab still disabled");
            if(!Get<TextBox>(view,"LiveLogBox").Text.Contains("字体片段")) throw new Exception("Mapping result lost");
            if(string.IsNullOrWhiteSpace(Get<TextBox>(view,"BatchDetailsBox").Text)) throw new Exception("Batch details empty");
            Console.WriteLine("Batch menu: failure isolated, actions restored, original single-document log intact");
            if (args.Contains("--export"))
            {
                var connect=new SwDrawingToolsConnect();
                typeof(SwDrawingToolsConnect).GetField("_sw",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(connect,sw);
                typeof(SwDrawingToolsConnect).GetProperty("Instance").GetSetMethod(true).Invoke(null,new object[]{connect});
                Inject(view,"_exporter",new DwgExportService(sw));
                modes.SelectedIndex=0;
                Click(view,"ExportButton");
                if(Get<Button>(view,"ExportButton").IsEnabled)throw new Exception("Export did not enter busy state");
                var exportFrame=new DispatcherFrame();
                var exportTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
                int pumpTicks=0;
                var exportDeadline=DateTime.UtcNow.AddSeconds(180);
                exportTimer.Tick+=(sender,e)=>
                {
                    pumpTicks++;
                    if(Get<Button>(view,"ExportButton").IsEnabled || DateTime.UtcNow>=exportDeadline)
                        exportFrame.Continue=false;
                };
                exportTimer.Start();
                Dispatcher.PushFrame(exportFrame);
                exportTimer.Stop();
                if(!Get<Button>(view,"ExportButton").IsEnabled)throw new Exception("Export did not finish in 180s");
                if(pumpTicks<2)throw new Exception("UI dispatcher did not pump during export");
                string exportLog=Get<TextBox>(view,"LiveLogBox").Text;
                if(!exportLog.Contains("导出核验：Passed"))throw new Exception("Export verification did not pass: "+exportLog);
                if(!exportLog.Contains("流程") || exportLog.Contains("公差框校准") || exportLog.Contains("LINEWEIGHTS_OK") || exportLog.Contains("完整日志"))
                    throw new Exception("Export result was not simplified: "+exportLog);
                var progressWindow=ToolPaneView.LastExportProgressWindow;
                if(progressWindow==null)throw new Exception("Export progress window was not created");
                var openFile=progressWindow.FindName("OpenFileButton") as Button;
                var openFolder=progressWindow.FindName("OpenFolderButton") as Button;
                if(openFile==null||!openFile.IsEnabled||openFolder==null||!openFolder.IsEnabled)
                    throw new Exception("Export result buttons were not enabled");
                var alertBar=Get<Border>(view,"AlertBar");
                if(alertBar==null||alertBar.Visibility!=Visibility.Collapsed)
                    throw new Exception("Alert bar should be hidden when export verification passed: "+
                        (alertBar==null?"missing":(Get<TextBlock>(view,"AlertText").Text)));
                Console.WriteLine("Export menu: async + UI responsive ("+pumpTicks+" dispatcher ticks) + verification passed + alert hidden + result actions ready");
                Console.WriteLine("---EXPORT RESULT---");
                Console.WriteLine(exportLog);
                progressWindow.Close();
            }
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
