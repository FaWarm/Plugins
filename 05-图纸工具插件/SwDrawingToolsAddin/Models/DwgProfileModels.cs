using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace SwDrawingToolsAddin
{
    /// <summary>UI 选项：AutoCAD 颜色索引（ACI）。</summary>
    public sealed class AciColorOption
    {
        public int Id { get; set; }
        public string Label { get; set; }

        public AciColorOption(int id, string label)
        {
            Id = id;
            Label = label;
        }

        public override string ToString()
        {
            return Label;
        }
    }

    /// <summary>UI 选项：显示为 Text，写回配置用 Value。</summary>
    public sealed class OptionItem
    {
        public string Text { get; set; }
        public string Value { get; set; }

        public OptionItem(string text, string value)
        {
            Text = text;
            Value = value;
        }

        public override string ToString()
        {
            return Text;
        }
    }

    /// <summary>UI 选项：图层线宽（毫米）。</summary>
    public sealed class LineWeightOption
    {
        public double Mm { get; set; }
        public string Label { get; set; }

        public LineWeightOption(double mm, string label)
        {
            Mm = mm;
            Label = label;
        }

        public override string ToString()
        {
            return Label;
        }
    }

    /// <summary>映射编辑器中的图层行。图层名只读，颜色/文本颜色/文本字体/字高/宽度/倾斜/线型/线宽可改。
    /// TextColorId=256 表示随层 ByLayer；其他为 ACI 显式色，用于该图层上 TEXT/MTEXT 的导出颜色。
    /// 文本字体/大字体/字高/宽度/倾斜留空（字高/宽度=0、倾斜=-1）表示继承全局/源样式，不覆盖原排版。</summary>
    public sealed class LayerMapRow : INotifyPropertyChanged
    {
        private int _colorId;
        private int _textColorId;
        private string _textFont;
        private string _textBigFont;
        private string _textHeightText;
        private string _textWidthText;
        private string _textObliqueText;
        private string _linetype;
        private double _lineWeightMm;
        private string _description;

        public string Name { get; set; }

        public int ColorId
        {
            get { return _colorId; }
            set
            {
                if (_colorId == value) return;
                _colorId = value;
                Notify("ColorId");
            }
        }

        public int TextColorId
        {
            get { return _textColorId; }
            set
            {
                if (_textColorId == value) return;
                _textColorId = value;
                Notify("TextColorId");
            }
        }

        /// <summary>该图层文字字体文件（如 simfang.ttf / gbenor.shx）；空=继承全局/源样式。</summary>
        public string TextFont
        {
            get { return _textFont; }
            set
            {
                value = value ?? "";
                if (string.Equals(_textFont, value, StringComparison.Ordinal)) return;
                _textFont = value;
                Notify("TextFont");
            }
        }

        /// <summary>SHX 大字体（如 gbcbig.shx）；空=继承/沿用原大字体。</summary>
        public string TextBigFont
        {
            get { return _textBigFont; }
            set
            {
                value = value ?? "";
                if (string.Equals(_textBigFont, value, StringComparison.Ordinal)) return;
                _textBigFont = value;
                Notify("TextBigFont");
            }
        }

        /// <summary>该图层文字高度（纸面 mm，导出按图纸比例放大）；空或 0=继承原字高。</summary>
        public string TextHeightText
        {
            get { return _textHeightText; }
            set
            {
                value = value ?? "";
                if (string.Equals(_textHeightText, value, StringComparison.Ordinal)) return;
                _textHeightText = value;
                Notify("TextHeightText");
            }
        }

        /// <summary>宽度因子；空或 0=继承原样式。</summary>
        public string TextWidthText
        {
            get { return _textWidthText; }
            set
            {
                value = value ?? "";
                if (string.Equals(_textWidthText, value, StringComparison.Ordinal)) return;
                _textWidthText = value;
                Notify("TextWidthText");
            }
        }

        /// <summary>倾斜角（度）；空=继承原样式（0 为显式正体）。</summary>
        public string TextObliqueText
        {
            get { return _textObliqueText; }
            set
            {
                value = value ?? "";
                if (string.Equals(_textObliqueText, value, StringComparison.Ordinal)) return;
                _textObliqueText = value;
                Notify("TextObliqueText");
            }
        }

        public string Linetype
        {
            get { return _linetype; }
            set
            {
                if (string.Equals(_linetype, value, StringComparison.Ordinal)) return;
                _linetype = value;
                Notify("Linetype");
            }
        }

        public double LineWeightMm
        {
            get { return _lineWeightMm; }
            set
            {
                if (_lineWeightMm == value) return;
                _lineWeightMm = value;
                Notify("LineWeightMm");
            }
        }

        public string Description
        {
            get { return _description; }
            set
            {
                if (string.Equals(_description, value, StringComparison.Ordinal)) return;
                _description = value;
                Notify("Description");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>映射编辑器中的字体映射行。</summary>
    public sealed class FontMapRow : INotifyPropertyChanged
    {
        private string _cadFont;
        private string _windowsFont;
        private string _widthText;
        private string _description;

        public string CadFont
        {
            get { return _cadFont; }
            set
            {
                if (string.Equals(_cadFont, value, StringComparison.Ordinal)) return;
                _cadFont = value;
                Notify("CadFont");
            }
        }

        public string WindowsFont
        {
            get { return _windowsFont; }
            set
            {
                if (string.Equals(_windowsFont, value, StringComparison.Ordinal)) return;
                _windowsFont = value;
                Notify("WindowsFont");
            }
        }

        public string WidthText
        {
            get { return _widthText; }
            set
            {
                if (string.Equals(_widthText, value, StringComparison.Ordinal)) return;
                _widthText = value;
                Notify("WidthText");
            }
        }

        public string Description
        {
            get { return _description; }
            set
            {
                if (string.Equals(_description, value, StringComparison.Ordinal)) return;
                _description = value;
                Notify("Description");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>模板样式行基类：提供变更通知。</summary>
    public abstract class TemplateStyleRowBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Notify(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }

        protected bool SetText(ref string field, string value, string name)
        {
            value = value ?? "";
            if (string.Equals(field, value, StringComparison.Ordinal)) return false;
            field = value;
            Notify(name);
            return true;
        }
    }

    /// <summary>模板文字样式（STYLE）行。</summary>
    public sealed class TextStyleRow : TemplateStyleRowBase
    {
        private string _font, _bigFont, _widthText, _obliqueText, _heightText;

        public string Name { get; set; }
        public string Font { get { return _font; } set { SetText(ref _font, value, "Font"); } }
        public string BigFont { get { return _bigFont; } set { SetText(ref _bigFont, value, "BigFont"); } }
        public string WidthText { get { return _widthText; } set { SetText(ref _widthText, value, "WidthText"); } }
        public string ObliqueText { get { return _obliqueText; } set { SetText(ref _obliqueText, value, "ObliqueText"); } }
        public string HeightText { get { return _heightText; } set { SetText(ref _heightText, value, "HeightText"); } }

        internal Dictionary<string, object> Raw = new Dictionary<string, object>();
    }

    /// <summary>模板标注样式（DIMSTYLE）行，仅展示/编辑常用参数，其余属性保存在 Raw 中。</summary>
    public sealed class DimStyleRow : TemplateStyleRowBase
    {
        private string _dimScaleText, _dimTxtText, _dimAszText, _dimExoText, _dimExeText,
            _dimGapText, _dimDliText, _dimDecText, _dimLfacText, _dimTxSty, _dimBlk, _dimLdrBlk;

        public string Name { get; set; }
        public string DimScaleText { get { return _dimScaleText; } set { SetText(ref _dimScaleText, value, "DimScaleText"); } }
        public string DimTxtText { get { return _dimTxtText; } set { SetText(ref _dimTxtText, value, "DimTxtText"); } }
        public string DimAszText { get { return _dimAszText; } set { SetText(ref _dimAszText, value, "DimAszText"); } }
        public string DimExoText { get { return _dimExoText; } set { SetText(ref _dimExoText, value, "DimExoText"); } }
        public string DimExeText { get { return _dimExeText; } set { SetText(ref _dimExeText, value, "DimExeText"); } }
        public string DimGapText { get { return _dimGapText; } set { SetText(ref _dimGapText, value, "DimGapText"); } }
        public string DimDliText { get { return _dimDliText; } set { SetText(ref _dimDliText, value, "DimDliText"); } }
        public string DimDecText { get { return _dimDecText; } set { SetText(ref _dimDecText, value, "DimDecText"); } }
        public string DimLfacText { get { return _dimLfacText; } set { SetText(ref _dimLfacText, value, "DimLfacText"); } }
        public string DimTxSty { get { return _dimTxSty; } set { SetText(ref _dimTxSty, value, "DimTxSty"); } }
        public string DimBlk { get { return _dimBlk; } set { SetText(ref _dimBlk, value, "DimBlk"); } }
        public string DimLdrBlk { get { return _dimLdrBlk; } set { SetText(ref _dimLdrBlk, value, "DimLdrBlk"); } }

        internal Dictionary<string, object> Raw = new Dictionary<string, object>();
    }

    /// <summary>模板引线样式（MLEADERSTYLE）行。</summary>
    public sealed class LeaderStyleRow : TemplateStyleRowBase
    {
        private string _charHeightText, _arrowSizeText, _doglegText, _landingGapText, _scaleText,
            _textStyle, _linetype, _hasLandingText, _hasDoglegText;

        public string Name { get; set; }
        public string CharHeightText { get { return _charHeightText; } set { SetText(ref _charHeightText, value, "CharHeightText"); } }
        public string ArrowSizeText { get { return _arrowSizeText; } set { SetText(ref _arrowSizeText, value, "ArrowSizeText"); } }
        public string DoglegText { get { return _doglegText; } set { SetText(ref _doglegText, value, "DoglegText"); } }
        public string LandingGapText { get { return _landingGapText; } set { SetText(ref _landingGapText, value, "LandingGapText"); } }
        public string ScaleText { get { return _scaleText; } set { SetText(ref _scaleText, value, "ScaleText"); } }
        public string TextStyle { get { return _textStyle; } set { SetText(ref _textStyle, value, "TextStyle"); } }
        public string Linetype { get { return _linetype; } set { SetText(ref _linetype, value, "Linetype"); } }
        public string HasLandingText { get { return _hasLandingText; } set { SetText(ref _hasLandingText, value, "HasLandingText"); } }
        public string HasDoglegText { get { return _hasDoglegText; } set { SetText(ref _hasDoglegText, value, "HasDoglegText"); } }

        internal Dictionary<string, object> Raw = new Dictionary<string, object>();
    }

    /// <summary>模板表格样式（TABLESTYLE）行；原始标签保存在 RawPairs 中随配置一起写出。</summary>
    public sealed class TableStyleRow : TemplateStyleRowBase
    {
        private string _directionText, _horizontalMarginText, _verticalMarginText;

        public string Name { get; set; }
        public string DirectionText { get { return _directionText; } set { SetText(ref _directionText, value, "DirectionText"); } }
        public string HorizontalMarginText { get { return _horizontalMarginText; } set { SetText(ref _horizontalMarginText, value, "HorizontalMarginText"); } }
        public string VerticalMarginText { get { return _verticalMarginText; } set { SetText(ref _verticalMarginText, value, "VerticalMarginText"); } }

        internal List<object[]> RawPairs = new List<object[]>();
    }

    /// <summary>映射编辑器中的实体→图层行。实体名为 SolidWorks 导出定义，保持只读。</summary>
    public sealed class EntityMapRow : INotifyPropertyChanged
    {
        private string _layer;
        private string _color;
        private string _linestyle;
        private string _description;

        public string Entity { get; set; }

        public string Layer
        {
            get { return _layer; }
            set
            {
                if (string.Equals(_layer, value, StringComparison.Ordinal)) return;
                _layer = value;
                Notify("Layer");
            }
        }

        public string Color
        {
            get { return _color; }
            set
            {
                if (string.Equals(_color, value, StringComparison.Ordinal)) return;
                _color = value;
                Notify("Color");
            }
        }

        public string Linestyle
        {
            get { return _linestyle; }
            set
            {
                if (string.Equals(_linestyle, value, StringComparison.Ordinal)) return;
                _linestyle = value;
                Notify("Linestyle");
            }
        }

        public string Description
        {
            get { return _description; }
            set
            {
                if (string.Equals(_description, value, StringComparison.Ordinal)) return;
                _description = value;
                Notify("Description");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
