using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
namespace DiskMap;
public static class Recycle {
    static readonly Guid ItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    static readonly Guid OperationId = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, nint bind, in Guid iid, out nint item);
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOperation {
        void Advise([MarshalAs(UnmanagedType.Interface)] ISink sink,out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint message); void SetProgressDialog(nint dialog); void SetProperties(nint properties);
        void SetOwnerWindow(nint hwnd);
        void ApplyPropertiesToItem(nint item); void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item,nint name,nint sink); void RenameItems(nint items,nint name);
        void MoveItem(nint item,nint dest,nint name,nint sink); void MoveItems(nint items,nint dest);
        void CopyItem(nint item,nint dest,nint name,nint sink); void CopyItems(nint items,nint dest);
        void DeleteItem(nint item,nint sink);
        void DeleteItems(nint items); void NewItem(nint dest,uint attrs,nint name,nint template,nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISink {
        [PreserveSig] int StartOperations(); [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint f,nint i,nint n); [PreserveSig] int PostRenameItem(uint f,nint i,nint n,int hr,nint newItem);
        [PreserveSig] int PreMoveItem(uint f,nint i,nint d,nint n); [PreserveSig] int PostMoveItem(uint f,nint i,nint d,nint n,int hr,nint newItem);
        [PreserveSig] int PreCopyItem(uint f,nint i,nint d,nint n); [PreserveSig] int PostCopyItem(uint f,nint i,nint d,nint n,int hr,nint newItem);
        [PreserveSig] int PreDeleteItem(uint f,nint i); [PreserveSig] int PostDeleteItem(uint f,nint i,int hr,nint newItem);
        [PreserveSig] int PreNewItem(uint f,nint d,nint n); [PreserveSig] int PostNewItem(uint f,nint d,nint n,nint t,uint a,int hr,nint newItem);
        [PreserveSig] int UpdateProgress(uint total,uint done);
        [PreserveSig] int ResetTimer(); [PreserveSig] int PauseTimer(); [PreserveSig] int ResumeTimer();
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class Guard : ISink {
        internal bool Recycled;
        public int StartOperations()=>0; public int FinishOperations(int hr)=>0;
        public int PreRenameItem(uint f,nint i,nint n)=>0; public int PostRenameItem(uint f,nint i,nint n,int hr,nint newItem)=>0;
        public int PreMoveItem(uint f,nint i,nint d,nint n)=>0; public int PostMoveItem(uint f,nint i,nint d,nint n,int hr,nint newItem)=>0;
        public int PreCopyItem(uint f,nint i,nint d,nint n)=>0; public int PostCopyItem(uint f,nint i,nint d,nint n,int hr,nint newItem)=>0;
        public int PreDeleteItem(uint f,nint i)=>(f&0x80)!=0 ? 0 : unchecked((int)0x80004004);
        public int PostDeleteItem(uint f,nint i,int hr,nint newItem) { Recycled=hr>=0 && newItem!=0; return 0; }
        public int PreNewItem(uint f,nint d,nint n)=>0; public int PostNewItem(uint f,nint d,nint n,nint t,uint a,int hr,nint newItem)=>0;
        public int UpdateProgress(uint total,uint done)=>0; public int ResetTimer()=>0; public int PauseTimer()=>0; public int ResumeTimer()=>0;
    }
    internal static bool CanRecycle(Node n) {
        if(n.Synthetic || n.Uncounted || n.Parent==null || n.Incomplete || n.Bytes==0 && n.Directory || n.Skipped>0) return false;
        try {
            var full=Path.GetFullPath(n.Path); var root=Path.GetPathRoot(full)!;
            if(!Regex.IsMatch(root,@"^[A-Za-z]:\\$") || new DriveInfo(root).DriveType!=DriveType.Fixed) return false;
            // Keep the experimental app away from system and application trees. No network, junction or offline item.
            var part=full[root.Length..].Split('\\')[0];
            if(new[]{"Windows","Program Files","Program Files (x86)","ProgramData","Recovery","System Volume Information","$Recycle.Bin"}.Contains(part,StringComparer.OrdinalIgnoreCase)) return false;
            var excluded=FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Offline;
            for(var current=full; !string.Equals(current,root,StringComparison.OrdinalIgnoreCase); current=Path.GetDirectoryName(current)!) {
                if((File.GetAttributes(current)&excluded)!=0 || Path.GetFileName(current).Equals("AppData",StringComparison.OrdinalIgnoreCase)) return false;
            }
            return !n.Directory || !string.Equals(Path.GetDirectoryName(full),root,StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
    }
    internal static bool Move(Node n,nint hwnd) {
        if(!CanRecycle(n)) return false;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(n.Path,0,in ItemId,out var item));
        var op=(IOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(OperationId,true)!)!;
        try {
            var guard=new Guard();
            op.Advise(guard,out var cookie);
            try {
                op.SetOperationFlags(0x80000|0x4000|0x20000000|0x10);
                if(hwnd!=0) op.SetOwnerWindow(hwnd);
                op.DeleteItem(item,0);
                op.PerformOperations();
                op.GetAnyOperationsAborted(out var aborted);
                return !aborted && guard.Recycled;
            } finally { op.Unadvise(cookie); }
        } finally { Marshal.ReleaseComObject(op); Marshal.Release(item); }
    }
}