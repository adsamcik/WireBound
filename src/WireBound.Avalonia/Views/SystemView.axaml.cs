using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using WireBound.Avalonia.ViewModels;

namespace WireBound.Avalonia.Views;

public partial class SystemView : UserControl
{
    private Window? _window;

    public SystemView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is { } window)
        {
            window.PropertyChanged += OnWindowPropertyChanged;
            UpdateWindowVisibility(window);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is { } window)
        {
            window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }

        (DataContext as SystemViewModel)?.SetSystemWindowVisible(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is Window window && (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty))
            UpdateWindowVisibility(window);
    }

    private void UpdateWindowVisibility(Window window) =>
        (DataContext as SystemViewModel)?.SetSystemWindowVisible(window.IsVisible && window.WindowState != WindowState.Minimized);
}
