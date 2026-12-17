using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 临时把工程图标注文字替换成用户选择的 Windows 字体，导出 DWG 后还原。
    /// 用于让界面中选择的“输出字体”在 TrueType 导出模式下真正进入 DWG，
    /// 而不是只影响 drawfontmap.txt（后者仅在 AutoCAD 标准 SHX 模式下使用）。
    /// </summary>
    public sealed class DrawingFontService
    {
        private sealed class FontRestore
        {
            public IAnnotation Annotation;
            public ITextFormat Format;
            public int Index;
            public string OldFont;
            public bool UsedDocumentFormat;
        }

        private List<FontRestore> _restores;

        /// <summary>替换标注字体，返回成功替换的文字格式数量。</summary>
        public int Apply(ModelDoc2 doc, string fontName)
        {
            _restores = new List<FontRestore>();
            if (doc == null || string.IsNullOrEmpty(fontName)) return 0;

            DrawingDoc drawing = doc as DrawingDoc;
            if (drawing == null) return 0;

            int changed = 0;
            IView view = drawing.IGetFirstView();
            int guard = 0;
            while (view != null && guard < 500)
            {
                object annsObj = null;
                try { annsObj = view.GetAnnotations(); }
                catch (Exception) { }
                object[] anns = annsObj as object[];
                if (anns != null)
                {
                    for (int i = 0; i < anns.Length; i++)
                    {
                        IAnnotation annotation = anns[i] as IAnnotation;
                        if (annotation == null) continue;
                        int formatCount = 0;
                        try { formatCount = annotation.GetTextFormatCount(); }
                        catch (Exception) { }
                        for (int index = 0; index < formatCount; index++)
                        {
                            ITextFormat format = null;
                            try { format = annotation.GetTextFormat(index) as ITextFormat; }
                            catch (Exception) { }
                            if (format == null) continue;

                            string oldFont = "";
                            bool usedDocumentFormat = false;
                            try { oldFont = format.TypeFaceName; }
                            catch (Exception) { }
                            try { usedDocumentFormat = annotation.GetUseDocTextFormat(index); }
                            catch (Exception) { }

                            try
                            {
                                format.TypeFaceName = fontName;
                                bool ok = annotation.SetTextFormat(index, false, format);
                                if (ok)
                                {
                                    _restores.Add(new FontRestore
                                    {
                                        Annotation = annotation,
                                        Format = format,
                                        Index = index,
                                        OldFont = oldFont,
                                        UsedDocumentFormat = usedDocumentFormat
                                    });
                                    changed++;
                                }
                            }
                            catch (Exception) { }
                        }
                    }
                }
                try { view = view.IGetNextView(); }
                catch (Exception) { view = null; }
                guard++;
            }
            return changed;
        }

        /// <summary>还原原字体，返回成功还原的数量。</summary>
        public int Restore()
        {
            int restored = 0;
            if (_restores == null) return 0;
            foreach (FontRestore item in _restores)
            {
                try
                {
                    bool ok;
                    if (item.UsedDocumentFormat)
                    {
                        ok = item.Annotation.SetTextFormat(item.Index, true, null);
                    }
                    else
                    {
                        item.Format.TypeFaceName = item.OldFont;
                        ok = item.Annotation.SetTextFormat(item.Index, false, item.Format);
                    }
                    if (ok) restored++;
                }
                catch (Exception) { }
            }
            _restores = null;
            return restored;
        }
    }
}
