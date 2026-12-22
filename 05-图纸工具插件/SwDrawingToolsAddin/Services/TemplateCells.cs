using System;
using System.Collections.Generic;
using System.Linq;

namespace SwDrawingToolsAddin
{
    internal static class TemplateCells
    {
        private const double Snap = .05;
        private const double Gap = .5;
        private const double GapPrecision = 1e-6; // Floating-point noise in sheet millimetres.

        private sealed class Edge
        {
            public double[] A, B;
            public double Dx, Dy, Length;
            public readonly List<double> Cuts = new List<double> {0,1};
            public Edge(double[] a,double[] b)
            {
                A=a; B=b; Dx=b[0]-a[0]; Dy=b[1]-a[1];
                Length=Math.Sqrt(Dx*Dx+Dy*Dy);
            }
            public double[] At(double t) { return new[] { A[0]+Dx*t,A[1]+Dy*t }; }
        }

        private static double Cross(double ax,double ay,double bx,double by)
        { return ax*by-ay*bx; }

        internal static void Find(List<double[]> strokes, RegionRect paper, RegionReport report)
        {
            var edges=strokes.Select(s=>new Edge(new[] {s[0],s[1]},new[] {s[2],s[3]}))
                .Where(e=>e.Length>Snap).ToList();
            for(int i=0;i<edges.Count;i++)
            for(int j=i+1;j<edges.Count;j++) Join(edges[i],edges[j]);

            var vertices=new List<double[]>();
            var neighbors=new List<HashSet<int>>();
            foreach(var edge in edges)
            {
                int previous=-1;
                foreach(double t in edge.Cuts.OrderBy(t=>t))
                {
                    var point=edge.At(t);
                    int node=vertices.FindIndex(p=>Distance(p,point)<=Snap);
                    if(node<0)
                    {
                        node=vertices.Count;
                        vertices.Add(point);
                        neighbors.Add(new HashSet<int>());
                    }
                    if(previous>=0 && previous!=node)
                    { neighbors[previous].Add(node); neighbors[node].Add(previous); }
                    previous=node;
                }
            }

            var angles=neighbors.Select((list,i)=>list.OrderBy(j=>Math.Atan2(
                vertices[j][1]-vertices[i][1],vertices[j][0]-vertices[i][0])).ToList()).ToList();
            var visited=new HashSet<long>();
            var owners=new Dictionary<long,int>();
            var cells=new List<double[][]>();
            for(int i=0;i<vertices.Count;i++)
            foreach(int j in angles[i])
            {
                if(visited.Contains(Key(i,j)))continue;
                var path=new List<int>();
                int a=i,b=j;
                while(visited.Add(Key(a,b)))
                {
                    path.Add(a);
                    var options=angles[b];
                    int next=options[(options.IndexOf(a)+options.Count-1)%options.Count];
                    a=b; b=next;
                }
                if(a!=i || b!=j || path.Count<3 || path.Distinct().Count()!=path.Count)continue;
                var polygon=path.Select(k=>vertices[k]).ToArray();
                double area=Area(polygon);
                if(area<1 || area>paper.Area/2 || polygon.Any(p=>p[0]<paper.Left-Snap ||
                    p[1]<paper.Bottom-Snap || p[0]>paper.Right+Snap || p[1]>paper.Top+Snap))continue;
                for(int k=0;k<path.Count;k++) owners.Add(Key(path[k],path[(k+1)%path.Count]),cells.Count);
                cells.Add(polygon);
            }

            var links=cells.Select(c=>new List<Tuple<int,double,double>>()).ToList();
            foreach(var pair in owners)
            {
                int a=(int)(pair.Key>>32), b=(int)pair.Key;
                int other;
                if(!owners.TryGetValue(Key(b,a),out other))continue;
                double dx=vertices[b][0]-vertices[a][0], dy=vertices[b][1]-vertices[a][1];
                double length=Math.Sqrt(dx*dx+dy*dy);
                if(length>.5) links[pair.Value].Add(Tuple.Create(other,dx/length,dy/length));
            }

            var seen=new HashSet<int>();
            for(int i=0;i<cells.Count;i++)
            {
                if(!seen.Add(i))continue;
                var group=new List<int>{i};
                var directions=new List<Tuple<int,double,double>>();
                for(int j=0;j<group.Count;j++)
                foreach(var link in links[group[j]])
                {
                    directions.Add(link);
                    if(seen.Add(link.Item1)) group.Add(link.Item1);
                }
                // Independent divider directions reject plain outlines and broken frame bands.
                if(group.Count<3 || !directions.Any(d=>directions.Any(e=>
                    Math.Abs(Cross(d.Item2,d.Item3,e.Item2,e.Item3))>.2)))continue;
                foreach(int cell in group)report.TemplateCellPolygons.Add(cells[cell]);
                report.TableNotes.Add("图框表格：" + group.Count + " 格");
            }
        }

        private static long Key(int a,int b) { return ((long)a<<32)|(uint)b; }
        private static double Distance(double[] a,double[] b)
        { return Math.Sqrt((a[0]-b[0])*(a[0]-b[0])+(a[1]-b[1])*(a[1]-b[1])); }

        private static double Area(double[][] polygon)
        {
            double twice=0;
            for(int i=0;i<polygon.Length;i++)
            {
                var a=polygon[i]; var b=polygon[(i+1)%polygon.Length];
                twice+=Cross(a[0],a[1],b[0],b[1]);
            }
            return twice/2;
        }

        private static void Join(Edge a,Edge b)
        {
            double x=b.A[0]-a.A[0], y=b.A[1]-a.A[1];
            double det=Cross(a.Dx,a.Dy,b.Dx,b.Dy);
            if(Math.Abs(det)/(a.Length*b.Length)<.0001)
            {
                if(Math.Abs(Cross(x,y,a.Dx,a.Dy))/a.Length>Snap ||
                   Math.Abs(Cross(b.B[0]-a.A[0],b.B[1]-a.A[1],a.Dx,a.Dy))/a.Length>Snap)return;
                CutAt(a,b.A); CutAt(a,b.B); CutAt(b,a.A); CutAt(b,a.B);
                return;
            }
            double t=Cross(x,y,b.Dx,b.Dy)/det, u=Cross(x,y,a.Dx,a.Dy)/det;
            if(Overhang(a,t)+Overhang(b,u)>Gap+GapPrecision)return;
            a.Cuts.Add(t); b.Cuts.Add(u);
        }

        private static double Overhang(Edge e,double t)
        { return Math.Max(0,Math.Max(-t,t-1))*e.Length; }

        private static void CutAt(Edge e,double[] p)
        {
            double t=((p[0]-e.A[0])*e.Dx+(p[1]-e.A[1])*e.Dy)/(e.Length*e.Length);
            double[] nearest=e.At(Math.Max(0,Math.Min(1,t)));
            if(Distance(nearest,p)<=Gap+GapPrecision)e.Cuts.Add(t);
        }
    }
}
