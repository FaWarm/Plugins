using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SwTplAddin
{
    public sealed partial class ManagerWindow
    {
        // 模板分区已迁移为独立 XAML UserControl（TemplatesView.xaml）。
        // 这里保留工厂方法与共享选择集，供 SwitchTab 与 smoke 驱动使用。
        private TemplatesView _templatesView;

        private UIElement TemplatesViewHost()
        {
            if (_templatesView == null)
                _templatesView = new TemplatesView(_data, Status, _selTemplates);
            else
                _templatesView.Refresh();
            return _templatesView;
        }
    }
}
