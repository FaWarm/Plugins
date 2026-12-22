using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

/// <summary>只读诊断：dump DWG 标注样式颜色、标注实体引用样式、以及 DIMENSION 关联 anonymous block 内文字颜色（纯反射）。</summary>
internal static class DimColorDiag
{
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: DimColorDiag <dwg>"); return 2; }
        string path = Path.GetFullPath(args[0]);
        CadDocument doc;
        using (DwgReader reader = new DwgReader(path)) doc = reader.Read();

        Console.WriteLine("FILE=" + path);
        Console.WriteLine("=== DIMSTYLES (textColor) ===");
        foreach (DimensionStyle s in doc.DimensionStyles)
            Console.WriteLine("STYLE name=" + s.Name + " textColor=" + s.TextColor.Index +
                " dimLineColor=" + s.DimensionLineColor.Index + " extLineColor=" + s.ExtensionLineColor.Index +
                " textStyle=" + (s.Style == null ? "?" : s.Style.Name) +
                " textHeight=" + s.TextHeight.ToString("0.###", Inv) +
                " dsep=" + ((int)s.DecimalSeparator) +
                " dec=" + s.DecimalPlaces + " zin=" + ((int)s.ZeroHandling) +
                " lfac=" + s.LinearScaleFactor.ToString("0.###", Inv) +
                " textInsideH=" + (s.TextInsideHorizontal ? 1 : 0) +
                " textOutsideH=" + (s.TextOutsideHorizontal ? 1 : 0));

        Console.WriteLine("=== DIMENSION ENTITIES ===");
        int n = 0, withBlock = 0;
        foreach (Entity e in doc.Entities)
        {
            Dimension dim = e as Dimension;
            if (dim == null) continue;
            n++;
            string styleName = dim.Style == null ? "?" : dim.Style.Name;
            string ln = dim.Layer == null ? "" : dim.Layer.Name;

            object block = null;
            string blockName = "?";
            PropertyInfo bp = FindProp(dim, "Block");
            if (bp != null)
            {
                try { block = bp.GetValue(dim, null); } catch { }
                if (block != null)
                {
                    PropertyInfo np = FindProp(block, "Name");
                    if (np != null) blockName = Convert.ToString(np.GetValue(block, null), Inv);
                }
            }
            if (block != null)
            {
                withBlock++;
                int txt = 0, txtYellow = 0, txtBylayer = 0;
                IEnumerable ents = GetEntities(block);
                if (ents != null)
                {
                    foreach (object be in ents)
                    {
                        if (!(be is TextEntity) && !(be is MText)) continue;
                        txt++;
                        PropertyInfo cp = FindProp(be, "Color");
                        if (cp == null) continue;
                        object col = cp.GetValue(be, null);
                        if (col == null) continue;
                        PropertyInfo ip = FindProp(col, "Index");
                        int idx = ip == null ? -1 : Convert.ToInt32(ip.GetValue(col, null), Inv);
                        if (idx == 2) txtYellow++;
                        if (idx == 256) txtBylayer++;
                        if (n <= 3)
                        {
                            PropertyInfo lp = FindProp(be, "Layer");
                            object lay = lp == null ? null : lp.GetValue(be, null);
                            string layName = "?";
                            if (lay != null)
                            {
                                PropertyInfo lnp = FindProp(lay, "Name");
                                if (lnp != null) layName = Convert.ToString(lnp.GetValue(lay, null), Inv);
                            }
                            Console.WriteLine("    TEXT type=" + be.GetType().Name + " color=" + idx + " layer=" + layName);
                        }
                    }
                }
                if (n <= 8)
                    Console.WriteLine("DIM#" + n + " type=" + dim.GetType().Name + " style=" + styleName +
                        " layer=" + ln + " entityColor=" + dim.Color.Index +
                        " block=" + blockName + " blockText=" + txt + " yellow=" + txtYellow + " bylayer=" + txtBylayer);
            }
            else if (n <= 8)
                Console.WriteLine("DIM#" + n + " type=" + dim.GetType().Name + " style=" + styleName +
                    " layer=" + ln + " entityColor=" + dim.Color.Index + " NO_BLOCK");
            if (n >= 300) break;
        }
        Console.WriteLine("DIM_TOTAL=" + n + " WITH_BLOCK=" + withBlock);
        return 0;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static PropertyInfo FindProp(object o, string name)
    {
        if (o == null) return null;
        return o.GetType().GetProperty(name);
    }
    private static IEnumerable GetEntities(object block)
    {
        PropertyInfo p = FindProp(block, "Entities");
        if (p == null) return null;
        return p.GetValue(block, null) as IEnumerable;
    }
}
