using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    internal static class DrawingDimensionReader
    {
        internal static bool ReadMeasurementIdentity(DimItem item, ModelDoc2 drawing, IView view)
        {
            try
            {
                var model = view.ReferencedDocument as ModelDoc2;
                string modelPath = model == null ? "" : model.GetPathName();
                if (string.IsNullOrEmpty(modelPath) || model.GetType() != (int)swDocumentTypes_e.swDocPART)
                    return false;
                string scope = modelPath + "|" + view.ReferencedConfiguration + "|";
                var dimension = item.DisplayDimension.GetDimension2(0) as IDimension;
                if (dimension != null && !string.IsNullOrWhiteSpace(dimension.FullName))
                    item.MeasurementKey = scope + dimension.FullName;
                var attached = item.Annotation.GetAttachedEntities3() as object[];
                if (attached == null || attached.Length == 0) return item.MeasurementKey != null;
                var keys = new List<string>();
                foreach (object entity in attached)
                {
                    var bytes = drawing.Extension.GetPersistReference3(entity) as byte[];
                    if (bytes == null || bytes.Length == 0) return item.MeasurementKey != null;
                    keys.Add(Convert.ToBase64String(bytes));
                }
                keys.Sort(StringComparer.Ordinal);
                item.AttachmentKey = scope + string.Join("|", keys.ToArray());
                return true;
            }
            catch (Exception) { return item.MeasurementKey != null; }
        }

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
                item.DisplayDimension = dd;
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

        /// <summary>
        /// 读取尺寸显示文字：实测 SolidWorks 2022 的自定义文字/标注件位于 1~4 号分项
        /// （旧代码读取的枚举分项 2~5 只覆盖其中两项，导致自定义标注文字大量为空、宽度回退失真）。
        /// 无自定义文字时回退到求值后的尺寸值，供内容列显示与宽度估算使用。
        /// </summary>
        private static string TextOf(IDisplayDimension dd)
        {
            var sb = new System.Text.StringBuilder();
            for (int part = 1; part <= 4; part++)
            {
                try
                {
                    string t = dd.GetText(part) ?? "";
                    if (t.Length == 0) continue;
                    // 前缀与后缀之间保留尺寸值占位，避免把 "9×60（=" 与 "）" 直接拼接。
                    if (sb.Length > 0 && part == 2 && sb[sb.Length - 1] != ' ')
                        sb.Append(ValueOf(dd));
                    sb.Append(t);
                }
                catch (Exception) { }
            }
            string text = sb.ToString().Trim();
            if (text.Length > 0 && text.IndexOf("<MOD-", StringComparison.OrdinalIgnoreCase) < 0) return text;
            try
            {
                DisplayData data = dd.IGetDisplayData();
                if (data != null)
                {
                    var blocks = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < data.GetTextCount(); i++)
                    {
                        string block = data.GetTextAtIndex(i) as string;
                        if (!string.IsNullOrWhiteSpace(block)) blocks.Add(block.Trim());
                    }
                    if (blocks.Count > 0) return string.Join(" ", blocks);
                }
            }
            catch (Exception) { }
            return text.Length > 0 ? text : ValueOf(dd);
        }

        private static string ValueOf(IDisplayDimension dd)
        {
            try
            {
                object raw = dd.GetDimension2(0);
                if (raw == null) return "";
                double value = Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture);
                if (double.IsNaN(value) || double.IsInfinity(value)) return "";
                // 求值结果已是图纸单位 mm（60 mm 尺寸返回 60.00000000000006）。
                return Math.Round(value, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception) { return ""; }
        }

    }
}
