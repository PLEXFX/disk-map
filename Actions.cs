using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace DiskMap;

// Right-click menu, Scan folder and dropping a folder on the window.
internal sealed partial class MainWindow {
    readonly Button scanFolder = new() { Content = "Scan folder" };
    readonly Border dropZone = new() {
        Margin = new Thickness(9), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2),
        IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed,
    };
    RevealEdge? dropLight, menuLight;
    bool dropShown;

    void WireActions() {
        ToolTipService.SetToolTip(scanFolder, "Pick a folder to map, or drop one on the window");
        scanFolder.Click += async (_, _) => await PickFolder();
        WireLight(scanFolder, 5);

        var text = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var head = Label("Drop a folder to map it", 17, true); head.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = Label("Disk Map scans it right away. Nothing is changed.", 13); sub.Opacity = .84; sub.HorizontalAlignment = HorizontalAlignment.Center;
        text.Children.Add(head); text.Children.Add(sub);
        dropZone.Child = text;
        stage.Children.Add(dropZone);
        if (settings.AnimationsEnabled) dropZone.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };
        dropLight = new RevealEdge(dropZone, 8, 140, 230, () => !highContrast);

        root.AllowDrop = true;
        root.DragOver += (_, e) => {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems) || closing) return;
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = "Map this folder";
            ShowDrop(true);
            dropLight?.PointAt(e.GetPosition(dropZone), settings.AnimationsEnabled);
        };
        root.DragLeave += (_, _) => ShowDrop(false);
        root.Drop += async (_, e) => {
            ShowDrop(false);
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var wait = e.GetDeferral();
            IReadOnlyList<IStorageItem> dropped;
            try { dropped = await e.DataView.GetStorageItemsAsync(); } finally { wait.Complete(); }
            if (dropped.OfType<StorageFolder>().FirstOrDefault() is { } folder) await ScanFolder(folder.Path);
            else badge.Text = "Drop a folder, not a file, to map it.";
        };
    }

    void ShowDrop(bool on) {
        if (on == dropShown) return;
        dropShown = on;
        dropZone.Background = side.Background; dropZone.BorderBrush = accent;
        if (on) dropZone.Visibility = Visibility.Visible;
        dropZone.Opacity = on ? .96 : 0;
        if (!on) dropLight?.Light(false, settings.AnimationsEnabled);
        if (!on && !settings.AnimationsEnabled) dropZone.Visibility = Visibility.Collapsed;
    }

    async Task PickFolder() {
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        StorageFolder? folder = null;
        try { folder = await picker.PickSingleFolderAsync(); } catch { badge.Text = "The folder picker couldn't open."; }
        if (folder != null) await ScanFolder(folder.Path);
    }

    async Task ScanFolder(string path) {
        if (!IsLocalTarget(path)) { badge.Text = "Choose a folder on a local drive."; return; }
        if (!await Task.Run(() => Directory.Exists(path))) { badge.Text = "That folder couldn't be found."; return; }
        SetFolderItem(path);
        await SelectDrive(drives.Count+1, true);
    }

    void ShowTileMenu(FrameworkElement target, Node? n, Action? zoom, ContextRequestedEventArgs e) {
        e.Handled = true;
        OpenTileMenu(target, n, zoom, e.TryGetPosition(target, out var point) ? point : null);
    }

    MenuFlyout? OpenTileMenu(FrameworkElement target, Node? n, Action? zoom, Windows.Foundation.Point? at) {
        if (grab != null || closing) return null;
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action act, bool enabled = true) {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        if (n == null) {
            if (zoom == null) return null;
            Add("Zoom in", "", zoom);
        } else if (n.Synthetic) {
            if (n.Parent == null) return null;
            Add("Scan this drive", "", () => Navigate(n));
        } else if (n.Uncounted) {
            Add("Details", "", () => Inspect(n));
        } else {
            if (n.Directory) Add("Open on map", "", () => Navigate(n));
            else Add("Open file", "", () => OpenFile(n));
            Add("Details", "", () => { Inspect(n); if (!showingLargest) LoadKeyboard(); });
            Add("Show in Explorer", "", () => OpenInExplorer(n));
            Add("Copy path", "", () => CopyPath(n));
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("Move to Recycle Bin", "", async () => { Inspect(n); await RecycleSelected(); }, Recycle.CanRecycle(n));
        }
        LightMenu(menu);
        var options = new FlyoutShowOptions();
        if (at is { } point) options.Position = point;
        menu.ShowAt(target, options);
        return menu;
    }

    // The menu lives in its own popup, so its light is fed by moves over the menu itself.
    void LightMenu(MenuFlyout menu) {
        bool open = false;
        async void Attach() {
            for (int i = 0; i < 20 && open && menuLight == null; i++) {
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)) {
                    if (FindType<MenuFlyoutPresenter>(popup.Child) is { } box) {
                        menuLight = WirePanelLight(box, box, (float)box.CornerRadius.TopLeft);
                        return;
                    }
                }
                await Task.Delay(25);
            }
        }
        menu.Opened += (_, _) => { open = true; Attach(); };
        menu.Closing += (_, _) => { open = false; menuLight?.Remove(); menuLight = null; };
    }

    static T? FindType<T>(DependencyObject? parent) where T : DependencyObject {
        if (parent == null) return null;
        if (parent is T hit) return hit;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindType<T>(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    void OpenFile(Node n) {
        try { Process.Start(new ProcessStartInfo(n.Path) { UseShellExecute = true }); }
        catch { badge.Text = "Windows couldn't open this file."; }
    }

    void CopyPath(Node n) {
        try {
            var data = new DataPackage(); data.SetText(n.Path);
            Clipboard.SetContent(data); Clipboard.Flush();
            badge.Text = $"Copied {n.Path}";
        } catch { badge.Text = "The path couldn't be copied."; }
    }
}
