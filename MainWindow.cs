using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using System.Diagnostics;
using IOPath=System.IO.Path;

namespace DiskMap;
internal sealed partial class MainWindow : Window {
    readonly Grid root=new(), stage=new(), chrome=new(), mapHost=new();
    readonly Canvas loading=new(){IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    readonly Button zoomOut=new(){Content="−"}, zoomIn=new(){Content="+"}, zoomReset=new(){Content="100%"};
    readonly Border titleDrag=new() { Height=48,Padding=new Thickness(24,0,150,0) };
    readonly TextBlock titleCaption=Label("Disk Map",20,true), betaCaption=Label("Beta",12);
    // Sits in the bottom corner, over the part of the map still being counted, so the live tiles stay visible.
    readonly Border progressBox=new(){HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,20,20),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Padding=new Thickness(18,14,18,16),Width=280,Visibility=Visibility.Collapsed};
    readonly ProgressBar scanBar=new(){Maximum=100,Height=4,Margin=new Thickness(0,10,0,0)};
    readonly TextBlock scanTitle=Label("Scanning",15,true), scanDetail=Label("",13);
    readonly Button largest=new(){Content="Largest files"};
    readonly TextBlock listLabel=Label("In this folder",13,true);
    List<Node> largestFiles=new();
    bool showingLargest;
    long usedBytes;
    RectangleGeometry stageClip=new();
    readonly Canvas chart=new();
    readonly Grid center=new() { IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
    readonly Border side=new() { Width=306,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Stretch,Visibility=Visibility.Collapsed,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Padding=new Thickness(18) };
    readonly TranslateTransform slide=new();
    readonly Button items=new(){Content="List"};
    readonly Button drive=new() { MinWidth=148, MaxWidth=250, HorizontalContentAlignment=HorizontalAlignment.Stretch };
    readonly Button rescan=new() { Content="Rescan",MinWidth=80 }, up=new(){Content="Up"}, browse=new(){Content="Open on map"}, explorer=new(){Content="Open in Explorer"}, recycle=new(){Content="Move to Recycle Bin"};
    readonly ProgressBar usage=new(){Width=135,Height=5,Maximum=100};
    // Right end of the bottom line: what the current view holds, when it was scanned, and what was recycled.
    readonly TextBlock status=Label("",13);
    DateTime scannedAt;
    long recycledBytes;
    readonly TextBlock meter=Label("",13), badge=Label("",13), centerName=Label("Disk Map",17,true), centerSize=Label("",13), title=Label("",19,true), details=Label("",13), path=Label("",13);
    readonly ListView keyboard=new(){SelectionMode=ListViewSelectionMode.None,IsItemClickEnabled=true,MaxHeight=255,Padding=new Thickness(0)};
    readonly List<Node> keyboardNodes=new();
    readonly List<(string Key,string Label)> drives=new();
    readonly StackPanel networkButtons=new(){Orientation=Orientation.Horizontal,Spacing=6};
    readonly Grid networkStrip=new(){ColumnSpacing=10,Margin=new Thickness(0,0,0,10),Visibility=Visibility.Collapsed};
    readonly Dictionary<Border,(Border Edge,Node Item)> tiles=new();
    
    SolidColorBrush neutralA=new(Colors.Gray),neutralB=new(Colors.DimGray),boundary=new(Colors.Black),accent=new(Colors.DodgerBlue),selection=new(Colors.DarkGray);
    readonly UISettings settings=new();
    Storyboard? mapStory;
    CancellationTokenSource? stop;
    Node? scanned,where,selected;
    int generation;
    bool loaded,closing,openSide;
    #if DISKMAP_SMOKE_TEST
    readonly string? fixture=Environment.GetEnvironmentVariable("DISKMAP_TEST_FOLDER");
    readonly string? report=Environment.GetEnvironmentVariable("DISKMAP_TEST_REPORT");
#else
    readonly string? fixture;
    readonly string? report;
#endif

    public MainWindow() {
        Title="Disk Map";
        AppWindow.SetIcon(IOPath.Combine(AppContext.BaseDirectory,"DiskMap.ico"));
        ExtendsContentIntoTitleBar=true;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1120,760));
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Insert(2,new(){Height=GridLength.Auto});
        root.Margin=new Thickness(24,6,24,16);
        AppWindow.TitleBar.PreferredHeightOption=Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        chrome.RowDefinitions.Add(new(){Height=GridLength.Auto});
        chrome.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        titleCaption.VerticalAlignment=betaCaption.VerticalAlignment=VerticalAlignment.Center; var caption=new StackPanel(){Orientation=Orientation.Horizontal,Spacing=9}; caption.Children.Add(titleCaption); caption.Children.Add(betaCaption); titleDrag.Child=caption;
        Put(chrome,titleDrag,0); Put(chrome,root,1); Content=chrome; SetTitleBar(titleDrag);
        var toolbar=new Grid(){ColumnSpacing=16,Margin=new Thickness(0,0,0,12)};
        toolbar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var tools=new StackPanel(){Orientation=Orientation.Horizontal,Spacing=6};

        tools.Children.Add(drive); tools.Children.Add(scanFolder); tools.Children.Add(rescan); tools.Children.Add(items); tools.Children.Add(largest);
        var toolScroll=new ScrollViewer{Content=tools,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Put(toolbar,toolScroll,0);
        var ms=new StackPanel(){Spacing=4,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
        meter.HorizontalAlignment=HorizontalAlignment.Right; usage.HorizontalAlignment=HorizontalAlignment.Right;
        ms.Children.Add(meter); ms.Children.Add(usage); Put(toolbar,ms,0,1); Put(root,toolbar,0);
        var nav=new Grid(){ColumnSpacing=12,Margin=new Thickness(0,0,0,12)};
        nav.ColumnDefinitions.Add(new(){Width=GridLength.Auto}); nav.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Put(nav,up,0); Put(nav,address,0,1); Put(root,nav,1);
        root.SizeChanged+=(_,e)=>{ms.Visibility=e.NewSize.Width<640?Visibility.Collapsed:Visibility.Visible;};
        WireAddressAndDrive();
        var surface=new Border(){CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Child=stage};
        stage.Clip=stageClip;
        stage.Children.Add(mapHost); mapHost.Children.Add(chart); mapHost.Children.Add(loading); mapHost.Children.Add(center);
        WireMap();
        var middle=new StackPanel(){Spacing=4};
        centerName.TextAlignment=TextAlignment.Center; centerSize.TextAlignment=TextAlignment.Center;
        centerName.MaxWidth=155; centerName.TextTrimming=TextTrimming.CharacterEllipsis;
        middle.Children.Add(centerName);middle.Children.Add(centerSize);center.Children.Add(middle);

        var zooms=new StackPanel(){Orientation=Orientation.Horizontal,Spacing=4};
        zooms.Children.Add(zoomOut); zooms.Children.Add(zoomReset); zooms.Children.Add(zoomIn);
        nav.ColumnDefinitions.Add(new(){Width=GridLength.Auto}); Put(nav,zooms,0,2);
        var progress=new StackPanel(){Spacing=4};
        scanDetail.TextWrapping=TextWrapping.Wrap; scanDetail.Opacity=.84;
        progress.Children.Add(scanTitle); progress.Children.Add(scanDetail); progress.Children.Add(scanBar);
        progressBox.Child=progress; stage.Children.Add(progressBox);
        stage.Children.Add(side); side.RenderTransform=slide; side.Opacity=0;
        WirePanelLight(stage,progressBox,8); WirePanelLight(stage,side,8);
        WireActions();
        var info=new StackPanel(){Spacing=10};
        foreach(var action in new[]{browse,explorer,recycle})action.HorizontalAlignment=HorizontalAlignment.Stretch;
        var header=new Grid(){ColumnSpacing=5};
        header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        title.TextWrapping=TextWrapping.Wrap; title.MaxLines=2; title.TextTrimming=TextTrimming.CharacterEllipsis; Put(header,title,0);
        var close=new Button(){Content=new SymbolIcon(Symbol.Cancel),VerticalAlignment=VerticalAlignment.Top};
        AutomationProperties.SetName(close,"Close details"); close.Click+=(_,_)=>ShowSide(false);
        Put(header,close,0,1); info.Children.Add(header);
        path.TextWrapping=TextWrapping.Wrap; path.IsTextSelectionEnabled=true; info.Children.Add(path);
        details.TextWrapping=TextWrapping.Wrap; info.Children.Add(details);
        info.Children.Add(browse); info.Children.Add(explorer); info.Children.Add(recycle);
        info.Children.Add(listLabel);
        var inspectorContent=new StackPanel{Spacing=8};
        inspectorContent.Children.Add(info);
        inspectorContent.Children.Add(keyboard);
        void FitRows() {
            double room=side.ActualHeight-info.ActualHeight-46;
            keyboard.MaxHeight=Math.Max(80,Math.Floor(room/40)*40);
        }
        side.SizeChanged+=(_,_)=>FitRows();
        info.SizeChanged+=(_,_)=>FitRows();
        side.Child=new ScrollViewer(){Content=inspectorContent,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var bottom=new Grid(){ColumnSpacing=16,Margin=new Thickness(0,9,0,0)};
        bottom.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        bottom.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        badge.TextTrimming=TextTrimming.CharacterEllipsis; badge.Opacity=.82;
        status.Opacity=.84; status.TextAlignment=TextAlignment.Right; status.TextTrimming=TextTrimming.CharacterEllipsis; status.MaxWidth=280;
        Put(bottom,badge,0); Put(bottom,status,0,1);
        networkStrip.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        networkStrip.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var networkHeader=Label("Network drives",13,true);
        networkHeader.VerticalAlignment=VerticalAlignment.Center;
        Put(networkStrip,networkHeader,0);
        Put(networkStrip,new ScrollViewer{Content=networkButtons,HorizontalScrollMode=ScrollMode.Enabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled},0,1);
        Put(root,networkStrip,2); Put(root,surface,3); Put(root,bottom,4);
        foreach(var button in new[]{close,items,largest,rescan,up,browse,explorer,recycle,zoomIn,zoomOut,zoomReset}) WireLight(button,5);
        WireLight(drive,5);
        AutomationProperties.SetName(drive,"Drive"); AutomationProperties.SetName(keyboard,"Items");
        var rowStyle=new Style(typeof(ListViewItem));
        rowStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        keyboard.ItemContainerStyle=rowStyle;
        AutomationProperties.SetName(rescan,"Rescan or cancel");
        
        items.Click+=(_,_)=>OpenItemList();
        largest.Click+=(_,_)=>OpenLargest();
        rescan.Click+=async (_,_)=>{ if(stop!=null) stop.Cancel(); else await ReadDrive(); };
        up.Click+=(_,_)=>GoBack();
        browse.Click+=(_,_)=>{if(selected is {Directory:true} n) Navigate(n);};
        explorer.Click+=(_,_)=>{if(selected is {} n) OpenInExplorer(n);};
        recycle.Click+=async (_,_)=>await RecycleSelected();
        keyboard.ItemClick+=(_,e)=>{if(e.ClickedItem is Node n) OpenListItem(n);}; WireVirtualList();
        root.ActualThemeChanged+=(_,_)=>{ApplyTheme(surface); Render();};
        stage.SizeChanged+=(_,_)=>{stageClip.Rect=new Rect(0,0,Math.Max(0,stage.ActualWidth),Math.Max(0,stage.ActualHeight)); LayoutInspector(); Render(); LayoutLive(true);};
        Closed+=(_,_)=>{closing=true; StopDrawing(); ClearLive(); crumbStory?.Stop(); stop?.Cancel();};
        root.Loaded+=async (_,_)=>{
            if(loaded)return;
            ApplyTheme(surface); BuildDrives(); loaded=true;
            await ReadDrive();
        };
    }
    static TextBlock Label(string text,double size,bool bold=false) => new(){Text=text,FontSize=size,FontWeight=bold?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal};
    static SolidColorBrush Brush(byte r,byte g,byte b)=>new(Color.FromArgb(255,r,g,b));
    static void Put(Grid grid,FrameworkElement e,int row,int col=0){ Grid.SetRow(e,row); Grid.SetColumn(e,col); grid.Children.Add(e); }
    void ApplyTheme(Border surface) {
        var dark=root.ActualTheme==ElementTheme.Dark;
        var contrast=highContrast=new AccessibilitySettings().HighContrast;
        var shell=contrast?settings.GetColorValue(UIColorType.Background):dark?Color.FromArgb(255,28,28,30):Color.FromArgb(255,245,245,247);
        var ink=contrast?settings.GetColorValue(UIColorType.Foreground):dark?Colors.White:Colors.Black;
        chrome.Background=new SolidColorBrush(shell);
        titleDrag.Background=chrome.Background;
        titleCaption.Foreground=new SolidColorBrush(ink); betaCaption.Foreground=titleCaption.Foreground; betaCaption.Opacity=contrast?1:.64;
        var cap=AppWindow.TitleBar;
        cap.ButtonBackgroundColor=Colors.Transparent; cap.ButtonInactiveBackgroundColor=Colors.Transparent;
        cap.ButtonForegroundColor=ink; cap.ButtonInactiveForegroundColor=ink;
        cap.ButtonHoverForegroundColor=ink; cap.ButtonPressedForegroundColor=ink;
        cap.ButtonHoverBackgroundColor=dark?Color.FromArgb(255,55,55,59):Color.FromArgb(255,226,226,229);
        cap.ButtonPressedBackgroundColor=dark?Color.FromArgb(255,68,68,72):Color.FromArgb(255,212,212,216);
        try { accent=new(settings.GetColorValue(UIColorType.Accent)); } catch {}
        if(contrast) {
            neutralA=new(shell); neutralB=neutralA; boundary=new(ink); selection=accent;
            surface.Background=new SolidColorBrush(shell);side.Background=new SolidColorBrush(shell);
        } else {
            surface.Background=dark?Brush(32,32,34):Brush(250,250,251);
            side.Background=dark?Brush(42,42,44):Brush(255,255,255);
            neutralA=dark?Brush(51,54,60):Brush(220,224,230);
            neutralB=dark?Brush(62,66,73):Brush(204,210,218);
            boundary=dark?Brush(38,38,41):Brush(243,243,245);
            selection=dark?Brush(95,96,101):Brush(171,173,180);
            // Shading by size runs from the base tile color toward a heavier one: lighter on dark, darker on light.
            (fileLo,fileHi)=dark?((51,54,60),(64,68,76)):((220,224,230),(206,211,219));
            (dirLo,dirHi)=dark?((62,66,73),(92,98,108)):((204,210,218),(172,179,191));
        }
        tones.Clear();
        surface.BorderBrush=boundary; side.BorderBrush=boundary; address.Background=surface.Background; address.BorderBrush=contrast?boundary:dark?Brush(57,57,60):Brush(220,220,224);
        progressBox.Background=side.Background; progressBox.BorderBrush=contrast?boundary:dark?Brush(58,58,62):Brush(222,222,226);
    }
    // A bigger tile gets a heavier flat tone, so the big things stand out. Tones are cached in 16 steps per kind.
    readonly Dictionary<(bool,int),SolidColorBrush> tones=new();
    (int R,int G,int B) fileLo,fileHi,dirLo,dirHi;
    SolidColorBrush Tone(bool directory,double share) {
        if(highContrast) return directory?neutralB:neutralA;
        int step=(int)Math.Round(Math.Clamp(Math.Sqrt(Math.Max(0,share)/.30),0,1)*16);
        if(tones.TryGetValue((directory,step),out var brush)) return brush;
        var (lo,hi)=directory?(dirLo,dirHi):(fileLo,fileHi);
        double t=step/16d;
        byte Mix(int a,int b)=>(byte)Math.Round(a+(b-a)*t);
        return tones[(directory,step)]=Brush(Mix(lo.R,hi.R),Mix(lo.G,hi.G),Mix(lo.B,hi.B));
    }
    static string ShortName(string? path) {
        if(string.IsNullOrEmpty(path)) return "";
        var trimmed=path.TrimEnd((char)92);
        var name=IOPath.GetFileName(trimmed);
        return string.IsNullOrEmpty(name)?trimmed:name;
    }
    async Task ReadDrive() {
        if(driveIndex<0||closing)return;
        var id=++generation; stop?.Cancel();
        var cts=new CancellationTokenSource(); stop=cts;
        var index=driveIndex;
        var key=KeyFor(index);
        // Only a whole drive has a known total; a folder is a small, unknown part of its drive.
        // A network share's free space belongs to the whole volume behind it, so the used total can't be compared with what the scan counts.
        bool driveRoot=key!=null && !IsNetwork(key) && IOPath.GetPathRoot(key) is {} rootPath && string.Equals(rootPath,key,StringComparison.OrdinalIgnoreCase);
        scanned=null; where=null; selected=null; backHistory.Clear(); largestFiles=new(); showingLargest=false; ShowSide(false,false); ResetView(); Render();
        items.IsEnabled=false; largest.IsEnabled=false; up.IsEnabled=false;
        rescan.Content=key!=null?"Cancel":"Rescan"; rescan.IsEnabled=key!=null;
        center.Visibility=key!=null?Visibility.Collapsed:Visibility.Visible;
        centerName.Text="Scanning"; centerSize.Text="";
        SetAddress(null,key??"All drives"); badge.Text=key==null?"Reading drive space.":"Scanning files and folders.";
        var localDrives=drives.Where(d=>IsLocalTarget(d.Key)).ToArray();
        var networkScan=key!=null&&IsNetwork(key);
        SetMeter(key==null?localDrives.Select(x=>x.Key):networkScan?[]:[IOPath.GetPathRoot(key)!]);
        if(networkScan)meter.Text="Network drive";
        UpdateNetworkStrip(key==null);
        long target=driveRoot?usedBytes:0;
        StartLive(key!=null,target);
        ShowProgress(key!=null,key,0,0,target);
        try {
            Node result; List<Node> biggest=new();
            if(key==null) result=await Task.Run(()=>MakeOverview(localDrives),cts.Token);
            else (result,biggest)=await Task.Run(()=>{
                if(networkScan && !Directory.Exists(key))throw new IOException("Network drive unavailable.");
                var tree=Scanner.Scan(key,cts.Token,
                    (files,bytes)=>DispatcherQueue.TryEnqueue(()=>{
                        if(id==generation&&!closing){ ShowProgress(true,key,files,bytes,target); LiveBytes(bytes); }
                    }),
                    item=>DispatcherQueue.TryEnqueue(()=>{ if(id==generation&&!closing) LiveTop(item); }));
                if(driveRoot) AddUncounted(tree,target);
                return (tree,Scanner.Largest(tree,50));
            },cts.Token);
            if(closing||id!=generation)return;
            cts.Token.ThrowIfCancellationRequested();
            scanned=result; where=result; largestFiles=biggest; scannedAt=DateTime.Now;
            FinishScan(result.Synthetic?"Choose a drive":result.Skipped>0?$"{result.Skipped:N0} skipped":"");
            ToolTipService.SetToolTip(badge,result.Synthetic?null:
                "Restricted, linked, and online-only items were skipped. Sizes are logical, not allocated disk space.");
            FinishLive();
            if(report!=null && fixture!=null) {
                await Task.Delay(400);
                bool lit=false;
                if(!closing&&id==generation) {
                    var probe=new ContentDialog{Title="Test",CloseButtonText="Close",XamlRoot=root.XamlRoot};
                    var opened=new TaskCompletionSource();
                    LightDialog(probe); probe.Opened+=(_,_)=>opened.TrySetResult();
                    var shown=probe.ShowAsync().AsTask();
                    await Task.WhenAny(opened.Task,Task.Delay(5000)); await Task.Delay(600);
                    lit=dialogLight!=null; probe.Hide(); await Task.WhenAny(shown,Task.Delay(3000));
                    lit&=dialogLight==null;
                }
                // Right-click menu on a file tile: the right items, recycle matching the safety gate, edge light attached and removed.
                bool menuOk=false;
                if(!closing&&id==generation&&result.Children.FirstOrDefault(c=>c.Name=="a.dat") is {} file) {
                    var card=tiles.FirstOrDefault(kv=>ReferenceEquals(kv.Value.Item,file)).Key;
                    var menu=OpenTileMenu((FrameworkElement?)card??stage,file,null,null);
                    if(menu!=null) {
                        var shownMenu=new TaskCompletionSource(); menu.Opened+=(_,_)=>shownMenu.TrySetResult();
                        await Task.WhenAny(shownMenu.Task,Task.Delay(5000)); await Task.Delay(600);
                        var names=menu.Items.OfType<MenuFlyoutItem>().Select(i=>i.Text).ToArray();
                        menuOk=menuLight!=null && names.SequenceEqual(["Open file","Details","Show in Explorer","Copy path","Move to Recycle Bin"])
                            && menu.Items.OfType<MenuFlyoutItem>().Last().IsEnabled==Recycle.CanRecycle(file);
                        File.WriteAllText(report+".menu","open"); await Task.Delay(1500);
                        menu.Hide(); await Task.Delay(400); menuOk&=menuLight==null;
                    }
                    ShowDrop(true); dropLight?.PointAt(new Point(260,90),false);
                    File.WriteAllText(report+".drop","open"); await Task.Delay(1500);
                    ShowDrop(false); await Task.Delay(300);
                }
                if(!closing&&id==generation) WriteSmoke(result,lit&&menuOk);
            }
        } catch(OperationCanceledException) { if(!closing&&id==generation) { ClearLive(); FinishScan("Scan cancelled. Select Rescan to try again."); } }
        catch(Exception e) { if(!closing&&id==generation) { ClearLive(); FinishScan("Scan couldn't finish. Check the drive and select Rescan."); if(report!=null)File.WriteAllText(report,e.ToString()); } }
        finally { if(id==generation)stop=null; cts.Dispose(); }
    }
    void FinishScan(string message) {
        center.Visibility=Visibility.Visible;ShowProgress(false,null,0,0,0);
        badge.Text=message;items.IsEnabled=where!=null;largest.IsEnabled=largestFiles.Count>0;rescan.Content="Rescan";rescan.IsEnabled=true;up.IsEnabled=false;
        if(where==null){centerName.Text="No scan";centerSize.Text="";}
    }
    void ShowProgress(bool visible,string? key,long files,long bytes,long target) {
        progressBox.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        if(!visible)return;
        scanTitle.Text=fixture!=null?"Scanning test folder":$"Scanning {ShortName(key)}";
        if(target>0) {
            scanBar.IsIndeterminate=false;
            scanBar.Value=Math.Min(100,100d*bytes/target);
            scanDetail.Text=$"{Scanner.Size(bytes)} of {Scanner.Size(target)} counted\n{files:N0} files";
        } else {
            scanBar.IsIndeterminate=true;
            scanDetail.Text=$"{Scanner.Size(bytes)} counted\n{files:N0} files";
        }
        badge.Text="Scanning files and folders.";
    }
    // Windows reports more used space than the scan could read: restricted and system areas,
    // restore points and file system overhead. One tile keeps the map honest about it.
    static void AddUncounted(Node tree,long used) {
        long gap=used-tree.Bytes;
        if(used<=0 || gap<Math.Max(256L<<20,used/200)) return;
        var n=new Node("Not counted",tree.Path,false,tree){Bytes=gap,Uncounted=true};
        int i=tree.Children.FindIndex(c=>c.Bytes<gap);
        tree.Children.Insert(i<0?tree.Children.Count:i,n);
        tree.Bytes+=gap;
    }
    void UpdateNetworkStrip(bool show) {
        networkButtons.Children.Clear();
        if(show) foreach(var entry in drives) {
            if(new DriveInfo(entry.Key).DriveType!=DriveType.Network)continue;
            var name=Label(entry.Label,14);
            var marker=Label("Network",12);
            marker.Opacity=.78;
            name.VerticalAlignment=marker.VerticalAlignment=VerticalAlignment.Center;
            var label=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            label.Children.Add(name); label.Children.Add(marker);
            var btn=new Button{Content=label};
            AutomationProperties.SetName(btn,entry.Label+", network drive");
            btn.Click+=async (_,_)=>{
                int index=drives.FindIndex(d=>string.Equals(d.Key,entry.Key,StringComparison.OrdinalIgnoreCase));
                if(index>=0)await SelectDrive(index);
            };
            WireLight(btn,5);
            networkButtons.Children.Add(btn);
        }
        networkStrip.Visibility=networkButtons.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    Node MakeOverview(IEnumerable<(string Key,string Label)> localDrives) {
        var all=new Node("All drives","",true){Synthetic=true};
        foreach(var spec in localDrives) { try {
            var d=new DriveInfo(spec.Key); if(!d.IsReady)continue;
            var n=new Node(spec.Label,d.Name,true,all){Bytes=d.TotalSize,Synthetic=true};
            n.Children.Add(new Node("Used",d.Name,false,n){Bytes=d.TotalSize-d.TotalFreeSpace,Synthetic=true});
            n.Children.Add(new Node("Free",d.Name,false,n){Bytes=d.TotalFreeSpace,Synthetic=true});
            all.Children.Add(n);all.Bytes+=n.Bytes;
        }catch(IOException){} }
        return all;
    }
    void SetMeter(IEnumerable<string> roots) {
        long total=0,free=0;
        foreach(var key in roots) if(Space(key,out var t,out var f)) { total+=t; free+=f; }
        usedBytes=total-free;
        meter.Text=total>0?$"{Scanner.Size(total-free)} used  ·  {Scanner.Size(free)} free":"Drive space unavailable";
        usage.Value=total>0?100d*(total-free)/total:0;
    }
    void Navigate(Node n,bool remember=true) {
        if(n.Synthetic && n.Parent!=null) {
            var i=drives.FindIndex(x=>x.Key==n.Path);
            if(i>=0)_=SelectDrive(i);
            return;
        }
        if(!n.Directory||ReferenceEquals(where,n))return;
        if(remember&&where!=null)backHistory.Push(where); selected=null;where=n;ShowSide(false);ResetView();Render(true);
    }
    void OpenItemList() {
        if(where==null)return;
        if(!where.Synthetic) Inspect(where);
        else {selected=null;title.Text="All drives";path.Text="";details.Text="Select a drive to open its map.";ShowActions(false);ShowSide(true);}
        LoadKeyboard();
    }
    void OpenLargest() {
        if(scanned==null||largestFiles.Count==0)return;
        selected=null; RefreshEdges();
        title.Text="Largest files";
        path.Text=fixture==null?scanned.Path:"Test folder";
        details.Text=$"The {largestFiles.Count} biggest files in this scan. Select one to show it on the map.";
        ShowActions(false);
        LoadKeyboard(largestFiles,"Biggest first");
        ShowSide(true);
    }
    void OpenListItem(Node n) {
        if(n.Synthetic) Navigate(n);
        else if(showingLargest && n.Parent is {} folder) { if(!ReferenceEquals(where,folder)) Navigate(folder); Inspect(n); }
        else Inspect(n);
    }
    void ShowActions(bool visible) {
        var v=visible?Visibility.Visible:Visibility.Collapsed;
        browse.Visibility=v; explorer.Visibility=v; recycle.Visibility=v;
    }
    void Inspect(Node n) {
        if(n.Synthetic) { if(n.Parent!=null) Navigate(n); return;}
        selected=n;
        if(n.Uncounted) {
            title.Text="Not counted"; path.Text=n.Path;
            details.Text=$"About {Scanner.Size(n.Bytes)}\nWindows reports this space as used, but Disk Map couldn't read it. It is usually system files, restricted folders, restore points and file system overhead. Disk Map leaves it alone.";
            ShowActions(false); RefreshEdges(); ShowSide(true); return;
        }
        ShowActions(true);
        title.Text=n==scanned ? (fixture==null ? n.Name.TrimEnd((char)92) : "Test folder") : n.Name;
        path.Text=n.Path;
        string date="";
        try {date=File.GetLastWriteTime(n.Path).ToString("g");} catch {}
        details.Text=$"{(n.Directory?"Folder":"File")}  ·  {Scanner.Size(n.Bytes)}"+
            (n.Directory?$"\n{n.Files:N0} files counted":"")+
            (date.Length>0?$"\nModified {date}":"")+(n.Skipped>0?$"\n{n.Skipped:N0} items skipped":"");
        browse.Visibility=n.Directory?Visibility.Visible:Visibility.Collapsed;
        explorer.IsEnabled=!n.Synthetic;recycle.IsEnabled=Recycle.CanRecycle(n);
        ToolTipService.SetToolTip(recycle,recycle.IsEnabled?null:IsNetwork(n.Path)?"Disk Map doesn't change files on network drives.":"This location can't be recycled by Disk Map.");
        RefreshEdges();ShowSide(true);
    }
    double zoom=1, goal=1, originX, originY, anchorX, anchorY, panel;
    double startZoom, startPanel;
    long zoomTime, panelTime;
    bool drawing, highContrast;
    uint? grab;
    Point last, mouse;
    bool overMap;
    int gesture;
    double Left => 9+(side.Width+5)*panel;
    double W => Math.Max(1, stage.ActualWidth-Left-9);
    double H => Math.Max(1, stage.ActualHeight-18);
    static double Ease(long start,double ms) {
        double t=Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds/ms,0,1);
        return 1-Math.Pow(1-t,3);
    }
    void FrameSoon() {
        if(!settings.AnimationsEnabled) { Frame(null,null!); return; }
        if(drawing)return;
        drawing=true;
        CompositionTarget.Rendering+=Frame;
    }
    void Frame(object? sender,object e) {
        double end=openSide?1:0;
        double a=settings.AnimationsEnabled?Ease(panelTime,215):1;
        panel=a==1?end:startPanel+(end-startPanel)*a;
        LayoutInspector();
        if(zoom!=goal) {
            double b=settings.AnimationsEnabled?Ease(zoomTime,180):1;
            double next=b==1?goal:startZoom*Math.Pow(goal/startZoom,b);
            // Keep the same world coordinate at the pointer for every frame.
            originX=anchorX-(anchorX-originX)*next/zoom;
            originY=anchorY-(anchorY-originY)*next/zoom;
            zoom=next;
        }
        Paint();
        if(closing || (panel==end && zoom==goal)) StopDrawing();
    }
    void StopDrawing() {
        if(drawing) CompositionTarget.Rendering-=Frame;
        drawing=false;
    }
    void LayoutInspector() {
        side.Width=Math.Min(304,Math.Max(0,stage.ActualWidth-94));
        slide.X=(panel-1)*(side.Width+5);
        side.Visibility=panel>0||openSide?Visibility.Visible:Visibility.Collapsed;
        side.Opacity=1;
        center.Margin=new Thickness(Left,0,0,0);
    }
    void ShowSide(bool visible,bool animate=true) {
        openSide=visible;
        startPanel=panel;
        panelTime=Stopwatch.GetTimestamp();
        if(!animate || !settings.AnimationsEnabled) {
            panel=visible?1:0;
            LayoutInspector(); Paint();
        } else FrameSoon();
    }
    void ResetView() {
        gesture++;
        zoom=goal=1;originX=originY=0;
        if(grab!=null){grab=null;mapHost.ReleasePointerCaptures();}
    }
    void ZoomTo(double value,Point? point=null) {
        if(where==null||where.Bytes==0)return;
        gesture++;
        var p=point??new Point(Left+W/2,9+H/2);
        anchorX=Math.Clamp((p.X-Left)/W,0,1);
        anchorY=Math.Clamp((p.Y-9)/H,0,1);
        startZoom=zoom; goal=Math.Clamp(value,1,128);
        zoomTime=Stopwatch.GetTimestamp();
        FrameSoon();
    }
    void Pan(Point p) {
        originX+=(p.X-last.X)/W; originY+=(p.Y-last.Y)/H;
        last=p;
        anchorX=(p.X-Left)/W; anchorY=(p.Y-9)/H;
        Paint();
    }
    void WireMap() {
        mapHost.Background=new SolidColorBrush(Colors.Transparent);
        mapHost.PointerWheelChanged+=(_,e)=>{
            var pt=e.GetCurrentPoint(mapHost);
            if(pt.Properties.IsHorizontalMouseWheel || where==null)return;
            e.Handled=true;
            double factor=Math.Pow(1.22,pt.Properties.MouseWheelDelta/120d);
            ZoomTo(goal*factor,pt.Position);
        };
        mapHost.PointerPressed+=(_,e)=>{
            var pt=e.GetCurrentPoint(mapHost);
            if(!pt.Properties.IsMiddleButtonPressed || where==null)return;
            if(!mapHost.CapturePointer(e.Pointer))return;
            gesture++; grab=e.Pointer.PointerId;last=pt.Position;
            goal=zoom; e.Handled=true;
        };
        mapHost.PointerMoved+=(_,e)=>{
            var pt=e.GetCurrentPoint(mapHost);
            mouse=pt.Position;overMap=true;
            if(grab==e.Pointer.PointerId && pt.Properties.IsMiddleButtonPressed) {
                Pan(mouse);e.Handled=true;
            } else Highlight();
        };
        mapHost.PointerExited+=(_,_)=>{overMap=false;Highlight();};
        mapHost.PointerReleased+=(_,e)=>{
            if(grab!=e.Pointer.PointerId || e.GetCurrentPoint(mapHost).Properties.IsMiddleButtonPressed)return;
            grab=null;mapHost.ReleasePointerCapture(e.Pointer);e.Handled=true;Highlight();
        };
        mapHost.PointerCanceled+=(_,_)=>grab=null;
        mapHost.PointerCaptureLost+=(_,e)=>{if(grab==e.Pointer.PointerId)grab=null;};
        zoomIn.Click+=(_,_)=>ZoomTo(goal*1.25);
        zoomOut.Click+=(_,_)=>ZoomTo(goal/1.25);
        zoomReset.Click+=(_,_)=>ZoomTo(1);
        zoomReset.Width=76;
        foreach(var (b,name) in new[]{(zoomIn,"Zoom in"),(zoomOut,"Zoom out"),(zoomReset,"Fit map")}) {
            AutomationProperties.SetName(b,name);
            ToolTipService.SetToolTip(b,name+" · Scroll to zoom, hold the wheel and drag to pan");
        }
    }
    sealed record Cell(Border Card,Border Edge,StackPanel Label,TextBlock Name,TextBlock Size) { public RevealEdge? Light {get;set;} }
    readonly Dictionary<(int,int),Cell> visible=new();
    readonly HashSet<(int,int)> onScreen=new();
    long[] prefix=[0];
    int count;
    double aspect;
    void Render(bool motion=false) {
        gesture++;
        if(finishing) { finishing=false; ClearLive(); chart.Opacity=1; }
        foreach(var cell in visible.Values)cell.Light?.Remove();
        visible.Clear(); chart.Children.Clear(); tiles.Clear();
        count=0;
        if(where!=null) {
            centerName.Text="No sized items";centerSize.Text="Browse items to view empty files and folders.";
            center.Visibility=where.Bytes==0?Visibility.Visible:Visibility.Collapsed;
            SetAddress(where);
            
            up.IsEnabled=backHistory.Count>0;
            keyboardNodes.Clear();keyboardNodes.AddRange(where.Children);
            count=keyboardNodes.FindLastIndex(n=>n.Bytes>0)+1;
            prefix=new long[count+1];
            for(int i=0;i<count;i++)prefix[i+1]=prefix[i]+keyboardNodes[i].Bytes;
            aspect=Math.Max(.1,(stage.ActualWidth-18)/H);
        }
        Paint();
        UpdateStatus();
        mapStory?.Stop();
        if(motion && settings.AnimationsEnabled) {
            mapStory=Tween(chart,"Opacity",.22,1,175);mapStory.Begin();
        }
    }
    void Paint() {
        originX=Math.Clamp(originX,1-zoom,0);
        originY=Math.Clamp(originY,1-zoom,0);
        var percent=$"{zoom*100:0}%";
        if(!Equals(zoomReset.Content,percent))zoomReset.Content=percent;
        zoomOut.IsEnabled=zoomReset.IsEnabled=count>0&&goal>1;
        zoomIn.IsEnabled=count>0&&goal<128;
        onScreen.Clear();
        if(count>0&&where!=null&&W>2&&H>2) Project(0,count,0,0,1,1);
        foreach(var key in visible.Keys.Where(k=>!onScreen.Contains(k)).ToArray()) {
            var c=visible[key];c.Light?.Remove();tiles.Remove(c.Card);chart.Children.Remove(c.Card);visible.Remove(key);
        }
        Highlight();
    }
    // Split on cumulative byte weights. Bounds in map space never depend on the camera.
    void Project(int lo,int hi,double x,double y,double w,double h) {
        double left=Left+(originX+x*zoom)*W,top=9+(originY+y*zoom)*H;
        double width=w*zoom*W,height=h*zoom*H;
        double l=Math.Max(Left,left),t=Math.Max(9,top);
        double r=Math.Min(Left+W,left+width),b=Math.Min(9+H,top+height);
        if(r<=l||b<=t)return;
        long bytes=prefix[hi]-prefix[lo];
        if(bytes<=0)return;
        if(hi-lo>1 && width*height>(count<=10?2300:Math.Max(2300,W*H/150)) && Math.Min(width,height)>10) {
            long half=prefix[lo]+bytes/2;
            int mid=Array.BinarySearch(prefix,lo+1,hi-lo-1,half);
            if(mid<0)mid=~mid;
            mid=Math.Min(hi-1,mid);
            if(mid>lo+1 && half-prefix[mid-1]<prefix[mid]-half)mid--;
            double ratio=(prefix[mid]-prefix[lo])/(double)bytes;
                        bool horizontal=w*aspect>=h;
            if(count<=10) {
                const double labelWidth=124, labelHeight=54;
                // Budget labels in the available rows or columns, so a sparse map never wastes
                // an otherwise readable corner on a sliver. Numbers still reflect actual bytes.
                int first=mid-lo,second=hi-mid;
                (int,int) Units(bool across) {
                    int lanes=Math.Max(1,(int)Math.Floor(across?height/labelHeight:width/labelWidth));
                    return ((first+lanes-1)/lanes,(second+lanes-1)/lanes);
                }
                bool Fits(bool across,(int a,int b) units)=>(across?width:height)>=(units.a+units.b)*(across?labelWidth:labelHeight);
                var need=Units(horizontal);var other=Units(!horizontal);
                if(!Fits(horizontal,need)&&Fits(!horizontal,other)){horizontal=!horizontal;need=other;}
                ratio=ReadableSplit(ratio,horizontal?width:height,need.Item1,need.Item2,horizontal?labelWidth:labelHeight);
            }
            if(horizontal) {
                Project(lo,mid,x,y,w*ratio,h);
                Project(mid,hi,x+w*ratio,y,w*(1-ratio),h);
            } else {
                Project(lo,mid,x,y,w,h*ratio);
                Project(mid,hi,x,y+h*ratio,w,h*(1-ratio));
            }
            return;
        }
        var key=(lo,hi);
        double gap=Math.Min(1.75,Math.Min(width,height)*.15);
        if(r-l<=gap*2+1||b-t<=gap*2+1)return;
        onScreen.Add(key);
        if(!visible.TryGetValue(key,out var c)) {
            var n=hi==lo+1?keyboardNodes[lo]:null;
            visible[key]=c=CreateCell(n,bytes,lo,hi);
        }
        var card=c.Card;
        Canvas.SetLeft(card,l+gap);Canvas.SetTop(card,t+gap);
        card.Width=r-l-2*gap;card.Height=b-t-2*gap;
        bool named=card.Width>=66&&card.Height>=36;
        c.Label.Visibility=named?Visibility.Visible:Visibility.Collapsed;
                c.Size.Visibility=card.Height>=50?Visibility.Visible:Visibility.Collapsed;
        c.Label.Margin=card.Width<120||card.Height<64?new Thickness(6,3,6,5):new Thickness(12,4,10,10);
        c.Name.FontSize=card.Width>=220&&card.Height>=120?17:13;
        card.IsTabStop=named;
    }
    void Highlight() {
        if(highContrast)return;
        bool on=overMap&&grab==null&&!finishing, animate=settings.AnimationsEnabled;
        foreach(var t in live) {
            double dx=mouse.X-t.X,dy=mouse.Y-t.Y;
            if(on&&t.O>.05&&dx>=-55&&dy>=-55&&dx<t.W+55&&dy<t.H+55)
                (t.Light??=new RevealEdge(t.Card,7,55,205)).PointAt(new Point(dx,dy),animate);
            else t.Light?.Light(false,animate);
        }
        foreach(var c in visible.Values) {
            double dx=mouse.X-Canvas.GetLeft(c.Card),dy=mouse.Y-Canvas.GetTop(c.Card);
            if(on&&dx>=-55&&dy>=-55&&dx<c.Card.Width+55&&dy<c.Card.Height+55)
                (c.Light??=new RevealEdge(c.Card,7,55,205)).PointAt(new Point(dx,dy),animate);
            else c.Light?.Light(false,animate);
        }
    }
    Cell CreateCell(Node? n,long bytes,int lo,int hi) {
        string name=n?.Name??$"{hi-lo:N0} items";
        string size=Scanner.Size(bytes);
        double share=where is {Bytes:>0}?100d*bytes/where.Bytes:0;
        string percent=share<1?"<1%":$"{share:0}%";
        // Folders get the lighter tone so the map shows what can be opened; files and groups share the darker one.
        var card=new Border{CornerRadius=new CornerRadius(7),Background=Tone(n is {Directory:true},share/100),UseSystemFocusVisuals=true};
        var surface=new Grid();
        var edge=new Border{CornerRadius=card.CornerRadius,BorderThickness=new Thickness(2),BorderBrush=accent,Opacity=0,IsHitTestVisible=false};
        if(settings.AnimationsEnabled&&!highContrast)edge.OpacityTransition=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(110)};
        var label=new StackPanel{Spacing=2,Margin=new Thickness(12,4,10,10),VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
        var tb=Label(name,14,true);tb.TextTrimming=TextTrimming.CharacterEllipsis;
        var amount=Label($"{size}  ·  {percent}",13); amount.Opacity=.84;amount.TextTrimming=TextTrimming.CharacterEllipsis;
        label.Children.Add(tb);label.Children.Add(amount);
        surface.Children.Add(label);surface.Children.Add(edge);card.Child=surface;
        string kind=n==null?"Group":n.Uncounted?"Not counted":n.Directory?"Folder":"File";
        AutomationProperties.SetName(card,$"{kind}: {name}, {size}, {percent}");
        ToolTipService.SetToolTip(card,$"{name}  ·  {size}  ·  {percent}\n{kind}"+(n==null?"  ·  Click to zoom in":""));
        chart.Children.Add(card);
        
        var cell=new Cell(card,edge,label,tb,amount);
        void Expand() {
            if(zoom>=128){OpenItemList();if(lo<keyboard.Items.Count)keyboard.ScrollIntoView(keyboard.Items[lo]);return;}
            ZoomTo(goal*2.5,new Point(Canvas.GetLeft(card)+card.Width/2,Canvas.GetTop(card)+card.Height/2));
        }
        card.PointerEntered+=(_,_)=>edge.Opacity=n!=null&&ReferenceEquals(n,selected)?1:.28;
        card.PointerExited+=(_,_)=>edge.Opacity=n!=null&&ReferenceEquals(n,selected)?1:0;
        card.GotFocus+=(_,_)=>edge.Opacity=1;
        card.LostFocus+=(_,_)=>edge.Opacity=n!=null&&ReferenceEquals(n,selected)?1:0;
        card.ContextRequested+=(_,e)=>ShowTileMenu(card,n,n==null?Expand:null,e);
        if(n==null) {
            card.Tapped+=(_,e)=>{if(grab==null)Expand();e.Handled=true;};
            card.KeyDown+=(_,e)=>{if(e.Key==Windows.System.VirtualKey.Enter){Expand();e.Handled=true;}};
            return cell;
        }
        tiles.Add(card,(edge,n));
        void Select(){Inspect(n);LoadKeyboard();}
        card.Tapped+=async (_,e)=>{
            e.Handled=true;
            if(grab!=null)return;
            int ticket=++gesture;
            if(n.Directory&&!openSide)await Task.Delay(210);
            if(!closing&&ticket==gesture&&tiles.ContainsKey(card))Select();
        };
        card.DoubleTapped+=(_,e)=>{if(n.Directory&&grab==null)Navigate(n);e.Handled=true;};
        card.KeyDown+=(_,e)=>{if(e.Key==Windows.System.VirtualKey.Space){Select();e.Handled=true;}else if(e.Key==Windows.System.VirtualKey.Enter){if(n.Directory)Navigate(n);else Select();e.Handled=true;}};
        Refresh(card);return cell;
    }
    static Storyboard Tween(DependencyObject target,string property,double from,double to,int ms) {
        var story=new Storyboard();
        var a=new DoubleAnimation(){From=from,To=to,Duration=new Duration(TimeSpan.FromMilliseconds(ms)),EnableDependentAnimation=true,EasingFunction=new CubicEase(){EasingMode=EasingMode.EaseOut}};
        Storyboard.SetTarget(a,target);Storyboard.SetTargetProperty(a,property);story.Children.Add(a);
        return story;
    }
    // Panels and dialogs: a wider light than buttons, fed by every move over the host so it reaches past the edge
    // and keeps working over child controls that handle the pointer themselves.
    RevealEdge WirePanelLight(UIElement host,FrameworkElement panel,float corner) {
        var light=new RevealEdge(panel,corner,110,205,()=>!highContrast);
        host.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,e)=>light.PointAt(e.GetCurrentPoint(panel).Position,settings.AnimationsEnabled)),true);
        host.PointerExited+=(_,_)=>light.Light(false,settings.AnimationsEnabled);
        return light;
    }
    RevealEdge? dialogLight;
    void LightDialog(ContentDialog dlg) {
        bool open=false;
        // Opened can fire before the dialog's frame is in the visual tree, so try again for a few frames.
        async void Attach() {
            for(int i=0;i<20&&open&&dialogLight==null;i++) {
                if(FindNamed(dlg,"BackgroundElement") is {} box) {
                    float corner=box is Border b?(float)b.CornerRadius.TopLeft:8;
                    dialogLight=WirePanelLight(dlg,box,corner); return;
                }
                await Task.Delay(25);
            }
        }
        dlg.Opened+=(_,_)=>{open=true;Attach();};
        dlg.Closing+=(_,_)=>{open=false;dialogLight?.Remove();dialogLight=null;};
    }
    static FrameworkElement? FindNamed(DependencyObject parent,string name) {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is FrameworkElement { Name: var n } f && n==name) return f;
            if(FindNamed(child,name) is {} hit) return hit;
        }
        return null;
    }
    RevealEdge WireLight(FrameworkElement element,float corner) {
        var light=new RevealEdge(element,corner,55,180,()=>!highContrast);
        element.PointerMoved+=(_,e)=>light.PointAt(e.GetCurrentPoint(element).Position,settings.AnimationsEnabled);
        element.PointerExited+=(_,_)=>light.Light(false,settings.AnimationsEnabled);
        return light;
    }
    void LoadKeyboard() => LoadKeyboard(keyboardNodes,"In this folder");
    void LoadKeyboard(IReadOnlyList<Node> nodes,string heading){
        showingLargest=!ReferenceEquals(nodes,keyboardNodes);
        listLabel.Text=heading;
        keyboard.ItemsSource=null;
        keyboard.ItemsSource=nodes;
    }
    void WireVirtualList() {
        keyboard.ItemTemplate=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid ColumnSpacing="12" AutomationProperties.Name="{Binding AccessibleName}">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <TextBlock Text="{Binding Name}" FontSize="13" TextTrimming="CharacterEllipsis" VerticalAlignment="Center" />
                    <TextBlock Grid.Column="1" Text="{Binding SizeText}" FontSize="13" Opacity=".84" VerticalAlignment="Center" />
                </Grid>
            </DataTemplate>
            """);
        keyboard.ContextRequested+=(_,e)=>{
            for(var el=e.OriginalSource as DependencyObject;el!=null&&el!=keyboard;el=VisualTreeHelper.GetParent(el)){
                if(el is FrameworkElement {DataContext:Node node} row){ShowTileMenu(row,node,null,e);break;}
            }
        };
    }
    void RefreshEdges(){foreach(var card in tiles.Keys)Refresh(card);}
    void Refresh(Border card){if(!tiles.TryGetValue(card,out var t))return; t.Edge.Opacity=ReferenceEquals(t.Item,selected)?1:0;}
    void OpenInExplorer(Node n) {
        try {
            var p=new ProcessStartInfo("explorer.exe"){UseShellExecute=false};
            if(!n.Directory)p.ArgumentList.Add("/select,"+n.Path); else p.ArgumentList.Add(n.Path);
            Process.Start(p);
        } catch {badge.Text="Explorer couldn't open this item.";}
    }
    async Task RecycleSelected() {
        var n=selected;
        if(n==null||!Recycle.CanRecycle(n))return;
        var dlg=new ContentDialog(){Title="Move to Recycle Bin?",Content=new TextBlock(){Text=$"{n.Path}\n{Scanner.Size(n.Bytes)}",TextWrapping=TextWrapping.Wrap},PrimaryButtonText="Move to Recycle Bin",CloseButtonText="Cancel",DefaultButton=ContentDialogButton.Close,XamlRoot=root.XamlRoot};
        LightDialog(dlg);
        var choice=await dlg.ShowAsync();
        if(choice!=ContentDialogResult.Primary||!ReferenceEquals(n,selected))return;
        try {
            if(!Recycle.Move(n,WinRT.Interop.WindowNative.GetWindowHandle(this))) { badge.Text="Windows didn't confirm a recycle operation. Disk Map won't try a permanent deletion."; return; }
            var parent=n.Parent;
            if(parent!=null){
                parent.Children.Remove(n);
                for(var x=parent;x!=null;x=x.Parent){ x.Bytes-=n.Bytes;x.Files-=n.Files; }
            }
            largestFiles.RemoveAll(f=>{for(var x=f;x!=null;x=x.Parent) if(ReferenceEquals(x,n)) return true; return false;});
            largest.IsEnabled=largestFiles.Count>0;
            recycledBytes+=n.Bytes;
            selected=null;ShowSide(false);Render();
            SetMeter([IOPath.GetPathRoot(n.Path)!]);badge.Text=$"Moved {n.Name} to the Recycle Bin. Rescan to refresh the full map.";
        } catch { badge.Text="This item couldn't be moved to the Recycle Bin. Nothing else was attempted."; }
    }
    void WriteSmoke(Node test,bool dialogLit) {
        try {
            var expected=IOPath.GetFullPath(IOPath.Combine(AppContext.BaseDirectory,"..","..","..","..","fixture")); if(!string.Equals(expected,test.Path,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Not the isolated build fixture."); var before=tiles.Count;
            var folder=test.Children.Single(x=>x.Name=="sub");
            Inspect(folder); bool inspector=openSide && title.Text=="sub" && side.HorizontalAlignment==HorizontalAlignment.Left;
            Navigate(folder); bool zoom=where==folder&&tiles.Count>0;
            Navigate(test);
            // Bottom line shows the view's size, file count and scan time; bigger tiles get heavier flat tones; network helpers read paths right.
            bool statusOk=status.Text=="109 B  \u00B7  3 files" && ToolTipService.GetToolTip(status) is string footer && footer.Contains("Scanned");
            bool toneOk=highContrast || (Tone(true,.3).Color!=Tone(true,0).Color && Tone(false,.3).Color!=Tone(false,0).Color && ReferenceEquals(Tone(true,.3),Tone(true,.9)));
            var mapped=DriveInfo.GetDrives().Where(IsMappedDrive).Select(d=>d.Name).ToArray();
            UpdateNetworkStrip(true);
            var stripContent=networkButtons.Children.OfType<Button>()
                .Select(b=>((StackPanel)b.Content).Children.OfType<TextBlock>().Select(t=>t.Text).ToArray()).ToArray();
            var stripLabels=stripContent.Select(t=>t[0]).ToArray();
            bool overviewOk=mapped.All(k=>stripLabels.Contains(drives.Single(d=>d.Key==k).Label))
                && !MakeOverview(drives.Where(d=>IsLocalTarget(d.Key))).Children.Any(n=>mapped.Contains(n.Path));
            UpdateNetworkStrip(false);
            bool localOk=overviewOk && IsLocalTarget(test.Path) && mapped.All(k=>drives.Any(d=>d.Key==k && d.Label.EndsWith($"({k[..2]})"))) &&
                mapped.All(k=>!Recycle.CanRecycle(new Node("probe",IOPath.Combine(k,"probe"),false,new Node(k,k,true)){Bytes=1})) &&
                !IsLocalTarget(@"\\server\share") && !IsLocalTarget(@"\\?\UNC\server\share");
            Navigate(folder);
            bool crumbsOk=crumbNodes.Count==2 && ReferenceEquals(crumbNodes[0],test) && ReferenceEquals(crumbNodes[1],folder);
            bool pathCopyOk=ShowFullPath(false) && fullPathText.IsReadOnly &&
                fullPathText.Text==folder.Path && fullPathText.SelectionLength==folder.Path.Length &&
                breadcrumbs.Visibility==Visibility.Collapsed;
            HideFullPath();
            pathCopyOk &= fullPathText.Visibility==Visibility.Collapsed && breadcrumbs.Visibility==Visibility.Visible &&
                root.KeyboardAccelerators.Any(k=>k.Key==Windows.System.VirtualKey.L && k.Modifiers==Windows.System.VirtualKeyModifiers.Control);
            GoToCrumb(0);
            crumbsOk &= ReferenceEquals(where,test)&&crumbNodes.Count==1;
            bool readableOk=Math.Abs(ReadableSplit(.99,600,1,1,94)-(1-94d/600))<.00001 &&
                ReadableSplit(.99,120,1,1,94)==.99 && ReadableSplit(.5,600,1,1,94)==.5;
            var menuRows=CreateDriveMenu().Items.OfType<RadioMenuFlyoutItem>().Select(row=>row.Text).ToArray();
            bool markersOk=stripContent.All(t=>t.Length==2 && t[1]=="Network")
                && drives.Select((d,i)=>menuRows[i]==d.Label+(mapped.Contains(d.Key)?" · Network":"")).All(x=>x);
            bool driveMenuOk=menuRows.Length==drives.Count+2 && drive.Content is Grid && markersOk;
            Navigate(folder); GoBack();
            bool backOk=ReferenceEquals(where,test) &&
                folder.Children.Single(x=>x.Name=="b.dat").Path==IOPath.Combine(folder.Path,"b.dat");
            var item=test.Children.Single(x=>x.Name=="recycle-me.txt");
            bool gate=Recycle.CanRecycle(item)&&!Recycle.CanRecycle(test);
            if(item.Bytes!=67 || File.ReadAllBytes(item.Path).Any(b=>b!=0)) throw new InvalidOperationException("Unexpected fixture bytes."); bool gone=Recycle.Move(item,WinRT.Interop.WindowNative.GetWindowHandle(this))&&!File.Exists(item.Path);
            bool header=ExtendsContentIntoTitleBar && ReferenceEquals(titleDrag.Background,chrome.Background) && titleCaption.FontSize==20 && betaCaption.Text=="Beta" && betaCaption.Opacity>0;
            bool scanUi=progressBox.Visibility==Visibility.Collapsed && Equals(rescan.Content,"Rescan") && !test.Children.Any(c=>c.Uncounted);
            // All three top-level items reached the live map, the finish handed over, and the folder went through the Scan folder path.
            bool liveOk=liveSeen==3 && !finishing && live.Count==0 && chart.Opacity==1 && driveIndex==drives.Count+1 && customFolder==fixture;
            OpenLargest();
            bool big=largestFiles.Count==3 && largestFiles[0].Name=="recycle-me.txt" && showingLargest && keyboard.Items.Count==3 && title.Text=="Largest files";
            var deep=largestFiles.Single(x=>x.Name=="b.dat"); OpenListItem(deep);
            big&=ReferenceEquals(where,folder) && ReferenceEquals(selected,deep) && openSide && showingLargest && title.Text=="b.dat";
            var gapTest=new Node("T:\\","T:\\",true){Bytes=1L<<30}; AddUncounted(gapTest,2L<<30);
            bool gap=gapTest.Children.Count==1 && gapTest.Children[0].Uncounted && gapTest.Bytes==2L<<30 && !Recycle.CanRecycle(gapTest.Children[0]);
            bool ok=test.Files==3 && test.Bytes==109 && before>=3 && inspector && zoom && gate && gone && header && scanUi && big && gap && dialogLit && liveOk && statusOk && toneOk && localOk && crumbsOk && pathCopyOk && readableOk && driveMenuOk && backOk;
            File.WriteAllText(report!, $"{(ok?"PASS":"FAIL")}: bytes={test.Bytes} files={test.Files}, tiles={before}, inspector={inspector}, zoom={zoom}, gate={gate}, recycled={gone}, titlebar={header}, scanUi={scanUi}, largest={big}, uncounted={gap}, dialogAndMenuLight={dialogLit}, live={liveOk}, status={statusOk}, tone={toneOk}, mappedSafety={localOk}, mappedCount={mapped.Length}, overviewNames={overviewOk}, networkMarkers={markersOk}, breadcrumbs={crumbsOk}, pathCopy={pathCopyOk}, readableSplit={readableOk}, driveMenu={driveMenuOk}, backAndPath={backOk}");
        } catch(Exception ex){File.WriteAllText(report!,ex.ToString());}
    }
}