using System;
using System.Reflection;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin.Smoke
{
    internal static class SwApiProbe
    {
        private static int Main()
        {
            Type t = typeof(ISldWorks);
            foreach (MethodInfo m in t.GetMethods())
                if (m.Name.IndexOf("Document", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.Name.IndexOf("Doc", StringComparison.OrdinalIgnoreCase) >= 0)
                    Console.WriteLine(m.Name + "(" + m.GetParameters().Length + ")");
            return 0;
        }
    }
}
