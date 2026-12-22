using System;
using System.IO;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SwDrawingToolsAddin;

class EvidenceProbe
{
    const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
    static void Write(TextWriter output, string view, string name, string kind, params double[] values)
    {
        output.WriteLine(string.Join("\t", new[] {view,name,kind}.Concat(
            values.Select(v => v.ToString("R",System.Globalization.CultureInfo.InvariantCulture)))));
    }

    [STAThread] static void Main(string[] args)
    {
        var sw=(ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        string path=Path.GetFullPath(args[0]);
        int e=0,w=0;
        var doc=sw.OpenDoc6(path,3,1,"",ref e,ref w);
        if(doc==null || doc.GetPathName()!=path) throw new IOException("Open failed " + e);
        try
        {
            if(args.Length==3) { if(args[2]=="symbols") Symbols(doc); else if(args[2]=="regression") Regression(sw,doc); else if(args[2]=="grids") GridFixture(sw,doc,true); else if(args[2]=="verify-grids") GridFixture(sw,doc,false); else if(args[2]=="sloped") SlopedFixture(sw,doc,true); else if(args[2]=="verify-sloped") SlopedFixture(sw,doc,false); else if(args[2]=="threshold") ThresholdFixture(sw,doc,true); else if(args[2]=="verify-threshold") ThresholdFixture(sw,doc,false); else Fixture(sw,doc); return; }
            var assembly=typeof(LayoutSpace).Assembly;
            var reader=assembly.GetType("SwDrawingToolsAddin.DrawingDimensionReader");
            var text=assembly.GetType("SwDrawingToolsAddin.TextGeometryReader");
            using(var o=new StreamWriter(args[1]))
            for(IView view=((IDrawingDoc)doc).IGetFirstView(); view!=null; view=view.GetNextView() as IView)
            {
                var dims=view.GetDisplayDimensions() as object[];
                if(dims==null || dims.Length==0)continue;
                var space=new LayoutSpace();
                typeof(DimLayoutService).GetMethod("ReadProjection",Flags).Invoke(null,new object[]{view,space});
                var lines=(IEnumerable)typeof(LayoutSpace).GetField("lines",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(space);
                foreach(var line in lines)
                {
                    var t=line.GetType();
                    double x=(double)t.GetField("X").GetValue(line),y=(double)t.GetField("Y").GetValue(line);
                    Write(o,view.Name,"","P",x,y,x+(double)t.GetField("Dx").GetValue(line),y+(double)t.GetField("Dy").GetValue(line));
                }
                var outline=reader.GetMethod("OutlineMm",Flags).Invoke(null,new object[]{view}) as double[];
                var items=(IEnumerable)reader.GetMethod("Read",Flags).Invoke(null,new object[]{dims,view.Name,3.5,false});
                foreach(DimItem item in items)
                {
                    if(item.Annotation.Visible!=1)continue;
                    string side=CheckRules.Side(item,outline);
                    var g=(TextGeometry)text.GetMethod("Read",Flags).Invoke(null,new object[]{item.DisplayDimension,item,3.5,side});
                    foreach(var r in g.Texts)Write(o,view.Name,item.Name,"T",r.CenterX,r.CenterY,r.Angle,r.Width,r.Height,r.Exact?1:0);
                    foreach(Segment2D line in (IEnumerable)text.GetMethod("PrimaryLines",Flags).Invoke(null,new object[]{g,item}))
                        Write(o,view.Name,item.Name,"L",line.X1,line.Y1,line.X2,line.Y2);
                    foreach(var arc in g.Arcs)
                        foreach(var line in arc.Segments(64))Write(o,view.Name,item.Name,"A",line.X1,line.Y1,line.X2,line.Y2);
                }
            }
        }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); System.Environment.ExitCode=1; }
        finally { sw.CloseDoc(path); }
    }

    static void ThresholdFixture(ISldWorks sw, ModelDoc2 doc,bool create)
    {
        var drawing=(IDrawingDoc)doc;
        if(create)
        {
            var sketch=doc.SketchManager;
            drawing.EditTemplate();
            sketch.InsertSketch(true);
            bool previous=sketch.AddToDB;
            sketch.AddToDB=true;
            try
            {
                Action<double,double,double,double> line=(x,y,u,v) =>
                {
                    if(sketch.CreateLine(x/1000,y/1000,0,u/1000,v/1000,0)==null)
                        throw new Exception("Cannot create threshold fixture line");
                };
                Action<double,double,double,double> gapLine=(x,y,u,gap) =>
                {
                    double center=(x+u)/2;
                    line(x,y,center-gap/2,y);
                    line(center+gap/2,y,u,y);
                };
                Action<double,double,double,double> grid=(x,shear,topGap,bottomGap) =>
                {
                    gapLine(x+shear,530,x+40+shear,topGap);
                    line(x+40+shear,530,x+80+shear,530);
                    gapLine(x,500,x+40,bottomGap);
                    line(x+40,500,x+80,500);
                    line(x,500,x+shear,530);
                    line(x+80,500,x+80+shear,530);
                    line(x+shear/2,515,x+80+shear/2,515);
                    line(x+40,500,x+40+shear,530);
                };
                grid(100,0,.49,.25);
                grid(275,0,.50,.25);
                grid(450,0,.51,.25);
                grid(625,18,.49,.50);
                grid(800,18,.51,.49);

                // Axial separation is under the limit, but the endpoint distance is over it.
                line(975,500,1055,500); line(975,500,975,530); line(1055,500,1055,530);
                line(975,515,1055,515); line(1015,500,1015,530);
                line(975,530,995,530); line(995.499,530.04,1015,530.04);
                line(1015,530,1055,530);

                // An open rectangle and detached parallel fragments with small gaps.
                gapLine(100,410,180,.49);
                line(100,410,100,440);
                line(100,440,180,440);
                line(180,440,180,410);
                gapLine(275,410,355,.49);
                gapLine(275,425,355,.50);
                gapLine(275,440,355,.51);
            }
            finally { sketch.AddToDB=previous; }
            sketch.InsertSketch(true);
            drawing.EditSheet();
            int e=0,w=0;
            if(!doc.Save3(1,ref e,ref w))throw new IOException("Save failed "+e);
        }
        var service=new DimLayoutService(sw);
        var layout=service.Analyze(new LayoutOptions {AvoidTables=true},
            new[] {drawing.IGetFirstView().IGetNextView()});
        var space=new LayoutSpace();
        space.AvoidZones.AddRange(layout.AvoidZones.Where(z=>z.Kind=="表区"));
        var cases=new[] {new[] {100.0,0.0,4.0},new[] {275.0,0.0,4.0},
            new[] {450.0,0.0,3.0},new[] {625.0,18.0,4.0},new[] {800.0,18.0,3.0},new[] {975.0,0.0,3.0}};
        var failures=new System.Collections.Generic.List<string>();
        foreach(var item in cases)
        {
            double x=item[0],shear=item[1];
            int expected=(int)item[2];
            var cells=space.AvoidZones.Where(z=>z.Rect[0]>=x-.05 && z.Rect[2]<=x+80+shear+.05 &&
                z.Rect[1]>=499.95 && z.Rect[3]<=530.05).ToList();
            double area=cells.Sum(z=>PolygonArea(z.Polygon));
            bool topLeft=space.Obstacle(x+20+shear*.75,522.5,.1,.1)!=null;
            bool bottomLeft=space.Obstacle(x+20+shear*.25,507.5,.1,.1)!=null;
            Console.WriteLine("x={0}, count={1}/{2}, area={3:F3}, top left={4}, bottom left={5}",
                x,cells.Count,expected,area,topLeft,bottomLeft);
            if(cells.Count!=expected || Math.Abs(area-600*expected)>.1 || topLeft!=(expected==4) || !bottomLeft)
                failures.Add("boundary/avoidance x="+x);
        }
        foreach(double x in new[]{100.0,275.0})
            if(space.AvoidZones.Any(z=>AvoidanceRules.Hits(z.Rect,new[]{x,409.0,x+80,441.0},0)))
                failures.Add("false table x="+x);
        if(space.Obstacle(626,522,.1,.1)!=null) failures.Add("false avoidance outside sloped edge");
        var held=new DimItem {Text="100",OldX=660,OldY=520,WidthM=8,Locked=true};
        var moving=new DimItem {Text="100",OldX=660,OldY=520,WidthM=8};
        DimLayoutEngine.Plan(new System.Collections.Generic.List<DimItem> {held,moving},
            new[] {600.0,450.0,745.0,510.0},new LayoutOptions {MaxMoveMm=35},space);
        if(!moving.Moved || moving.NewY<=530 || space.Obstacle(moving.NewX,moving.NewY,4,1.75)!=null)
            failures.Add("planner failed: "+moving.Reason);
        if(failures.Count>0)throw new Exception(string.Join("; ",failures));
        Console.WriteLine("PASS threshold, polygons, frame and isolated breaks, planner Y="+moving.NewY);
    }

    static double PolygonArea(double[][] polygon)
    {
        if(polygon==null)return 0;
        double sum=0;
        for(int i=0;i<polygon.Length;i++)
        {
            var a=polygon[i]; var b=polygon[(i+1)%polygon.Length];
            sum+=a[0]*b[1]-a[1]*b[0];
        }
        return Math.Abs(sum)/2;
    }

    static void SlopedFixture(ISldWorks sw, ModelDoc2 doc,bool create)
    {
        var drawing=(IDrawingDoc)doc;
        if(create)
        {
        var sketch=doc.SketchManager;
        drawing.EditTemplate();
        sketch.InsertSketch(true);
        bool previous=sketch.AddToDB;
        sketch.AddToDB=true;
        try
        {
            Action<double,double,double,double> line=(x,y,u,v) =>
            {
                if(sketch.CreateLine(x/1000,y/1000,0,u/1000,v/1000,0)==null)
                    throw new Exception("Cannot add sample line");
            };
            // Sheared grid with a 0.3 mm interruption and a short T-junction.
            line(100,250,180,250);
            line(180,250,200,280);
            line(200,280,160.15,280); line(159.85,280,120,280);
            line(120,280,100,250);
            line(110,265,190,265);
            line(140,250.25,160,280);
            // Interrupted frame without cells, plus isolated broken strokes.
            line(300,250,339.85,250); line(340.15,250,380,250);
            line(380,250,380,280); line(380,280,300,280); line(300,280,300,250);
            line(440,250,470,250); line(470.3,250,500,250);
            line(440,265,470,265); line(470.3,265,500,265);
            // Larger opening left in a miniature grid.
            line(530,250,560,250); line(565,250,590,250);
            line(590,250,590,280); line(590,280,530,280); line(530,280,530,250);
            line(530,265,590,265); line(560,250,560,280);
        }
        finally { sketch.AddToDB=previous; }
        sketch.InsertSketch(true);
        drawing.EditSheet();
        int e=0,w=0;
        if(!doc.Save3(1,ref e,ref w))throw new IOException("Save failed "+e);
        }
        var service=new DimLayoutService(sw);
        var layout=service.Analyze(new LayoutOptions {AvoidTables=true},
            new[] {drawing.IGetFirstView().IGetNextView()});
        var space=new LayoutSpace();
        space.AvoidZones.AddRange(layout.AvoidZones.Where(z=>z.Kind=="表区"));
        var sample=space.AvoidZones.Where(z=>z.Rect[0]>=99 && z.Rect[2]<=201 &&
            z.Rect[1]>=249 && z.Rect[3]<=281).ToList();
        if(sample.Count!=4 || sample.Any(z=>z.Polygon==null))
            throw new Exception("Expected four reconstructed sloped cells, found "+sample.Count);
        double area=0;
        foreach(var zone in sample)
        {
            var p=zone.Polygon;
            for(int j=0;j<p.Length;j++)
            {
                var a=p[j]; var b=p[(j+1)%p.Length];
                area+=(a[0]*b[1]-a[1]*b[0])/2;
            }
            Console.WriteLine("CELL " + string.Join(" ",p.Select(q=>string.Join(",",q.Select(x=>x.ToString("F3"))))));
        }
        if(Math.Abs(area-2400)>1) throw new Exception("Incorrect reconstructed area "+area);
        Console.WriteLine("PASS area " + area.ToString("F3"));
        foreach(var pt in new[] {new[] {125.0,258.0},new[] {165.0,258.0},
            new[] {135.0,273.0},new[] {180.0,273.0},new[] {545.0,256.0}})
            if(space.Obstacle(pt[0],pt[1],.1,.1)==null)throw new Exception("Cell not avoided");
        foreach(var pt in new[] {new[] {102.0,263.0},new[] {197.0,268.0},
            new[] {340.0,265.0},new[] {470.0,258.0},new[] {575.0,256.0},new[] {550.0,550.0}})
            if(space.Obstacle(pt[0],pt[1],.1,.1)!=null)
                throw new Exception("False avoidance at " + string.Join(",",pt));
        var fixedDim=new DimItem {Text="100",OldX=135,OldY=258,WidthM=8,Locked=true};
        var moving=new DimItem {Text="100",OldX=135,OldY=258,WidthM=8};
        DimLayoutEngine.Plan(new System.Collections.Generic.List<DimItem> {fixedDim,moving},
            new[] {80.0,180.0,200.0,245.0}, new LayoutOptions {MaxMoveMm=40},space);
        if(!moving.Moved || space.Obstacle(moving.NewX,moving.NewY,4,1.75)!=null)
            throw new Exception("Planner did not clear table: " + moving.Reason);
        Console.WriteLine("PASS sloped polygons, gap, frame controls and planner Y="+moving.NewY);
    }

    static void GridFixture(ISldWorks sw, ModelDoc2 doc, bool create)
    {
        var drawing=(IDrawingDoc)doc;
        if (create) CreateGridFixture(doc,drawing);

        var region=new DrawingRegionService(sw).Scan(new RegionOptions());
        foreach(var message in region.TableNotes)Console.WriteLine(message);
        var service=new DimLayoutService(sw);
        var report=service.Analyze(new LayoutOptions { AvoidTables=true },
            new[] {drawing.IGetFirstView().IGetNextView()});
        var space=new LayoutSpace();
        space.AvoidZones.AddRange(report.AvoidZones.Where(z=>z.Kind=="表区"));
        var expected=new[] {
            new[] {100.0,250.0,130.0,263.0}, new[] {130.0,250.0,170.0,263.0}, new[] {100.0,263.0,170.0,280.0},
            new[] {250.0,250.0,280.0,262.0}, new[] {280.0,250.0,335.0,262.0}, new[] {250.0,262.0,280.0,283.0}
        };
        foreach(var bounds in expected)
        {
            if(!space.AvoidZones.Any(z=>z.Rect.Zip(bounds,(x,y)=>Math.Abs(x-y)).Max()<.05))
                throw new Exception("Missing exact cell " + string.Join(",",bounds));
            if(space.Obstacle((bounds[0]+bounds[2])/2,(bounds[1]+bounds[3])/2,1,1)==null)
                throw new Exception("Cell admits a candidate");
            Console.WriteLine("PASS avoided cell " + string.Join(",",bounds));
        }
        foreach(var point in new[] { new[] {306.0,273.0}, new[] {485.0,267.0},
            new[] {605.0,265.0}, new[] {550.0,550.0} })
        {
            if(space.Obstacle(point[0],point[1],1,1)!=null)
                throw new Exception("Unexpected avoidance at " + string.Join(",",point));
            Console.WriteLine("PASS free " + string.Join(",",point));
        }
        var candidate=new DimItem { Name="mover", Text="100", TypeName="swLinearDimension",
            OldX=115, OldY=258, WidthM=8 };
        var fixedDim=new DimItem { Name="fixed", Text="100", TypeName="swLinearDimension",
            OldX=115, OldY=258, WidthM=8, Locked=true };
        DimLayoutEngine.Plan(new System.Collections.Generic.List<DimItem> {fixedDim,candidate},
            new[] {80.0,180.0,200.0,245.0}, new LayoutOptions {MaxMoveMm=40}, space);
        if(!candidate.Moved || candidate.NewY<=280 || space.Obstacle(candidate.NewX,candidate.NewY,4,1.75)!=null)
            throw new Exception("Planner failed to clear the merged table: "+candidate.NewY+" "+candidate.Reason);
        Console.WriteLine("PASS planner moved outside merged table: " + candidate.NewY);
        Console.WriteLine("PASS merged cells, irregular outline and frame controls");
    }

    static void CreateGridFixture(ModelDoc2 doc, IDrawingDoc drawing)
    {
        var sketch=doc.SketchManager;
        drawing.EditTemplate();
        sketch.InsertSketch(true);
        bool previous=sketch.AddToDB;
        sketch.AddToDB=true;
        try
        {
            Action<double,double,double,double> line=(x,y,u,v) =>
            {
                if (sketch.CreateLine(x/1000,y/1000,0,u/1000,v/1000,0)==null)
                    throw new Exception("Cannot create fixture edge");
            };
            Action<double,double,double,double> box=(x,y,u,v) =>
            {
                line(x,y,u,y); line(u,y,u,v); line(u,v,x,v); line(x,v,x,y);
            };
            // The middle column divider stops at the merged upper cell.
            box(100,250,170,280);
            line(100,263,170,263);
            line(130,250,130,263);
            // L-shaped three-cell table with unequal cell widths and heights.
            line(250,250,335,250); line(335,250,335,262);
            line(335,262,280,262); line(280,262,280,283);
            line(280,283,250,283); line(250,283,250,250);
            line(250,262,280,262); line(280,250,280,262);
            // Plain double frame and a ruled band.
            box(450,250,520,285);
            box(454,254,516,281);
            box(570,250,640,285);
            line(570,260,640,260); line(570,271,640,271);
        }
        finally { sketch.AddToDB=previous; }
        sketch.InsertSketch(true);
        drawing.EditSheet();
        int e=0,w=0;
        if(!doc.Save3(1,ref e,ref w))throw new IOException("Save failed "+e);

       }

    static void Regression(ISldWorks sw, ModelDoc2 doc)
    {
        var drawing=(IDrawingDoc)doc;
        IView first=drawing.IGetFirstView();
        var target=first.IGetNextView();
        var service=new DimLayoutService(sw);
        var report=service.Analyze(new LayoutOptions { AvoidTables=true, AvoidSymbols=true }, new[] {target});
        foreach(var zone in report.AvoidZones.Where(z => z.Kind=="表区"))
            Console.WriteLine("TABLE " + string.Join(",",zone.Rect.Select(x=>x.ToString("F3"))));
        Require(report.AvoidZones,"表区",103,266,"sketch table");
        Require(report.AvoidZones,"表区",330,350,"native titled table");
        Require(report.AvoidZones,"符号说明",190,221,"geometric tolerance frame");
        Require(report.AvoidZones,"符号说明",216,235,"first line of note");
        Require(report.AvoidZones,"符号说明",214.5,230.5,"second line of note");
        var disabled=service.Analyze(new LayoutOptions { AvoidTables=false, AvoidSymbols=false }, new[] {target});
        if(disabled.AvoidZones.Any(z=>z.Kind=="表区" || z.Kind=="符号说明"))
            throw new Exception("Disabled zones unexpectedly present");
        Console.WriteLine("PASS: layout entry point and both opt-out switches");
    }

    static void Require(System.Collections.Generic.IEnumerable<AvoidZone> zones,string kind,double x,double y,string label)
    {
        var box=new[] {x-.01,y-.01,x+.01,y+.01};
        var matching=zones.FirstOrDefault(z=>z.Kind==kind && AvoidanceRules.Hits(z.Rect,box,0));
        if(matching==null)throw new Exception("Missing "+label);
        Console.WriteLine("PASS "+label+" "+ matching.Source+" "+string.Join(",",matching.Rect.Select(p=>p.ToString("F3"))));
    }

    static void Symbols(ModelDoc2 doc)
    {
        var seen = new System.Collections.Generic.HashSet<int>();
        for (IView v=((IDrawingDoc)doc).IGetFirstView();v!=null;v=v.IGetNextView())
        foreach (var obj in v.GetAnnotations() as object[] ?? new object[0])
        {
            var ann=obj as IAnnotation;
            if (ann==null || ann.Visible!=1) continue;
            int kind=ann.GetType();
            if (kind!=5 && kind!=9 && kind!=11 && kind!=14) continue;
            if (!seen.Add(kind)) continue;
            var data=ann.IGetDisplayData();
            if (data==null) continue;
            var pos=(double[])ann.GetPosition();
            Console.WriteLine("{0} kind={1} {2} anchor=({3:F3},{4:F3}) texts={5} lines={6} arcs={7}",
                v.Name,kind,ann.GetName(),pos[0]*1000,pos[1]*1000,data.GetTextCount(),data.GetLineCount(),data.GetArcCount());
            for(int i=0;i<data.GetLineCount();i++)
            {
                var line=data.GetLineAtIndex3(i) as double[];
                if(line==null || line.Length<10)continue;
                Console.WriteLine("LINE {0:F3},{1:F3} to {2:F3},{3:F3}",line[4]*1000,line[5]*1000,line[7]*1000,line[8]*1000);
            }
        }
    }

    static void Fixture(ISldWorks sw, ModelDoc2 doc)
    {
        ITableAnnotation t=doc.Extension.InsertGeneralTableAnnotation(false,.1,.2,1,"",2,2);
        t.Title="TITLE TEST";
        t.TitleVisible=true;
        Console.WriteLine("Title visible={0} rows={1}, total={2}",t.TitleVisible,t.RowCount,t.TotalRowCount);
        Console.WriteLine("Row zero: " + t.get_Text(0,0));
        Console.WriteLine("Row heights mm: " + string.Join(",",Enumerable.Range(0,t.TotalRowCount).Select(i=>t.GetRowHeight(i)*1000)));
        var sketch=doc.SketchManager;
        ((IDrawingDoc)doc).EditTemplate();
        sketch.InsertSketch(true);
        foreach(double y in new[]{.25,.26,.27}) sketch.CreateLine(.1,y,0,.17,y,0);
        foreach(double x in new[]{.1,.135,.17}) sketch.CreateLine(x,.25,0,x,.27,0);
        sketch.InsertSketch(true);
        ((IDrawingDoc)doc).EditSheet();
        var note=(INote)doc.InsertNote("BOUNDARY TEST\nSECOND LINE");
        var annotation=note.IGetAnnotation();
        annotation.SetPosition(.2,.24,0);
        var data=annotation.IGetDisplayData();
        Console.WriteLine("Note text blocks={0}; display lines={1}",data.GetTextCount(),data.GetLineCount());
        for(int i=0;i<data.GetTextCount();i++)
        {
            var pos=(double[])data.GetTextPositionAtIndex(i);
            Console.WriteLine("Note line {0}: x={1:F3} y={2:F3} width={3:F3} height={4:F3} mm",
                i,pos[0]*1000,pos[1]*1000,data.GetTextInBoxWidthAtIndex(i)*1000,data.GetTextHeightAtIndex(i)*1000);
        }
        int e=0,w=0;
        if(!doc.Save3(1,ref e,ref w))throw new IOException("Save failed "+e);
        var report=new DrawingRegionService(sw).Scan(new RegionOptions());
        Console.WriteLine("Detected table zones="+report.TableZones.Count);
        foreach(var message in report.TableNotes)Console.WriteLine(message);
    }
}








