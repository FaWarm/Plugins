using System;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    public static class LayoutProbe
    {
        public static int Main(string[] args)
        {
            Console.WriteLine("swDimensionType_e:");
            foreach (string name in Enum.GetNames(typeof(swDimensionType_e)))
            {
                int value = (int)Enum.Parse(typeof(swDimensionType_e), name);
                Console.WriteLine(value.ToString().PadLeft(3) + " " + name);
            }
            Console.WriteLine("swDimensionTextParts_e:");
            foreach (string name in Enum.GetNames(typeof(swDimensionTextParts_e)))
            {
                int value = (int)Enum.Parse(typeof(swDimensionTextParts_e), name);
                Console.WriteLine(value.ToString().PadLeft(3) + " " + name);
            }

            if (args.Length < 1)
                return 0;

            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application")) as ISldWorks;
                if (sw == null)
                    throw new InvalidOperationException("Cannot attach to running SOLIDWORKS.");
                int errors = 0;
                int warnings = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (doc == null)
                    throw new InvalidOperationException("OpenDoc6 failed.");

                DrawingDoc drawing = doc as DrawingDoc;
                IView view = drawing.GetFirstView() as IView;
                int viewIndex = 0;
                while (view != null && viewIndex < 30)
                {
                    string viewName = "";
                    try { viewName = view.Name; }
                    catch (Exception) { }
                    object outlineObj = view.GetOutline();
                    Console.WriteLine("VIEW " + viewIndex + " " + viewName + " outlineType=" +
                        (outlineObj == null ? "null" : outlineObj.GetType().FullName));
                    DumpDoubles("  outline", outlineObj);
                    object dimsObj = view.GetDisplayDimensions();
                    object[] dims = dimsObj as object[];
                    Console.WriteLine("  dims=" + (dims == null ? 0 : dims.Length));
                    if (dims != null)
                    {
                        for (int i = 0; i < dims.Length; i++)
                        {
                            IDisplayDimension dd = dims[i] as IDisplayDimension;
                            if (dd == null)
                            {
                                Console.WriteLine("  [" + i + "] not IDisplayDimension");
                                continue;
                            }
                            int type = 0;
                            try { type = dd.Type2; }
                            catch (Exception) { }
                            IAnnotation ann = dd.GetAnnotation() as IAnnotation;
                            Console.WriteLine("  [" + i + "] type=" + type + " " +
                                (Enum.GetName(typeof(swDimensionType_e), type) ?? "?"));
                            DumpDoubles("    pos", ann == null ? null : ann.GetPosition());
                            foreach (string partName in Enum.GetNames(typeof(swDimensionTextParts_e)))
                            {
                                int part = (int)Enum.Parse(typeof(swDimensionTextParts_e), partName);
                                string text = "";
                                try { text = dd.GetText(part) ?? ""; }
                                catch (Exception) { }
                                if (text.Length > 0)
                                    Console.WriteLine("    text." + partName + "=" + text.Replace("\r", "\\r").Replace("\n", "\\n"));
                            }
                        }
                    }
                    view = view.GetNextView() as IView;
                    viewIndex++;
                }
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.ToString());
                return 1;
            }
            finally
            {
                if (doc != null)
                {
                    try { sw.CloseDoc(doc.GetPathName()); }
                    catch (Exception) { }
                }
            }
        }

        private static void DumpDoubles(string label, object value)
        {
            double[] arr = value as double[];
            if (arr != null)
            {
                Console.WriteLine(label + " len=" + arr.Length + " [" + string.Join(", ", arr) + "]");
                return;
            }
            object[] objArr = value as object[];
            if (objArr != null)
            {
                Console.WriteLine(label + " len=" + objArr.Length + " [" + string.Join(", ", objArr) + "]");
                return;
            }
            Console.WriteLine(label + " = " + (value == null ? "null" : value.ToString()));
        }
    }
}
