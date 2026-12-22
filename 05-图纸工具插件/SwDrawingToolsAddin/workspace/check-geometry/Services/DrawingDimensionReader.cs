using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    internal static class DrawingDimensionReader
    {
        internal static List<DimItem> Read(object[] dims, string viewName, double textHeightMm, bool forLayout)
        {
            var items = new List<DimItem>();
            if (dims == null) return items;
            foreach (object obj in dims)
            {
                var dd = obj as IDisplayDimension;
                if (dd == null) continue;
                var ann = dd.GetAnnotation() as IAnnotation;
                if (ann == null) continue;
                var pos = AsDoubles(ann.GetPosition(), forLayout ? 3 : 2);
                if (pos == null) continue;
                var item = new DimItem
                {
                    ViewName = viewName, Annotation = ann, Text = TextOf(dd),
                    OldX = pos[0] * 1000, OldY = pos[1] * 1000,
                    OldZ = pos.Length > 2 ? pos[2] : 0
                };
                item.WidthM = DimLayoutEngine.EstimateWidth(item.Text, textHeightMm);
                try { item.Name = ann.GetName(); }
                catch (Exception) { item.Name = null; }
                if (string.IsNullOrEmpty(item.Name)) item.Name = SafeName(dd);
                try { item.TypeCode = dd.Type2; }
                catch (Exception) { item.TypeCode = 0; }
                item.TypeName = Enum.GetName(typeof(swDimensionType_e), item.TypeCode) ?? item.TypeCode.ToString();
                if (forLayout)
                {
                    item.DisplayDimension = dd;
                    try { item.Hidden = ann.Visible != (int)swAnnotationVisibilityState_e.swAnnotationVisible; }
                    catch (Exception) { item.Hidden = true; }
                    try { item.OldOffsetText = dd.OffsetText; }
                    catch (Exception) { item.OldOffsetText = true; }
                }
                items.Add(item);
            }
            return items;
        }

        private static double[] AsDoubles(object value, int expected)
        {
            var arr = value as double[];
            if (arr != null && arr.Length >= expected)
                return arr;
            var objArr = value as object[];
            if (objArr != null && objArr.Length >= expected)
            {
                var result = new double[objArr.Length];
                for (int i = 0; i < objArr.Length; i++)
                    result[i] = Convert.ToDouble(objArr[i], System.Globalization.CultureInfo.InvariantCulture);
                return result;
            }
            return null;
        }

        /// <summary>
        /// SolidWorks 2022 返回 4 元素 [left,bottom,right,top]；部分版本返回 6 元素
        /// [left,bottom,z,right,top,z]。统一换算为 mm 的 4 元素外框。
        /// </summary>
        internal static double[] OutlineMm(IView view)
        {
            double[] raw = AsDoubles(view.GetOutline(), 4);
            if (raw == null)
                return null;
            var result = new double[4];
            result[0] = raw[0] * 1000.0;
            result[1] = raw[1] * 1000.0;
            if (raw.Length >= 6)
            {
                result[2] = raw[3] * 1000.0;
                result[3] = raw[4] * 1000.0;
            }
            else
            {
                result[2] = raw[2] * 1000.0;
                result[3] = raw[3] * 1000.0;
            }
            return result;
        }

        private static string SafeName(IDisplayDimension dd)
        {
            try { return dd.GetNameForSelection(); }
            catch (Exception) { return "DIM"; }
        }

        private static string TextOf(IDisplayDimension dd)
        {
            string prefix = "";
            string suffix = "";
            string above = "";
            string below = "";
            try { prefix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextPrefix) ?? ""; }
            catch (Exception) { }
            try { suffix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextSuffix) ?? ""; }
            catch (Exception) { }
            try { above = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutAbove) ?? ""; }
            catch (Exception) { }
            try { below = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutBelow) ?? ""; }
            catch (Exception) { }
            string text = prefix + above + below + suffix;
            return text.Trim();
        }

    }
}
