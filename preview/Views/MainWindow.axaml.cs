using Avalonia.Controls;

namespace Shelf.Preview.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        LoadPluginPreview();
    }

    private void LoadPluginPreview()
    {
        // 示例：在 plugin/Views 中创建 UserControl 后，在此 new 并赋给 PluginPreviewHost.Content
        // PluginPreviewHost.Content = new Shelf.Views.MyPluginView();
    }
}
