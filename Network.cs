using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;

namespace DiskMap;

internal sealed partial class MainWindow {
    static bool IsNetwork(string path) => !IsLocalTarget(path);

    static string MappedDriveName(string letter) {
        // Read the existing Windows mapping, without opening or scanning the share.
        var remote=new System.Text.StringBuilder(1024);
        int length=remote.Capacity;
        if(WNetGetConnectionW(letter,remote,ref length)==0) {
            var target=remote.ToString().TrimEnd('\\');
            int slash=target.LastIndexOf('\\');
            if(slash>=0 && slash+1<target.Length)return target[(slash+1)..];
        }
        return "Network drive";
    }

    [DllImport("mpr.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int WNetGetConnectionW(string localName, System.Text.StringBuilder remoteName, ref int length);
    static bool Space(string root, out long total, out long free) {
        total = free = 0;
        if (string.IsNullOrEmpty(root)) return false;
        if (!root.EndsWith('\\')) root += '\\';
        if (!GetDiskFreeSpaceExW(root, out var avail, out var size, out _)) return false;
        total = (long)size; free = (long)avail;
        return total > 0;
    }

    // --- Bottom status line --------------------------------------------------------------------------------------

    void UpdateStatus() {
        status.Text="";
        ToolTipService.SetToolTip(status,null);
        if(where is not { Synthetic:false } view) return;
        long bytes=view.Bytes-(view.Children.FirstOrDefault(c=>c.Uncounted)?.Bytes??0);
        status.Text=$"{Scanner.Size(bytes)}  \u00B7  {view.Files:N0} files";
        var details=$"Scanned {scannedAt:t}. Sizes are logical, not allocated disk space.";
        if(recycledBytes>0)details+=$" {Scanner.Size(recycledBytes)} moved to Recycle Bin this session.";
        ToolTipService.SetToolTip(status,details);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDiskFreeSpaceExW(string dir, out ulong available, out ulong total, out ulong free);
}