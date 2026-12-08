using Microsoft.UI.Xaml;
namespace DiskMap;
public partial class App : Application {
    private MainWindow? window;
    public App() { InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args) { window = new(); window.Activate(); }
}