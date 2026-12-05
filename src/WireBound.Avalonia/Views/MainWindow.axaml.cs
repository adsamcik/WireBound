using Avalonia.Controls;
using WireBound.Core.Services;

namespace WireBound.Avalonia.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    internal void TrackVisibility(INavigationService navigation)
    {
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty)
                UpdateVisibility();
        };
        UpdateVisibility();

        void UpdateVisibility() =>
            navigation.SetWindowHidden(!IsVisible || WindowState == WindowState.Minimized);
    }
}
