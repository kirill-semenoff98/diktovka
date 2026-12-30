using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A normal topmost window can still end up behind another topmost window.
// Listen for ordering changes out-of-process. No input, titles or pixels are read.
internal sealed class WidgetLayer:IDisposable {
    const uint Foreground=3,Show=0x8002,Reorder=0x8004,LocationChange=0x800B,Cloak=0x8017,Uncloak=0x8018,SkipOwnProcess=2;
    const uint Previous=3,WindowOwner=4,NoSize=1,NoMove=2,NoActivate=16,NoOwnerOrder=512;
    const int ExStyle=-20,Topmost=8;
    static readonly IntPtr Highest=new IntPtr(-1);
    delegate void WinEvent(IntPtr hook,uint type,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,
        WinEvent callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint direction);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flag);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Edges rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Edges rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point point);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,uint id,out int state,int bytes);
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int left,top,right,bottom; }

    readonly Form owner;
    readonly Action update;
    readonly WinEvent callback;
    IntPtr foreground,order,moving,cloak;
    bool pending,disposed;
    Point? resting;
    internal Point SavedPlace {get{return resting??owner.Location;}}
    internal void ForgetOffset(){resting=null;}

    internal WidgetLayer(Form form,Action update){
        owner=form;this.update=update;
        callback=Changed;
        foreground=SetWinEventHook(Foreground,Foreground,IntPtr.Zero,callback,0,0,SkipOwnProcess);
        order=SetWinEventHook(Show,Reorder,IntPtr.Zero,callback,0,0,SkipOwnProcess);
        moving=SetWinEventHook(LocationChange,LocationChange,IntPtr.Zero,callback,0,0,SkipOwnProcess);
        cloak=SetWinEventHook(Cloak,Uncloak,IntPtr.Zero,callback,0,0,SkipOwnProcess);
    }
    void Changed(IntPtr hook,uint type,IntPtr hwnd,int obj,int child,uint thread,uint time){
        if(pending || disposed || obj!=0 || child!=0 || !owner.IsHandleCreated)return;
        if(type==LocationChange && (Style(hwnd,ExStyle)&Topmost)==0)return;
        // Don't change Z order inside a WinEvent callback. Coalesce bursts into
        // one UI-thread check; Widget.Pulse also covers moving toasts and missed events.
        pending=true;
        try{
            owner.BeginInvoke((MethodInvoker)delegate{
                pending=false;
                if(!disposed)update();
            });
        }catch(InvalidOperationException){pending=false;}
    }
    internal static bool Fullscreen(IntPtr active,Rectangle screen){
        if(active==IntPtr.Zero || IsIconic(active) || !IsWindowVisible(active))return false;
        Edges e;
        if(!GetClientRect(active,out e) || e.right<screen.Width || e.bottom<screen.Height)return false;
        var origin=Point.Empty;
        if(!ClientToScreen(active,ref origin) || origin.X>screen.Left || origin.Y>screen.Top ||
           origin.X+e.right<screen.Right || origin.Y+e.bottom<screen.Bottom)return false;
        return !Destination.Shell(Destination.Class(active));
    }
    static IEnumerable<Rectangle> Above(IntPtr widget,IntPtr popup,IntPtr glass,IntPtr context,Rectangle interest){
        IntPtr prev=widget;
        // Bound the walk in case another process reorders a window at the same time.
        for(int i=0;i<256;i++){
            prev=GetWindow(prev,Previous);
            if(prev==IntPtr.Zero)break;
            if(prev==popup || prev==glass || prev==context || !IsWindowVisible(prev) || IsIconic(prev))continue;
            Edges box;
            if(!GetWindowRect(prev,out box))continue;
            var bounds=Rectangle.FromLTRB(box.left,box.top,box.right,box.bottom);
            if(bounds.Width<=0 || bounds.Height<=0 || !interest.IntersectsWith(bounds))continue;
            // CS_DROPSHADOW adds a separate, ownerless SysShadow above the widget.
            // Its rectangle follows the panel. Counting it as a blocker makes
            // every reposition create the next obstruction, even with no toast.
            var parent=GetWindow(prev,WindowOwner);
            if(parent!=IntPtr.Zero && (parent==widget || parent==popup || parent==glass || parent==context))continue;
            if(Destination.Class(prev)=="SysShadow")continue;
            int cloaked;
            if(DwmGetWindowAttribute(prev,14,out cloaked,4)==0 && cloaked!=0)continue;
            yield return bounds;
        }
    }
    static void Raise(IntPtr hwnd){
        if(hwnd!=IntPtr.Zero)SetWindowPos(hwnd,Highest,0,0,0,0,NoSize|NoMove|NoActivate|NoOwnerOrder);
    }
    // A shell banner can intercept the widget even if it is not returned as
    // an ordinary topmost neighbour. Only test points inside our own footprint.
    static Rectangle Banner(Rectangle pill,IntPtr widget,IntPtr popup,IntPtr glass,IntPtr strip){
        int y=pill.Top+pill.Height/2;
        for(int i=1;i<=5;i+=2){
            var hit=WindowFromPoint(new Point(pill.Left+i*pill.Width/6,y));
            if(hit==widget || hit==IntPtr.Zero || hit==popup || hit==glass || hit==strip)continue;
            var top=GetAncestor(hit,2);
            if(top==IntPtr.Zero || top==widget || top==popup || top==glass || top==strip)continue;
            string cls=Destination.Class(top);
            if(cls!="Windows.UI.Core.CoreWindow" && cls!="Windows.UI.Composition.DesktopWindowContentBridge" &&
               cls!="XamlExplorerHostIslandWindow")continue;
            Edges box;
            if(GetWindowRect(top,out box))return Rectangle.FromLTRB(box.left,box.top,box.right,box.bottom);
        }
        return Rectangle.Empty;
    }
    // Shell toasts can remain above HWND_TOPMOST. Only move our own surfaces,
    // keep the original position, and restore it once the obstruction disappears.
    internal static Point Offset(Rectangle home,Rectangle work,IList<Rectangle> blocks,int gap){
        if(!work.Contains(home))return Point.Empty;
        Point best=Point.Empty;int cost=Int32.MaxValue;
        foreach(var b in blocks){
            Point[] ways={new Point(0,b.Top-gap-home.Bottom),new Point(b.Left-gap-home.Right,0),
                          new Point(0,b.Bottom+gap-home.Top),new Point(b.Right+gap-home.Left,0)};
            foreach(var d in ways){
                int distance=Math.Abs(d.X)+Math.Abs(d.Y);
                if(distance>=cost)continue;
                Rectangle test=home;test.Offset(d);
                if(!work.Contains(test))continue;
                bool free=true;
                foreach(var other in blocks)if(test.IntersectsWith(other)){free=false;break;}
                if(free){best=d;cost=distance;}
            }
        }
        return best;
    }
    internal void Avoid(HistoryPopup history,Rectangle work,IList<Rectangle> blocks){
        var home=SavedPlace;
        var group=history==null?owner.Bounds:Rectangle.Union(owner.Bounds,history.Bounds);
        group.Offset(home.X-owner.Left,home.Y-owner.Top);
        bool displaced=false;
        foreach(var b in blocks)if(group.IntersectsWith(b)){displaced=true;break;}
        var delta=displaced?Offset(group,work,blocks,Math.Max(6,owner.Height/8)):Point.Empty;
        if(history!=null && !work.Contains(group) && resting.HasValue)return;
        var place=new Point(home.X+delta.X,home.Y+delta.Y);
        if(delta.IsEmpty)resting=null;else resting=home;
        if(owner.Location==place)return;
        owner.Location=place;
        if(history!=null)history.FollowWidget(place);
    }
    internal void Maintain(HistoryPopup history,ContextMenuStrip menu,bool pressed){
        Form widget=owner;
        if(!widget.Visible || !widget.IsHandleCreated)return;
        bool open=history!=null && history.Visible && history.IsHandleCreated;
        bool context=menu!=null && menu.Visible && menu.IsHandleCreated;
        IntPtr popup=open?history.Handle:IntPtr.Zero;
        IntPtr glass=open && history.Owner!=null && history.Owner!=widget?history.Owner.Handle:IntPtr.Zero;
        IntPtr strip=context?menu.Handle:IntPtr.Zero;
        var interest=widget.Bounds;
        if(context)interest=Rectangle.Union(interest,menu.Bounds);
        if(open)interest=Rectangle.Union(interest,history.Bounds);
        bool covered=(Style(widget.Handle,ExStyle)&Topmost)==0;
        foreach(var b in Above(widget.Handle,popup,glass,strip,interest)){
            if(b.IntersectsWith(widget.Bounds) || (open && b.IntersectsWith(history.Bounds)) ||
                (context && b.IntersectsWith(menu.Bounds))){covered=true;break;}
        }
        if(covered){
            Raise(widget.Handle);
            Raise(glass);Raise(popup);Raise(strip);
        }
        if(pressed || context || Control.MouseButtons!=MouseButtons.None)return;
        var banner=Banner(new Rectangle(SavedPlace,widget.Size),widget.Handle,popup,glass,strip);
        if(!covered && !resting.HasValue && banner.IsEmpty)return;
        var work=Screen.FromRectangle(widget.Bounds).WorkingArea;
        var blocks=new List<Rectangle>();
        if(!banner.IsEmpty && banner.Width<work.Width && banner.Height<work.Height)blocks.Add(banner);
        foreach(var b in Above(widget.Handle,popup,glass,strip,work)){
            // Exclude screen-sized transparent hosts and tiny system helpers.
            if(b.Width>=40 && b.Height>=20 && b.Width<work.Width && b.Height<work.Height && b!=banner)
                blocks.Add(b);
        }
        Avoid(open?history:null,work,blocks);
    }
    public void Dispose(){
        disposed=true;
        if(foreground!=IntPtr.Zero){UnhookWinEvent(foreground);foreground=IntPtr.Zero;}
        if(order!=IntPtr.Zero){UnhookWinEvent(order);order=IntPtr.Zero;}
        if(moving!=IntPtr.Zero){UnhookWinEvent(moving);moving=IntPtr.Zero;}
        if(cloak!=IntPtr.Zero){UnhookWinEvent(cloak);cloak=IntPtr.Zero;}
        GC.KeepAlive(callback);
    }
}
