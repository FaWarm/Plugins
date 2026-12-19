using System;
using System.IO;
using System.Reflection;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

internal static class CadApiProbe
{
    private static int Main(string[] args)
    {
        Console.WriteLine("=== MText ALL members ===");
        foreach (PropertyInfo p in typeof(MText).GetProperties())
            Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== CadObject ExtendedData/XData ===");
        foreach (PropertyInfo p in typeof(ACadSharp.CadObject).GetProperties())
            if (p.Name.IndexOf("Data", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("XData", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== TextEntity ALL members ===");
        foreach (PropertyInfo p in typeof(TextEntity).GetProperties())
            Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== ExtendedDataDictionary methods ===");
        Type edType = typeof(Entity).GetProperty("ExtendedData").PropertyType;
        Console.WriteLine("  TYPE=" + edType.FullName);
        foreach (MethodInfo m in edType.GetMethods())
            if (m.Name.IndexOf("Remove", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("Clear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("Contains", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("TryGet", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + m.Name + "(" + string.Join(",", Array.ConvertAll(m.GetParameters(), p => p.ParameterType.Name)) + ")");
        Console.WriteLine("=== Entity LineType/XData/Color ===");
        foreach (PropertyInfo p in typeof(Entity).GetProperties())
            if (p.Name.IndexOf("LineType", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("XData", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("Color", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("Bounding", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("Extent", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== TextStyle ALL ===");
        foreach (PropertyInfo p in typeof(TextStyle).GetProperties())
            Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== TextStyle Filename/XData ===");
        foreach (PropertyInfo p in typeof(TextStyle).GetProperties())
            if (p.Name.IndexOf("Filename", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("XData", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("Extended", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("BigFont", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== LineTypes table ByLayer entry ===");
        CadDocument doc = new CadDocument();
        foreach (var lt in doc.LineTypes)
            Console.WriteLine("  " + lt.Name);
        Console.WriteLine("=== Entity bbox methods ===");
        foreach (MethodInfo m in typeof(Entity).GetMethods())
            if (m.Name.IndexOf("Bound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("Extent", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Console.WriteLine("  " + m.Name + " -> " + m.ReturnType.FullName);
                foreach (PropertyInfo p in m.ReturnType.GetProperties())
                    Console.WriteLine("      " + p.Name + " : " + p.PropertyType.Name);
            }
        Console.WriteLine("=== CadDocument Header ===");
        PropertyInfo hp = typeof(CadDocument).GetProperty("Header");
        Console.WriteLine("  Header type=" + (hp == null ? "NONE" : hp.PropertyType.FullName));
        if (hp != null)
        {
            object hdr = hp.GetValue(new CadDocument(), null);
            Console.WriteLine("  Runtime type=" + (hdr == null ? "null" : hdr.GetType().FullName));
            if (hdr != null)
            {
                foreach (PropertyInfo p in hdr.GetType().GetProperties())
                    if (p.Name.IndexOf("Dim", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.Name.IndexOf("Scale", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.Name.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.Name.IndexOf("Units", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.Name.IndexOf("Measurement", StringComparison.OrdinalIgnoreCase) >= 0)
                        Console.WriteLine("    " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
            }
        }
        Console.WriteLine("=== Line/Circle/Arc/Solid geometry ===");
        foreach (Type t in new Type[] { typeof(Line), typeof(Circle), typeof(Arc), typeof(Solid) })
        {
            Console.WriteLine("  [" + t.Name + "]");
            foreach (PropertyInfo p in t.GetProperties())
                if (p.Name.IndexOf("Start", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("End", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("Center", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("Radius", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("Angle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("Vertex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Name.IndexOf("Vtx", StringComparison.OrdinalIgnoreCase) >= 0)
                    Console.WriteLine("    " + p.Name + " : " + p.PropertyType.Name);
        }
        Console.WriteLine("=== Tolerance ALL ===");
        foreach (PropertyInfo p in typeof(Tolerance).GetProperties())
            Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name + " set=" + p.CanWrite);
        Console.WriteLine("=== BlockRecordsTable add methods ===");
        foreach (MethodInfo m in typeof(ACadSharp.Tables.Collections.BlockRecordsTable).GetMethods())
            if (m.Name.IndexOf("Add", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("  " + m.Name + "(" + string.Join(",", Array.ConvertAll(m.GetParameters(), p => p.ParameterType.Name)) + ")");
        return 0;
    }
}
