using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using IOPath=System.IO.Path;

namespace DiskMap;

internal sealed partial class MainWindow {
    readonly Border address=new(){CornerRadius=new CornerRadius(5),Padding=new Thickness(8,0,5,0),BorderThickness=new Thickness(1),MinHeight=32,VerticalAlignment=VerticalAlignment.Center};
    readonly BreadcrumbBar breadcrumbs=new(){VerticalAlignment=VerticalAlignment.Center};
    readonly TextBox fullPathText=new(){IsReadOnly=true,IsSpellCheckEnabled=false,MinHeight=30,Visibility=Visibility.Collapsed};
    readonly List<Node> crumbNodes=new();
    readonly Stack<Node> backHistory=new();
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<BreadcrumbBarItem,RevealEdge> crumbEdges=new();
    Microsoft.UI.Xaml.Media.Animation.Storyboard? crumbStory;
    bool crumbLayoutQueued;
    readonly TextBlock driveText=new(){TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    int driveIndex=-1;
    string? customFolder;

    void WireAddressAndDrive() {
                up.Content=new FontIcon{Glyph="\uE72B", FontFamily=new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons"),FontSize=16};
        up.Width=34; up.Height=32; up.Padding=new Thickness(0);
        AutomationProperties.SetName(up,"Back"); ToolTipService.SetToolTip(up,"Back");
        breadcrumbs.SizeChanged+=(_,_)=>QueueCrumbEdges();
        var pathHost=new Grid();
        pathHost.Children.Add(breadcrumbs); pathHost.Children.Add(fullPathText); address.Child=pathHost;
        AutomationProperties.SetName(breadcrumbs,"Folder path");
        AutomationProperties.SetName(fullPathText,"Full folder path");
        var revealPath=new Microsoft.UI.Xaml.Input.KeyboardAccelerator {
            Key=Windows.System.VirtualKey.L,Modifiers=Windows.System.VirtualKeyModifiers.Control
        };
        revealPath.Invoked+=(_,e)=>e.Handled=ShowFullPath();
        root.KeyboardAccelerators.Add(revealPath);
        fullPathText.KeyDown+=(_,e)=>{
            if(e.Key!=Windows.System.VirtualKey.Escape)return;
            HideFullPath(); breadcrumbs.Focus(FocusState.Keyboard); e.Handled=true;
        };
        fullPathText.LostFocus+=(_,_)=>HideFullPath();
        breadcrumbs.ItemClicked+=(_,e)=>GoToCrumb(e.Index);
        SetAddress(null,"All drives");
        var row=new Grid { ColumnSpacing=10 };
        row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Put(row,driveText,0); Put(row,new FontIcon{Glyph="\uE70D",FontSize=10,VerticalAlignment=VerticalAlignment.Center},0,1);
        drive.Content=row;
        drive.Click+=(_,_)=>{if(!closing)CreateDriveMenu().ShowAt(drive,new FlyoutShowOptions{Placement=FlyoutPlacementMode.BottomEdgeAlignedLeft});};
    }

    bool ShowFullPath(bool focus=true) {
        var leaf=crumbNodes.LastOrDefault();
        if(leaf==null || leaf.Synthetic)return false;
        fullPathText.Text=leaf.Path;
        fullPathText.Visibility=Visibility.Visible;
        if(focus && !fullPathText.Focus(FocusState.Keyboard)){HideFullPath();return false;}
        breadcrumbs.Visibility=Visibility.Collapsed;
        fullPathText.SelectAll();
        return true;
    }

    void HideFullPath() {
        if(fullPathText.Visibility==Visibility.Collapsed)return;
        breadcrumbs.Visibility=Visibility.Visible;
        fullPathText.Visibility=Visibility.Collapsed;
    }

    void SetAddress(Node? node,string? fallback=null) {
        var leaf=node;
        if(crumbNodes.Count>0 && ReferenceEquals(crumbNodes[^1],leaf)) return;
        HideFullPath(); crumbNodes.Clear();
        while(node!=null){crumbNodes.Add(node);node=node.Parent;}
        crumbNodes.Reverse();
        if(leaf==null){breadcrumbs.ItemsSource=new[]{fallback??"All drives"};ToolTipService.SetToolTip(address,null);UpdateCrumbMotion(false);return;}
        breadcrumbs.ItemsSource=crumbNodes.Select((n,i)=>i==0?RootName(n):n.Name).ToArray();
        ToolTipService.SetToolTip(address,leaf.Synthetic?null:leaf.Path+"  ·  Ctrl+L to select"); UpdateCrumbMotion(true);
    }

    void GoBack() {
        if(backHistory.TryPop(out var target))Navigate(target,false);
    }
    void UpdateCrumbMotion(bool reveal) {
        crumbStory?.Stop(); crumbStory=null; breadcrumbs.Opacity=1;
        QueueCrumbEdges();
        if(reveal && settings.AnimationsEnabled && !highContrast){
            crumbStory=Tween(breadcrumbs,"Opacity",.84,1,120);
            crumbStory.Begin();
        }
    }
    void QueueCrumbEdges() {
        if(crumbLayoutQueued||closing)return;
        crumbLayoutQueued=true;
        breadcrumbs.LayoutUpdated+=CrumbLayoutReady;
    }
    void CrumbLayoutReady(object? sender,object args) {
        breadcrumbs.LayoutUpdated-=CrumbLayoutReady; crumbLayoutQueued=false;
        Wire(breadcrumbs);
        void Wire(DependencyObject parent) {
            for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);i++){
                var child=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent,i);
                if(child is BreadcrumbBarItem crumb) {
                    _=crumbEdges.GetValue(crumb,key=>{
                        var light=new RevealEdge(key,4,48,56,()=>!highContrast);
                        key.AddHandler(UIElement.PointerMovedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler((_,e)=>
                            light.PointAt(e.GetCurrentPoint(key).Position,settings.AnimationsEnabled)),true);
                        key.PointerExited+=(_,_)=>light.Light(false,settings.AnimationsEnabled);
                        return light;
                    });
                } else Wire(child);
            }
        }
    }
    string RootName(Node n) {
        if(n.Synthetic) return "This PC";
        if(fixture!=null && string.Equals(n.Path,fixture,StringComparison.OrdinalIgnoreCase))return "Test folder";
        var label=drives.FindIndex(d=>string.Equals(d.Key,n.Path,StringComparison.OrdinalIgnoreCase));
        return label<0?ShortName(n.Path):drives[label].Key[..2];
    }

    void GoToCrumb(int index) {
        if(index<0||index>=crumbNodes.Count-1) return;
        Navigate(crumbNodes[index]);
    }

    static bool IsLocalTarget(string path) {
        try {
            var r=IOPath.GetPathRoot(path);
            return r is {Length:3} && r[1]==':' && r[2]=='\\' &&
                new DriveInfo(r).DriveType is DriveType.Fixed or DriveType.Removable;
        } catch {return false;}
    }

    static bool IsMappedDrive(DriveInfo d) => d.DriveType==DriveType.Network;

    void RefreshDrives() {
        var selectedKey=driveIndex<0?null:KeyFor(driveIndex);
        bool isFolder=driveIndex==drives.Count+1, all=driveIndex==drives.Count;
        bool isDrive=driveIndex>=0 && driveIndex<drives.Count;
        var next=new List<(string Key,string Label)>();
        foreach(var d in DriveInfo.GetDrives()) {
            try {
                var letter=d.Name[..2];
                if(IsMappedDrive(d)) {
                    // Do not touch the share while discovering drives. Scans start only by choice.
                    next.Add((d.Name,$"{MappedDriveName(letter)} ({letter})"));
                } else if(d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady) {
                    var label=string.IsNullOrWhiteSpace(d.VolumeLabel)?(letter.Equals("C:",StringComparison.OrdinalIgnoreCase)?"Windows":"Local drive"):d.VolumeLabel;
                    next.Add((d.Name,$"{label} ({letter})"));
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        var active=next.FindIndex(d=>string.Equals(d.Key,selectedKey,StringComparison.OrdinalIgnoreCase));
        if(isDrive && active<0 && selectedKey!=null) {
            active=next.Count;
            next.Add((selectedKey,$"Disconnected ({selectedKey[..2]})"));
        }
        drives.Clear(); drives.AddRange(next);
        if(isFolder)driveIndex=drives.Count+1;
        else if(all)driveIndex=drives.Count;
        else if(isDrive)driveIndex=active;
        RefreshDriveCaption();
    }

    void BuildDrives() {
        RefreshDrives();
        if(fixture!=null && IsLocalTarget(fixture)){SetFolderItem(fixture);driveIndex=drives.Count+1;}
        else {
            int windows=drives.FindIndex(d=>d.Key.Equals(@"C:\",StringComparison.OrdinalIgnoreCase));
            driveIndex=windows>=0?windows:0;
        }
        RefreshDriveCaption();
    }

    string? KeyFor(int index)=>index<drives.Count?drives[index].Key:index==drives.Count?null:customFolder;
    void SetFolderItem(string folder)=>customFolder=folder;
    string DriveLabel(int index)=>index<drives.Count?drives[index].Label:index==drives.Count?"All drives":$"Folder: {ShortName(customFolder)}";
    void RefreshDriveCaption() {
        if(driveIndex<0)return;
        driveText.Text=DriveLabel(driveIndex);
        AutomationProperties.SetName(drive,"Drive: "+driveText.Text);
    }

    async Task SelectDrive(int index,bool rescan=false) {
        if(index<0 || index>drives.Count+1 || (index==drives.Count+1 && customFolder==null) || closing) return;
        if(driveIndex==index&&!rescan)return;
        driveIndex=index; RefreshDriveCaption();
        if(loaded)await ReadDrive();
    }

    MenuFlyout CreateDriveMenu() {
        RefreshDrives();
        var menu=new MenuFlyout();
        for(int i=0;i<=drives.Count+(customFolder is null?0:1);i++){
            int index=i;
            var label=DriveLabel(index);
            if(index<drives.Count && IsMappedDrive(new DriveInfo(drives[index].Key)))label+=" · Network";
            var row=new RadioMenuFlyoutItem{Text=label,IsChecked=driveIndex==index,GroupName="DiskMap drives"};
            row.Click+=async (_,_)=>await SelectDrive(index);
            menu.Items.Add(row);
        }
        LightMenu(menu);
        return menu;
    }

    static double ReadableSplit(double ratio,double span,int first,int second,double minimum) =>
        span >= (first+second)*minimum
            ? Math.Clamp(ratio,first*minimum/span,Math.Max(first*minimum/span,1-second*minimum/span))
            : ratio;
}