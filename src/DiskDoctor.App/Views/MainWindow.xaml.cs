using System.Windows;
using System.Windows.Interop;

using DiskDoctor.Infrastructure.Windows;

namespace DiskDoctor.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Title bar blends with the dark app background instead of the light system default.
        DarkTitleBar.Apply(new WindowInteropHelper(this).Handle, captionRgb: 0x0B0D12, textRgb: 0xF2F4F8);
    }
}
