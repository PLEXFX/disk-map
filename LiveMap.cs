using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DiskMap;

// The map drawn while a scan runs. Items directly inside the scanned folder appear in the order they finish, so a
// tile never jumps to a new slot when a bigger one arrives; the folder being read grows in place, and on a whole
// drive, the space not counted yet is one pending tile at the end. At completion, the live geometry stops;
// the final sorted map is revealed as a separate layer, so tiles never cross through each other.
internal sealed partial class MainWindow {
    sealed class LiveTile(string key, bool directory, Border card, StackPanel label, TextBlock name, TextBlock size) {
        public string Key { get; } = key;
        public bool Directory { get; } = directory;
        public Border Card { get; } = card;
        public StackPanel Label { get; } = label;
        public TextBlock Name { get; } = name;
        public TextBlock Size { get; } = size;
        public RevealEdge? Light;
        public bool Done, Pending, Placed;
        public long Bytes;
        // Current and target rectangle and opacity. Frames ease the current values toward the targets.
        public double X, Y, W, H, O, TX, TY, TW, TH, TO;
    }

    const int MaxLiveTiles=72;
    readonly List<LiveTile> live = new();
    readonly Dictionary<string,LiveTile> liveByName=new(StringComparer.Ordinal);
    LiveTile? liveOverflow;
    long overflowDone,layoutAt;
    bool liveDirty;
    Microsoft.UI.Xaml.Media.Animation.Storyboard? reveal;
    LiveTile? liveRest, liveCurrent;
    long liveTarget, liveFinished, liveCounted;
    int liveSeen;
    bool liveDrawing, finishing;
    long liveLast;

    void StartLive(bool on, long target) {
        ClearLive();
        liveTarget = target; liveFinished = liveCounted = 0; liveSeen = 0;
        loading.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        if (target > 0) {
            liveRest = MakeTile("\0rest", false);
            liveRest.Pending = true;
            liveRest.Name.Text = "Not counted yet";
            liveRest.Card.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            liveRest.Card.BorderBrush = neutralB; liveRest.Card.BorderThickness = new Thickness(1);
            liveRest.Label.VerticalAlignment = VerticalAlignment.Top;
            liveRest.Label.Margin = new Thickness(12, 10, 10, 4);
        }
        LayoutLive(true);
    }

    LiveTile MakeTile(string key, bool directory) {
        var card = new Border { CornerRadius = new CornerRadius(7), Background = Tone(directory, 0), IsHitTestVisible = false };
        var label = new StackPanel { Spacing = 2, Margin = new Thickness(12, 4, 10, 10), VerticalAlignment = VerticalAlignment.Bottom };
        var name = Label(key, 14, true); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var size = Label("", 13); size.Opacity = .84; size.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Children.Add(name); label.Children.Add(size);
        card.Child = label; card.Opacity = 0;
        loading.Children.Add(card);
        var t = new LiveTile(key, directory, card, label, name, size);
        
        if (!key.StartsWith('\0')) live.Add(t);
        return t;
    }

    LiveTile TrackedTile(Scanner.TopItem item) {
        if(liveByName.TryGetValue(item.Name,out var tile)) return tile;
        if(liveByName.Count<MaxLiveTiles){
            tile=MakeTile(item.Name,item.Directory);
            liveByName[item.Name]=tile;
            return tile;
        }
        if(liveOverflow==null)liveOverflow=MakeTile("More items",false);
        return liveOverflow;
    }

    void LiveTop(Scanner.TopItem item) {
        if (finishing || loading.Visibility != Visibility.Visible) return;
        if(item.Done && item.Bytes<=0 && !liveByName.ContainsKey(item.Name)){
            if(ReferenceEquals(liveCurrent,liveOverflow))liveCurrent=null;
            return;
        }
        var t=TrackedTile(item);
        if(!item.Done)liveCurrent=t;
        else {
            if(ReferenceEquals(t,liveOverflow))overflowDone+=item.Bytes;
            t.Bytes=ReferenceEquals(t,liveOverflow)?overflowDone:item.Bytes;
            t.Done=true;
            liveFinished+=item.Bytes;
            if(ReferenceEquals(liveCurrent,t))liveCurrent=null;
            liveSeen++;
        }
        QueueLiveLayout();
    }

    void LiveBytes(long counted) {
        if (finishing || loading.Visibility != Visibility.Visible) return;
        liveCounted=counted;
        if(liveCurrent!=null)liveCurrent.Bytes=(ReferenceEquals(liveCurrent,liveOverflow)?overflowDone:0)+Math.Max(0,counted-liveFinished);
        QueueLiveLayout();
    }

    void QueueLiveLayout() {
        liveDirty=true;
        if(!settings.AnimationsEnabled||highContrast)LayoutLive();
        else StartLiveFrames();
    }

    void LayoutLive(bool snap = false) {
        if (loading.Visibility != Visibility.Visible || finishing) return;
        liveDirty=false; layoutAt=Stopwatch.GetTimestamp(); var items = live.Where(t => t.Bytes > 0).ToList();
        var weights = items.Select(t => t.Bytes).ToList();
        if (liveRest != null) {
            // Keep a sliver of pending space until the end, so the corner never flickers empty and back.
            long rest = Math.Max(liveTarget - liveCounted, liveTarget / 200);
            items.Add(liveRest); weights.Add(rest);
            liveRest.Size.Text = $"{Scanner.Size(Math.Max(0, liveTarget - liveCounted))} left";
        }
        foreach (var t in live) if (t.Bytes <= 0) t.TO = 0;
        // Shade by share of the drive, which is close to the share the finished map will show.
        double whole = Math.Max(1, liveTarget > 0 ? liveTarget : liveCounted);
        foreach (var t in live.Where(t => t.Bytes > 0)) {
            t.Size.Text = t.Done ? Scanner.Size(t.Bytes) : $"{Scanner.Size(t.Bytes)} so far";
            t.Card.Background = Tone(t.Directory, t.Bytes / whole);
        }
        double w = Math.Max(1, stage.ActualWidth - 18), h = Math.Max(1, stage.ActualHeight - 18);
        var prefix = new long[weights.Count + 1];
        for (int i = 0; i < weights.Count; i++) prefix[i + 1] = prefix[i] + weights[i];
        if (prefix[^1] > 0 && w > 2 && h > 2) Strips(items, weights, 9, 9, w, h);
        foreach (var t in AllLive()) {
            if (!t.Placed) { t.X = t.TX; t.Y = t.TY; t.W = t.TW; t.H = t.TH; t.O = 0; t.Placed = t.TW > 0; }
            if (snap) { t.X = t.TX; t.Y = t.TY; t.W = t.TW; t.H = t.TH; }
        }
        if (snap) foreach (var t in AllLive()) Apply(t);
        StartLiveFrames();
    }

    IEnumerable<LiveTile> AllLive() => liveRest == null ? live : live.Append(liveRest);

    // Ordered strips: items in arrival order are stacked into columns (rows on a tall window), and a column takes the
    // next item only while that keeps its tiles closer to square. A column's width is its share of the drive's total,
    // so once a column is closed it never moves again. Only the newest column changes as the folder being read grows,
    // and the pending space fills whatever is left after the last column.
    void Strips(List<LiveTile> items, List<long> weights, double x0, double y0, double w0, double h0) {
        bool cols = w0 >= h0;
        double along = cols ? w0 : h0, across = cols ? h0 : w0, total = weights.Sum(), pos = 0;
        int count = liveRest != null ? items.Count - 1 : items.Count;
        double Worst(double sum, double big, double small) {
            double t = sum / total * along;
            if (t <= 0) return double.MaxValue;
            double a = big / sum * across, b = small / sum * across;
            return Math.Max(Math.Max(t / a, a / t), Math.Max(t / b, b / t));
        }
        void Lay(int from, int to, double sum) {
            double t = sum / total * along, at = 0;
            for (int i = from; i < to; i++) {
                double len = weights[i] / sum * across;
                if (cols) Place(items[i], x0 + pos, y0 + at, t, len); else Place(items[i], x0 + at, y0 + pos, len, t);
                at += len;
            }
            pos += t;
        }
        int start = 0; double s = 0, hi = 0, lo = double.MaxValue;
        for (int i = 0; i < count; i++) {
            double v = weights[i];
            if (i > start && Worst(s + v, Math.Max(hi, v), Math.Min(lo, v)) > Worst(s, hi, lo)) { Lay(start, i, s); start = i; s = 0; hi = 0; lo = double.MaxValue; }
            s += v; hi = Math.Max(hi, v); lo = Math.Min(lo, v);
        }
        if (count > start) Lay(start, count, s);
        if (liveRest != null) {
            double rest = Math.Max(0, along - pos);
            if (cols) Place(liveRest, x0 + pos, y0, rest, across); else Place(liveRest, x0, y0 + pos, across, rest);
        }
    }

    void Place(LiveTile t, double x, double y, double w, double h) {
        double gap = Math.Min(1.75, Math.Min(w, h) * .15);
        t.TX = x + gap; t.TY = y + gap; t.TW = Math.Max(0, w - 2 * gap); t.TH = Math.Max(0, h - 2 * gap);
        // The folder being read stays slightly dimmer until it is done, so you can see where the scan is.
        t.TO = t.TW < 2 || t.TH < 2 ? 0 : t.Pending || t.Done ? 1 : .72;
    }

    void StartLiveFrames() {
        if (liveDrawing || closing) return;
        if (!settings.AnimationsEnabled||highContrast) { foreach (var t in AllLive()) { Settle(t); Apply(t); } return; }
        liveDrawing = true; liveLast = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += LiveFrame;
    }

    void StopLiveFrames() {
        if (liveDrawing) CompositionTarget.Rendering -= LiveFrame;
        liveDrawing = false;
    }

    static void Settle(LiveTile t) { t.X = t.TX; t.Y = t.TY; t.W = t.TW; t.H = t.TH; t.O = t.TO; }

    // Exponential easing toward the target: starts at once, slows to a stop, never overshoots, and a new target
    // mid-move simply bends the path instead of restarting it. That is what keeps rapid updates from jittering.
    void LiveFrame(object? sender, object e) {
        double dt = Math.Clamp(Stopwatch.GetElapsedTime(liveLast).TotalSeconds, 0, .05);
        liveLast = Stopwatch.GetTimestamp();
        if(liveDirty && Stopwatch.GetElapsedTime(layoutAt).TotalMilliseconds>=30)LayoutLive();
        double move=1-Math.Exp(-dt/.095),fade=1-Math.Exp(-dt/.08);
        bool still = true;
        foreach (var t in AllLive()) {
            t.X += (t.TX - t.X) * move; t.Y += (t.TY - t.Y) * move;
            t.W += (t.TW - t.W) * move; t.H += (t.TH - t.H) * move;
            t.O += (t.TO - t.O) * fade;
            if (Math.Abs(t.TX - t.X) + Math.Abs(t.TY - t.Y) + Math.Abs(t.TW - t.W) + Math.Abs(t.TH - t.H) < .4 && Math.Abs(t.TO - t.O) < .01) Settle(t);
            else still = false;
            Apply(t);
        }
        Highlight();
        if(still&&!liveDirty)StopLiveFrames();
    }

    static void Apply(LiveTile t) {
        if(double.IsNaN(Canvas.GetLeft(t.Card))||Math.Abs(Canvas.GetLeft(t.Card)-t.X)>.12)Canvas.SetLeft(t.Card,t.X);
        if(double.IsNaN(Canvas.GetTop(t.Card))||Math.Abs(Canvas.GetTop(t.Card)-t.Y)>.12)Canvas.SetTop(t.Card,t.Y);
        if(double.IsNaN(t.Card.Width)||Math.Abs(t.Card.Width-t.W)>.18)t.Card.Width=Math.Max(0,t.W);
        if(double.IsNaN(t.Card.Height)||Math.Abs(t.Card.Height-t.H)>.18)t.Card.Height=Math.Max(0,t.H);
        var opacity=Math.Clamp(t.O,0,1);
        if(Math.Abs(t.Card.Opacity-opacity)>.004)t.Card.Opacity=opacity;
        var shown=t.O<.006&&t.TO==0?Visibility.Collapsed:Visibility.Visible;
        if(t.Card.Visibility!=shown)t.Card.Visibility=shown;
        // Use the actual animated size, with a small dead band so labels cannot flicker at a threshold.
        bool had=t.Label.Visibility==Visibility.Visible;
        var label=t.W>=(had?63:70)&&t.H>=(had?34:39)?Visibility.Visible:Visibility.Collapsed;
        if(t.Label.Visibility!=label)t.Label.Visibility=label;
        bool hadSize=t.Size.Visibility==Visibility.Visible;
        var size=t.H>=(hadSize?51:59)?Visibility.Visible:Visibility.Collapsed;
        if(t.Size.Visibility!=size)t.Size.Visibility=size;
        var font=t.W>=220&&t.H>=120?17:13;
        if(t.Name.FontSize!=font)t.Name.FontSize=font;
    }

    void FinishLive() {
        if(loading.Visibility!=Visibility.Visible||where==null||!settings.AnimationsEnabled||highContrast){
            ClearLive(); Render(); return;
        }
        StopLiveFrames(); liveDirty=false;
        foreach(var t in AllLive())t.Light?.Light(false,false);
        Render();
        chart.Opacity=0;
        chart.IsHitTestVisible=false;
        finishing=true;
        var animation=Tween(loading,"Opacity",loading.Opacity,0,105);
        var incoming=Tween(chart,"Opacity",0,1,170);
        var fade=incoming.Children[0];
        incoming.Children.RemoveAt(0);
        fade.BeginTime=TimeSpan.FromMilliseconds(75);
        animation.Children.Add(fade);
        reveal=animation;
        animation.Completed+=(_,_)=>{if(ReferenceEquals(reveal,animation))ClearLive();};
        animation.Begin();
    }

    void ClearLive() {
        StopLiveFrames();
        var animation=reveal; reveal=null; animation?.Stop();
        finishing=false; liveDirty=false;
        loading.Opacity=1; chart.Opacity=1; chart.IsHitTestVisible=true;
        foreach (var t in AllLive()) t.Light?.Remove();
        liveByName.Clear(); liveOverflow=null; overflowDone=0;
        live.Clear(); liveRest = null; liveCurrent = null;
        loading.Children.Clear();
        loading.Visibility = Visibility.Collapsed;
    }
}
