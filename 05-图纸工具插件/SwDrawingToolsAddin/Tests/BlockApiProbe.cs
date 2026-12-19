using System;
using System.IO;
using System.Reflection;
using ACadSharp;
using ACadSharp.IO;

internal static class BlockApiProbe
{
    private static int Main(string[] args)
    {
        Console.WriteLine("=== CadDocument properties ===");
        foreach (PropertyInfo p in typeof(CadDocument).GetProperties())
        {
            string t = p.PropertyType.FullName;
            if (t.IndexOf("Block", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Collection", StringComparison.OrdinalIgnoreCase) >= 0 ||
                p.Name.IndexOf("Block", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine(p.Name + " : " + t);
        }
        Console.WriteLine("=== BlockRecord members ===");
        foreach (PropertyInfo p in typeof(ACadSharp.Tables.BlockRecord).GetProperties())
            Console.WriteLine("  " + p.Name + " : " + p.PropertyType.Name);
        Console.WriteLine("=== BlockRecordsTable implements ===");
        Console.WriteLine("  " + typeof(ACadSharp.Tables.Collections.BlockRecordsTable).BaseType);
        foreach (Type i in typeof(ACadSharp.Tables.Collections.BlockRecordsTable).GetInterfaces())
            Console.WriteLine("  iface " + i.Name);
        Console.WriteLine("=== ACadSharp types containing Block ===");
        Assembly a = typeof(CadDocument).Assembly;
        foreach (Type t in a.GetTypes())
        {
            if (t.Name.IndexOf("Block", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (t.IsPublic || t.IsNestedPublic))
                Console.WriteLine(t.FullName);
        }
        return 0;
    }
}
