using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

/// <summary>只读诊断：纯反射 dump 指定图层实体的几何/线宽/颜色，供内/外框关联方案决策。</summary>
internal static class FrameDiag
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: FrameDiag <dwg> [layer]"); return 2; }
        string path = Path.GetFullPath(args[0]);
        string layerFilter = args.Length > 1 ? args[1] : "图框层";
        CadDocument doc;
        using (DwgReader reader = new DwgReader(path)) doc = reader.Read();

        Console.WriteLine("FILE=" + path);
        // Header 比例变量（自检 F2 核验 DIMSCALE/LTSCALE 是否按图纸比例写入）。
        try
        {
            Console.WriteLine("HEADER DIMSCALE=" + doc.Header.DimensionScaleFactor.ToString("0.######", Inv) +
                " LTSCALE=" + doc.Header.LineTypeScale.ToString("0.######", Inv));
            Console.WriteLine("HEADER STYLES DIMSTYLE=" + (doc.Header.CurrentDimensionStyleName ?? "") +
                " TEXTSTYLE=" + (doc.Header.CurrentTextStyleName ?? "") +
                " DIMTXT=" + doc.Header.DimensionTextHeight.ToString("0.###", Inv) +
                " DIMTXSTY=" + (doc.Header.DimensionTextStyleName ?? "") +
                " DIMDSEP=" + ((int)doc.Header.DimensionDecimalSeparator).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception) { }
        Console.WriteLine("LAYERS=" + doc.Layers.Count + " ENTITIES=" + doc.Entities.Count);
        foreach (Layer l in doc.Layers)
            Console.WriteLine("LAYER name=" + l.Name + " lw=" + l.LineWeight + " color=" + l.Color.Index + " lt=" + (l.LineType == null ? "?" : l.LineType.Name));
        // 文字样式表：自检/回归核验按图层字体、大字体、宽度、倾斜是否生效。
        foreach (TextStyle st in doc.TextStyles)
            Console.WriteLine("TEXTSTYLE name=" + st.Name + " font=" + (st.Filename ?? "") +
                " bigfont=" + (st.BigFontFilename ?? "") +
                " width=" + st.Width.ToString("0.###", Inv) +
                " oblique=" + st.ObliqueAngle.ToString("0.###", Inv) +
                " height=" + st.Height.ToString("0.###", Inv));

        int n = 0;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (Entity e in doc.Entities)
        {
            string ln = e.Layer == null ? "" : (e.Layer.Name ?? "");
            if (!string.Equals(ln, layerFilter, StringComparison.OrdinalIgnoreCase)) continue;
            n++;
            Console.WriteLine("--- ENT#" + n + " type=" + e.GetType().Name + " lw=" + e.LineWeight + " color=" + e.Color.Index);
            // 文字实体额外输出所引用样式名（字体由 TEXTSTYLE 行解释），供自检核验按层字体。
            TextEntity teRef = e as TextEntity;
            MText mtRef = e as MText;
            if (teRef != null)
                Console.WriteLine("  STYLE_REF=" + (teRef.Style == null ? "?" : teRef.Style.Name));
            else if (mtRef != null)
                Console.WriteLine("  STYLE_REF=" + (mtRef.Style == null ? "?" : mtRef.Style.Name));
            DumpProps(e, ref minX, ref minY, ref maxX, ref maxY);
        }
        Console.WriteLine("FRAME_COUNT=" + n);
        if (n > 0) Console.WriteLine("FRAME_BBOX=" + minX.ToString("0.###", Inv) + "," + minY.ToString("0.###", Inv) + "," + maxX.ToString("0.###", Inv) + "," + maxY.ToString("0.###", Inv));
        return 0;
    }

    private static void DumpProps(Entity e, ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        foreach (PropertyInfo pi in e.GetType().GetProperties())
        {
            string name = pi.Name;
            if (name == "Layer" || name == "LineWeight" || name == "Color" || name == "LineType" ||
                name == "Handle" || name == "XData" || name == "ExtendedData" || name == "Transparency") continue;
            object val;
            try { val = pi.GetValue(e, null); } catch { continue; }
            if (val is IConvertible && !(val is bool))
            {
                Console.WriteLine("  " + name + "=" + Convert.ToString(val, Inv));
                continue;
            }
            // 点/坐标对象：展开 X/Y/Z
            if (val != null)
            {
                PropertyInfo px = val.GetType().GetProperty("X"), py = val.GetType().GetProperty("Y");
                if (px != null && py != null)
                {
                    double x = ToD(px.GetValue(val, null)), y = ToD(py.GetValue(val, null));
                    Console.WriteLine("  " + name + "=(" + x.ToString("0.###", Inv) + "," + y.ToString("0.###", Inv) + ")");
                    Acc(x, y, ref minX, ref minY, ref maxX, ref maxY);
                    continue;
                }
            }
            // 集合：逐项展开（顶点/点）
            IEnumerable en = val as IEnumerable;
            if (en != null && !(val is string))
            {
                var s = new List<string>();
                int idx = 0;
                foreach (object item in en)
                {
                    if (idx++ > 40) { s.Add("..."); break; }
                    if (item == null) { s.Add("null"); continue; }
                    // 顶点自身可能是 X/Y 或嵌套 Position
                    object pt = item;
                    PropertyInfo pp = item.GetType().GetProperty("Position");
                    if (pp != null) pt = pp.GetValue(item, null);
                    PropertyInfo ix = pt == null ? null : pt.GetType().GetProperty("X");
                    PropertyInfo iy = pt == null ? null : pt.GetType().GetProperty("Y");
                    if (ix != null && iy != null)
                    {
                        double x = ToD(ix.GetValue(pt, null)), y = ToD(iy.GetValue(pt, null));
                        s.Add(x.ToString("0.###", Inv) + "," + y.ToString("0.###", Inv));
                        Acc(x, y, ref minX, ref minY, ref maxX, ref maxY);
                    }
                    else s.Add(item.ToString());
                }
                Console.WriteLine("  " + name + "=[" + string.Join(";", s.ToArray()) + "]");
            }
        }
    }

    private static double ToD(object v)
    {
        try { return Convert.ToDouble(v, Inv); } catch { return 0; }
    }
    private static void Acc(double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        if (x < minX) minX = x; if (x > maxX) maxX = x;
        if (y < minY) minY = y; if (y > maxY) maxY = y;
    }
}
