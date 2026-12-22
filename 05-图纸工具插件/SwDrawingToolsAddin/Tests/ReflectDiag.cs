using System;
using System.Linq;
using System.Reflection;

internal static class ReflectDiag
{
    private static void Main(string[] args)
    {
        Type t = typeof(ACadSharp.CadDocument).Assembly.GetType(args.Length > 0 ? args[0] : "ACadSharp.Tables.DimensionStyle");
        if (t == null) { Console.WriteLine("type not found"); return; }
        foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            Console.WriteLine("CTOR " + c);
        foreach (Type i in t.GetInterfaces())
            Console.WriteLine("INTERFACE " + i.FullName);
        foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance).OrderBy(m => m.Name))
        {
            if (m.Name.IndexOf("Clone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("Copy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                m.Name.IndexOf("Duplicate", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine("METHOD " + m);
        }
        foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name))
        {
            string rw = (p.CanRead ? "R" : "") + (p.CanWrite ? "W" : "");
            Console.WriteLine(p.PropertyType.Name + " " + p.Name + " " + rw);
        }
    }
}
