using System;
using System.Collections.Generic;
using System.Globalization;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// Assigns drawing annotations to GB/T 14665-2012 layers before export, then restores originals.
    /// Rationale: SolidWorks 2022 export mapping ([Entities]) does not reliably move entities to
    /// target layers; setting IAnnotation.Layer + exporting with swDxfUseSolidworksLayers=true does.
    /// Annotation geometry (view projected lines/circles) is not an IAnnotation and is left untouched.
    /// </summary>
    public sealed class DrawingLayerService
    {
        private readonly ISldWorks _sw;

        // swAnnotations_e values -> GB/T 14665-2012 table 6 layer names (verified against SW2022 enum dump).
        private static readonly Dictionary<int, string> TypeToLayer = new Dictionary<int, string>
        {
            { 1, "02细实线层" },   // swCThread cosmetic thread
            { 2, "08标注层" },     // swDatumTag
            { 3, "08标注层" },     // swDatumTargetSym
            { 4, "08标注层" },     // swDisplayDimension
            { 5, "08标注层" },     // swGTol
            { 6, "11文本层" },     // swNote
            { 7, "08标注层" },     // swSFSymbol
            { 8, "08标注层" },     // swWeldSymbol
            { 9, "08标注层" },     // swCustomSymbol
            { 10, "08标注层" },    // swDowelSym
            { 11, "09参考引线层" }, // swLeader: table 6-09 leader and its terminal
            { 12, "01粗实线层" },  // swBlock
            { 13, "05中心线层" },  // swCenterMarkSym
            { 14, "11文本层" },    // swTableAnnotation
            { 15, "05中心线层" },  // swCenterLine
            { 16, "08标注层" },    // swDatumOrigin
            { 17, "08标注层" },    // swWeldBeadSymbol
            { 18, "11文本层" },    // swRevisionCloud
            { 19, "08标注层" }     // swPMIOnly
        };

        /// <summary>标注类型对应的 SolidWorks 实体名，用于读取 UI 调整后的实体→图层映射。</summary>
        private static readonly Dictionary<int, string> TypeToEntity = new Dictionary<int, string>
        {
            { 1, "装饰螺纹线" },
            { 2, "基准目标" },
            { 3, "基准目标符号" },
            { 4, "尺寸" },
            { 5, "形位公差" },
            { 6, "注释" },
            { 7, "符号" },
            { 8, "焊接符号" },
            { 9, "销钉符号" },
            { 10, "销钉符号" },
            { 11, "多转折引线" },
            { 12, "块" },
            { 13, "中心符号线" },
            { 14, "表格注解" },
            { 15, "中心线" },
            { 16, "基准目标" },
            { 17, "焊缝" },
            { 18, "注释" },
            { 19, "尺寸" }
        };

        private sealed class OriginalLayer
        {
            public IAnnotation Annotation;
            public string Layer;
        }

        public sealed class TextPiece
        {
            public string Text;
            public double Height;   // 该段文字的实际高度（米）

            public bool HasHeight
            {
                get { return Height > 0.0; }
            }
        }

        public sealed class NotePosition
        {
            public string Text;
            public double X;
            public double Y;
            public double Height;   // 实际文字格式高度（米）
            public string Font;     // TypeFaceName
            public int Type;        // 5=swGTol, 6=swNote
            public List<TextPiece> Parts; // 复合注记/公差框逐段文字与高度

            public bool HasHeight
            {
                get { return Height > 0.0; }
            }
        }

        /// <summary>
        /// 导出前采样的 SW 注记（swNote）与形位公差（swGTol）文字、锚点和实际字高。
        /// 坐标单位为米、图纸坐标；GTol 使用 GetTextPoint()（框左上角），Note 使用 GetPosition()。
        /// </summary>
        public List<NotePosition> NotePositions { get; private set; }

        public DrawingLayerService(ISldWorks sw)
        {
            if (sw == null) throw new ArgumentNullException("sw");
            _sw = sw;
        }

        /// <summary>Assign annotations to reference layers. Returns count changed.</summary>
        public int Apply(ModelDoc2 doc)
        {
            return Apply(doc, null);
        }

        /// <summary>
        /// Assign annotations to reference layers. entityLayers comes from the editable UI mapping;
        /// when a SolidWorks annotation type has a configured entity rule, that layer wins.
        /// </summary>
        public int Apply(ModelDoc2 doc, IDictionary<string, string> entityLayers)
        {
            if (doc == null || doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                return 0;

            DrawingDoc dd = doc as DrawingDoc;
            if (dd == null)
                return 0;

            _restores = new List<OriginalLayer>();
            _ensuredLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            NotePositions = new List<NotePosition>();
            int changed = 0;

            IView view = dd.IGetFirstView();
            int guard = 0;
            while (view != null && guard < 500)
            {
                object annsObj = null;
                try { annsObj = view.GetAnnotations(); } catch (Exception) { }
                object[] anns = annsObj as object[];
                if (anns != null)
                {
                    for (int i = 0; i < anns.Length; i++)
                    {
                        IAnnotation a = anns[i] as IAnnotation;
                        if (a == null) continue;
                        int type = -1;
                        string oldLayer = "";
                        try { type = a.GetType(); } catch (Exception) { }
                        if (type == 6 || type == 5)
                            CollectAnnotationPosition(a, type);
                        try { oldLayer = a.Layer; } catch (Exception) { }
                        string target;
                        if (!TypeToLayer.TryGetValue(type, out target)) continue;
                        string entity;
                        if (entityLayers != null && TypeToEntity.TryGetValue(type, out entity))
                        {
                            string configured;
                            if (entityLayers.TryGetValue(entity, out configured) &&
                                !string.IsNullOrEmpty(configured))
                                target = configured;
                        }
                        if (string.Equals(oldLayer, target, StringComparison.OrdinalIgnoreCase))
                            continue;
                        try
                        {
                            EnsureLayer(dd, target);
                            _restores.Add(new OriginalLayer { Annotation = a, Layer = oldLayer });
                            a.Layer = target;
                            changed++;
                        }
                        catch (Exception) { }
                    }
                }
                try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                guard++;
            }
            return changed;
        }

        private List<OriginalLayer> _restores;
        private HashSet<string> _ensuredLayers;

        /// <summary>
        /// 采样 swNote / swGTol 的文本、锚点和实际文字格式高度，供后处理精确还原位置与字号。
        /// GTol 用 GetTextPoint()（框左上角），其 GetTextHeightAtIndex() 是公差框内文字真实高度。
        /// </summary>
        private void CollectAnnotationPosition(IAnnotation annotation, int type)
        {
            try
            {
                string text = "";
                double[] pos = null;
                double height = 0.0;
                string font = "";
                var pieces = new List<TextPiece>();
                if (type == 5)
                {
                    Gtol gtol = annotation.GetSpecificAnnotation() as Gtol;
                    if (gtol == null)
                        return;
                    int count = 0;
                    try { count = gtol.GetTextCount(); } catch (Exception) { }
                    var parts = new List<string>();
                    for (int i = 0; i < count; i++)
                    {
                        string part = "";
                        double h = 0.0;
                        try { part = gtol.GetTextAtIndex(i) ?? ""; } catch (Exception) { }
                        try { h = gtol.GetTextHeightAtIndex(i); } catch (Exception) { }
                        if (!string.IsNullOrEmpty(part))
                            parts.Add(part);
                        if (h > height)
                            height = h;
                        if (!string.IsNullOrEmpty(part) && h > 0.0)
                            pieces.Add(new TextPiece { Text = part, Height = h });
                    }
                    text = string.Join("|", parts.ToArray());
                    try { pos = gtol.GetTextPoint() as double[]; } catch (Exception) { }
                    try
                    {
                        ITextFormat tf = annotation.GetTextFormat(0) as ITextFormat;
                        if (tf != null)
                        {
                            if (height <= 0.0)
                                height = tf.CharHeight;
                            font = tf.TypeFaceName ?? "";
                        }
                    }
                    catch (Exception) { }
                }
                else
                {
                    INote note = annotation.GetSpecificAnnotation() as INote;
                    if (note == null)
                        return;
                    text = note.GetText();
                    int count = 0;
                    try { count = note.GetTextCount(); } catch (Exception) { }
                    // GetTextFormat(0).CharHeight 对复合注记返回整段默认值（可能比实际行高大 6%），
                    // 必须用逐段 GetTextHeightAtIndex() 才能还原每行真实字号。
                    for (int i = 1; i <= count; i++)
                    {
                        string part = "";
                        double h = 0.0;
                        try { part = note.GetTextAtIndex(i) ?? ""; } catch (Exception) { }
                        try { h = note.GetTextHeightAtIndex(i); } catch (Exception) { }
                        if (h > height)
                            height = h;
                        if (!string.IsNullOrEmpty(part) && h > 0.0)
                            pieces.Add(new TextPiece { Text = part, Height = h });
                    }
                    try
                    {
                        ITextFormat tf = annotation.GetTextFormat(0) as ITextFormat;
                        if (tf != null)
                        {
                            if (height <= 0.0)
                                height = tf.CharHeight;
                            font = tf.TypeFaceName ?? "";
                        }
                    }
                    catch (Exception) { }
                    try { pos = annotation.GetPosition() as double[]; } catch (Exception) { }
                }
                if (string.IsNullOrEmpty(text) || pos == null || pos.Length < 2)
                    return;
                NotePositions.Add(new NotePosition
                {
                    Text = text,
                    X = pos[0],
                    Y = pos[1],
                    Height = height,
                    Font = font,
                    Type = type,
                    Parts = pieces.Count > 0 ? pieces : null
                });
            }
            catch (Exception) { }
        }

        /// <summary>EnsureLayer 去重：每个目标图层在一次 Apply 内只发一次 COM 建层调用。</summary>
        private void EnsureLayer(DrawingDoc dd, string name)
        {
            if (_ensuredLayers == null)
                _ensuredLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!_ensuredLayers.Add(name))
                return;
            // CreateLayer2(name, desc, color, style, width, on, print).
            // Ignore failure (layer may already exist).
            try { dd.CreateLayer2(name, "", 0, 0, 0, true, true); }
            catch (Exception) { }
        }

        /// <summary>Restore original annotation layers so the source SLDDRW is not modified.</summary>
        public int Restore()
        {
            int restored = 0;
            if (_restores == null) return 0;
            foreach (OriginalLayer item in _restores)
            {
                try
                {
                    if (item.Annotation != null)
                    {
                        item.Annotation.Layer = item.Layer;
                        restored++;
                    }
                }
                catch (Exception) { }
            }
            _restores = null;
            return restored;
        }

        public static string TypeSummary(int type)
        {
            string layer;
            return TypeToLayer.TryGetValue(type, out layer) ? layer : "(unmapped)";
        }
    }
}
