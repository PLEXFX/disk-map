using System.IO.Enumeration;
namespace DiskMap;

internal sealed class Node(string name, string? path, bool directory, Node? parent = null) {
    public string Name { get; } = name;
    public string Path => path ?? System.IO.Path.Join(Parent!.Path, Name);
    public bool Directory { get; } = directory;
    public Node? Parent { get; } = parent;
        List<Node>? children;
    public List<Node> Children => children ??= new();
    public string SizeText => Scanner.Size(Bytes);
    public string AccessibleName => $"{Name}, {SizeText}";
    public long Bytes;
    public long Files;
    public int Skipped;
    public bool Synthetic;
    public bool Incomplete;
    /// <summary>Used space Windows reports that the scan could not read.</summary>
    public bool Uncounted;
}
internal static class Scanner {
    private readonly record struct Entry(string Name, string? Path, FileAttributes Attributes, long Bytes);
    /// <summary>One item directly inside the scanned folder: reported when a folder starts and when any item is done.</summary>
    public readonly record struct TopItem(string Name, long Bytes, bool Directory, bool Done);
    public static Node Scan(string path, CancellationToken stop, Action<long,long>? progress = null, Action<TopItem>? top = null) {
        var root = new Node(path, path, true);
        var state = new State { Progress = progress, Top = top, Last = System.Diagnostics.Stopwatch.GetTimestamp() };
        Visit(root, stop, state, 0);
        progress?.Invoke(state.Seen, state.Bytes);
        return root;
    }
    private sealed class State { public long Seen, Bytes, Last; public Action<long,long>? Progress; public Action<TopItem>? Top; }
    /// <summary>The biggest real files in a scanned tree, largest first.</summary>
    public static List<Node> Largest(Node root, int take) {
        var heap=new PriorityQueue<Node,long>();
        var stack=new Stack<Node>(); stack.Push(root);
        while(stack.Count>0) {
            var n=stack.Pop();
            foreach(var c in n.Children) {
                if(c.Directory) { stack.Push(c); continue; }
                if(c.Synthetic||c.Uncounted||c.Bytes<=0) continue;
                if(heap.Count<take) heap.Enqueue(c,c.Bytes);
                else if(c.Bytes>heap.Peek().Bytes) heap.EnqueueDequeue(c,c.Bytes);
            }
        }
        var list=new List<Node>(heap.Count);
        while(heap.Count>0) list.Add(heap.Dequeue());
        list.Reverse();
        return list;
    }
    private static void Visit(Node node, CancellationToken stop, State s, int depth) {
        stop.ThrowIfCancellationRequested();
        try {
            var entries = new FileSystemEnumerable<Entry>(node.Path,
                (ref FileSystemEntry e) => new(e.FileName.ToString(), e.IsDirectory || (e.Attributes & FileAttributes.ReparsePoint)!=0 ? e.ToFullPath() : null, e.Attributes, e.IsDirectory ? 0 : e.Length),
                new EnumerationOptions { IgnoreInaccessible=false, AttributesToSkip=0, RecurseSubdirectories=false });
            foreach (var e in entries) {
                stop.ThrowIfCancellationRequested();
                if ((e.Attributes & NotLocal) != 0 || IsLink(e) ||
                    e.Name.Equals("$Recycle.Bin",StringComparison.OrdinalIgnoreCase)) { node.Skipped++; continue; }
                var isFolder=(e.Attributes & FileAttributes.Directory)!=0;
                var child=new Node(e.Name,isFolder?e.Path:null,isFolder,node) { Bytes=e.Bytes, Files=isFolder?0:1 };
                if (isFolder) {
                    if (depth==0) s.Top?.Invoke(new(e.Name,0,true,false));
                    Visit(child,stop,s,depth+1);
                } else {
                    s.Bytes+=e.Bytes;
                    // About twenty updates a second, so the live map grows smoothly without flooding the UI thread.
                    if ((++s.Seen & 255) == 0 && System.Diagnostics.Stopwatch.GetElapsedTime(s.Last).TotalMilliseconds >= 50) {
                        s.Last=System.Diagnostics.Stopwatch.GetTimestamp(); s.Progress?.Invoke(s.Seen,s.Bytes);
                    }
                }
                if (depth==0) s.Top?.Invoke(new(e.Name,child.Bytes,isFolder,true));
                node.Children.Add(child);
                node.Bytes += child.Bytes;
                node.Files += child.Files;
                node.Skipped += child.Skipped;
                node.Incomplete |= child.Incomplete;
            }
        } catch(Exception e) when(e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { node.Skipped++; node.Incomplete=true; }
        node.Children.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
    }
    // Offline, plus the cloud flags for online-only files and folders: these take no space on this PC
    // and reading them could make OneDrive download. FILE_ATTRIBUTE_RECALL_ON_OPEN and RECALL_ON_DATA_ACCESS.
    const FileAttributes NotLocal = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;
    // Junctions and symbolic links point at space counted elsewhere, so they are skipped. Other reparse points,
    // such as OneDrive files kept on this PC, hold real data and are counted. Unknown tags are treated as links.
    static bool IsLink(in Entry e) {
        if ((e.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        var h = FindFirstFileExW(e.Path!, 1, out var data, 0, 0, 0);
        if (h == -1) return true;
        FindClose(h);
        return (data.Reserved0 & 0x20000000) != 0; // IsReparseTagNameSurrogate
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack=4, CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    struct FindData {
        public uint Attributes; public long Created, Accessed, Written; public uint SizeHigh, SizeLow, Reserved0, Reserved1;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst=260)] public string Name;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst=14)] public string Alternate;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode, SetLastError=true)]
    static extern nint FindFirstFileExW(string name, int level, out FindData data, int search, nint filter, int flags);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool FindClose(nint h);
    public static string Size(long bytes) {
        var n=(double)bytes; string[] u=["B","KB","MB","GB","TB","PB"];
        var i=0; while(n>=1024 && i<u.Length-1){n/=1024;i++;}
        return $"{n:0.#} {u[i]}";
    }
}