using System;
using System.Collections.Generic;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    internal static class HiddenDimensionCleaner
    {
        private sealed class Target
        {
            internal IAnnotation Annotation;
            internal IView View;
            internal string Name;
        }

        private static bool Eligible(IDisplayDimension dim, IAnnotation annotation)
        {
            return annotation != null &&
                annotation.Visible == (int)swAnnotationVisibilityState_e.swAnnotationHidden &&
                dim.IsReferenceDim();
        }

        private static HashSet<string> Read(List<IView> views, List<Target> targets)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (IView view in views)
            {
                var dims = view.GetDisplayDimensions() as object[];
                if (dims == null) continue;
                foreach (IDisplayDimension dim in dims)
                {
                    string name = dim.GetNameForSelection();
                    if (string.IsNullOrEmpty(name) || !names.Add(name))
                        throw new InvalidOperationException("无法唯一识别尺寸，请缩小选区。");
                    if (targets == null) continue;
                    var ann = dim.GetAnnotation() as IAnnotation;
                    if (Eligible(dim, ann))
                        targets.Add(new Target { View = view, Annotation = ann, Name = name });
                }
            }
            return names;
        }

        internal static int Run(ISldWorks sw, ModelDoc2 doc, Func<string, bool> confirm, Action invalidate)
        {
            var views = DimLayoutService.SelectedViews(doc);
            if (views.Count == 0) throw new InvalidOperationException("请先选中工程图视图。");
            string sheet = DimLayoutService.CurrentSheet(doc);
            var targets = new List<Target>();
            var remaining = Read(views, targets);
            if (targets.Count == 0) return 0;
            var preview = new StringBuilder();
            preview.AppendLine(doc.GetTitle() + " / " + sheet);
            preview.AppendLine("将从所选视图删除 " + targets.Count + " 个完全隐藏的参考尺寸。");
            foreach (var view in views)
            {
                int n = targets.FindAll(t => t.View == view).Count;
                if (n != 0) preview.AppendLine(view.Name + "  ·  " + n + " 个");
            }
            preview.AppendLine("不会自动保存。插件的布局撤销不能恢复删除。确认移除？");
            if (!confirm(preview.ToString())) return -1;
            if (!ReferenceEquals(sw.ActiveDoc, doc) || DimLayoutService.CurrentSheet(doc) != sheet ||
                doc.IsOpenedReadOnly() || !remaining.SetEquals(Read(views, null)))
                throw new InvalidOperationException("图纸只读或已变化，请重新选择。");

            var selection = (SelectionMgr)doc.SelectionManager;
            doc.ClearSelection2(true);
            try
            {
                foreach (var target in targets)
                    if (!target.Annotation.Select3(true, null))
                        throw new InvalidOperationException("无法选中 " + target.Name + "，未执行删除。");
                if (selection.GetSelectedObjectCount2(-1) != targets.Count)
                    throw new InvalidOperationException("选中数量不一致，未执行删除。");
                for (int i = 0; i < targets.Count; i++)
                {
                    var target = targets[i];
                    var dim = selection.GetSelectedObject6(i+1, -1) as IDisplayDimension;
                    var view = selection.GetSelectedObjectsDrawingView2(i+1, -1) as IView;
                    if (dim == null || view == null || view.Name != target.View.Name ||
                        dim.GetNameForSelection() != target.Name || !Eligible(dim, dim.GetAnnotation() as IAnnotation))
                        throw new InvalidOperationException("选中对象或隐藏状态已变化，未执行删除。");
                    remaining.Remove(target.Name);
                }
                invalidate();
                if (!doc.Extension.DeleteSelection2(0) || !remaining.SetEquals(Read(views, null)))
                    throw new InvalidOperationException("删除后未能核对剩余尺寸，请在 SolidWorks 中复核，暂勿保存。");
                return targets.Count;
            }
            finally { doc.ClearSelection2(true); }
        }
    }
}
