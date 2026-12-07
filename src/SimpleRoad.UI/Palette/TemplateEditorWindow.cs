using System.Windows;
using System.Windows.Data;

namespace SimpleRoad.UI.Palette;

/// <summary>Окно редактора поперечника (немодальное).</summary>
public sealed class TemplateEditorWindow : Window
{
    public TemplateEditorWindow(TemplateEditorViewModel editor)
    {
        DataContext = editor;
        Content = new TemplateEditorView();
        Width = 380;
        Height = 760;
        MinWidth = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        SetBinding(TitleProperty, new Binding(nameof(TemplateEditorViewModel.Title)));
    }
}
