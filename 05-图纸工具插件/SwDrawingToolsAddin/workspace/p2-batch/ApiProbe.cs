using System;
using System.Reflection;

internal static class ApiProbe
{
    private static int Main()
    {
        Assembly asm = Assembly.LoadFrom(@"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\api\redist\SolidWorks.Interop.sldworks.dll");
        Type t = asm.GetType("SolidWorks.Interop.sldworks.ISldWorks");
        foreach (MethodInfo m in t.GetMethods())
        {
            string n = m.Name;
            if (n.IndexOf("Document", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Doc", StringComparison.OrdinalIgnoreCase) >= 0)
                Console.WriteLine(n + "(" + m.GetParameters().Length + ")");
        }
        return 0;
    }
}
