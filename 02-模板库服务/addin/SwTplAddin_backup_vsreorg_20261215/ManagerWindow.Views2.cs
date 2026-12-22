using System;
using System.Windows;
using System.Windows.Controls;

namespace SwTplAddin
{
    public sealed partial class ManagerWindow
    {
        // 四个分区已迁移为独立 XAML UserControl：TemplatesView / DrawingView / CategoryView / SourceView。
        // 这里只保留工厂方法与共享选择集，供 SwitchTab 与 smoke 驱动使用。

        private DrawingView _drawingView;
        private CategoryView _categoryView;
        private SourceView _sourceView;

        private UIElement DrawingViewHost()
        {
            if (_drawingView == null) _drawingView = new DrawingView(_data, Status, _selDrawings);
            else _drawingView.Refresh();
            return _drawingView;
        }

        private UIElement CategoryViewHost()
        {
            if (_categoryView == null) _categoryView = new CategoryView(_data, Status, _selCategories);
            else _categoryView.Refresh();
            return _categoryView;
        }

        private UIElement SourceViewHost()
        {
            if (_sourceView == null) _sourceView = new SourceView(_data, Status, _selSources);
            else _sourceView.Refresh();
            return _sourceView;
        }
    }
}
