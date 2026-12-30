using System;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Linq;

[ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
interface IDesktops {
    [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr h,[MarshalAs(UnmanagedType.Bool)] out bool yes);
    [PreserveSig] int GetWindowDesktopId(IntPtr h,out Guid id);
    [PreserveSig] int MoveWindowToDesktop(IntPtr h,ref Guid id);
}
internal class Desktops {
    IDesktops manager;
    public void Follow(IntPtr widget){
        try {
            if(manager==null)manager=(IDesktops)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")));
            bool active;
            if(manager.IsWindowOnCurrentVirtualDesktop(widget,out active)!=0 || active)return;
            Guid id; IntPtr other=Destination.GetForegroundWindow();
            if(other!=IntPtr.Zero && manager.GetWindowDesktopId(other,out id)==0 && id!=Guid.Empty)
                manager.MoveWindowToDesktop(widget,ref id);
        } catch { manager=null; }
    }
}

internal enum Result { Inserted, Copy, Held, Blocked, Partial, Unconfirmed, ClipboardBusy, ClipboardChanged }
// Capture the original insertion target. Optional vocabulary extraction is separate.
internal sealed class Destination {
    [StructLayout(LayoutKind.Sequential)] struct Gui {
        public int size,flags; public IntPtr active,focus,capture,menu,move,caret;
        public int left,top,right,bottom;
    }
    [StructLayout(LayoutKind.Explicit,Size=40)] internal struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref Gui gui);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,int flag);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr h,int f);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr WriteEdit(IntPtr h,int msg,IntPtr wp,string data,uint flags,uint timeout,out IntPtr res);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr ReadSelection(IntPtr h,int msg,ref int start,ref int end,uint flags,uint timeout,out IntPtr res);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr SelectEdit(IntPtr h,int msg,IntPtr start,IntPtr end,uint flags,uint timeout,out IntPtr res);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] entries,int size);
    internal static string Class(IntPtr h){
        var b=new StringBuilder(256);if(h!=IntPtr.Zero)GetClassName(h,b,256);return b.ToString();
    }
    static Gui Query(uint thread) {
        var g=new Gui();g.size=Marshal.SizeOf(g);
        if(thread!=0 && GetGUIThreadInfo(thread,ref g))return g;
        return new Gui();
    }
    internal static bool Shell(string name){
        return name=="Progman" || name=="WorkerW" || name=="Shell_TrayWnd" || name=="Shell_SecondaryTrayWnd" || name=="#32768";
    }
    internal static bool Native(string n) {
        string x=n.ToLowerInvariant();
        return x=="edit" || x.StartsWith("richedit") || x.StartsWith("windowsforms10.edit.") || x.StartsWith("windowsforms10.richedit");
    }
    public static bool Editable(bool edit,bool document,bool textRange,bool writable,bool readOnly,bool caret,bool password){
        return !password && !readOnly && (edit || writable || (document && textRange && caret));
    }
    IntPtr top,field;
    uint pid,thread;
    string cls;
    int start=-1,end=-1;
    bool native, hasCaret, input,blocked, uncertain;
    bool web,mozilla;
    string host="other";
    AutomationElement target;
    int[] runtime;
    int[] originalFocus;
    internal bool ContextReady {
        get{return !blocked && !uncertain && (native?(Style(field,-16)&32)==0:originalFocus!=null) &&
            SameWindow() && top==GetForegroundWindow() && Query(thread).focus==field;}
    }
    internal IntPtr ContextWindow {get{return top;}}
    internal bool ContextWeb {get{return web || mozilla;}}
    internal bool ContextMatches(AutomationElement e){
        return ContextReady && e!=null && !e.Current.IsPassword &&
            (native?new IntPtr(e.Current.NativeWindowHandle)==field:originalFocus.SequenceEqual(e.GetRuntimeId()));
    }
    System.Windows.Automation.Text.TextPatternRange savedRange;
    public bool CanInsert {get{return input && !blocked;}}
    public bool Blocked {get{return blocked;}}
    public static Task<Destination> Capture() {
        var dest=new Destination();
        dest.top=GetForegroundWindow();
        if(dest.top==IntPtr.Zero)return Task.FromResult(dest);
        dest.thread=GetWindowThreadProcessId(dest.top,out dest.pid);
        if(dest.pid==Process.GetCurrentProcess().Id || dest.thread==0)return Task.FromResult(dest);
        Gui info=Query(dest.thread);
        dest.field=info.focus;
        string topClass=Class(dest.top);
        if(Shell(topClass) && !Native(Class(info.focus)))return Task.FromResult(dest);
        dest.cls=Class(dest.field);
        dest.native=Native(dest.cls);
        dest.hasCaret=info.caret!=IntPtr.Zero;
        if(dest.native) {
            dest.SnapshotEdit();
            DeliveryTrace.Record("native capture="+dest.CaptureState());
            return Task.FromResult(dest);
        }
        dest.web=dest.cls.StartsWith("Chrome") || topClass.StartsWith("Chrome");
        dest.mozilla=topClass.StartsWith("Mozilla");
        if(dest.web)dest.host="chromium";
        try{
            using(var app=Process.GetProcessById((int)dest.pid)){
                string name=app.ProcessName.ToLowerInvariant();
                if(name=="chatgpt" || name=="codex"){dest.web=true;dest.host="codex";}
            }
        }catch{}
        // Capture the automation identity while the microphone opens. Never inspect the text value.
        return Task.Run(delegate{
            dest.SnapshotAutomation();
            if(!dest.input && !dest.blocked && dest.top==GetForegroundWindow() && dest.web){
                Thread.Sleep(120);
                dest.uncertain=false;
                dest.SnapshotAutomation();
            }
            DeliveryTrace.Record(dest.host+" capture="+dest.CaptureState());
            return dest;
        });
    }
    string CaptureState(){return blocked?"blocked":uncertain?"uncertain":input?"editable":"no-field";}
    void SnapshotEdit(){
        int style=Style(field,-16);
        blocked=(style&32)!=0;
        input=(style&0x800)==0 && !blocked;
        if(input) {
            IntPtr unused;
            if(ReadSelection(field,0xb0,ref start,ref end,2,100,out unused)==IntPtr.Zero)start=end=-1;
        }
    }
    internal static Destination TestEdit(IntPtr handle,IntPtr parent) {
        var dest=new Destination{field=handle,top=parent,native=true,cls=Class(handle)};
        dest.thread=GetWindowThreadProcessId(parent,out dest.pid);
        dest.SnapshotEdit();return dest;
    }
    void SnapshotAutomation(){
        try{
            if(GetForegroundWindow()!=top){uncertain=true;return;}
            var e=AutomationElement.FocusedElement;
            if(e==null)return;
            if(GetForegroundWindow()!=top){uncertain=true;return;}
            blocked=e.Current.IsPassword;
            if(blocked)return;
            originalFocus=e.GetRuntimeId();
            var kind=e.Current.ControlType;
            bool edit=kind==ControlType.Edit,doc=kind==ControlType.Document;
            bool writable=false, readOnly=false, text=false,richEdit=false;
            object pat;
            if((edit || doc || kind==ControlType.ComboBox || kind==ControlType.Custom || kind==ControlType.Pane)
                && e.TryGetCurrentPattern(ValuePattern.Pattern,out pat)){
                readOnly=((ValuePattern)pat).Current.IsReadOnly;writable=!readOnly;
            }
            input=Editable(edit,doc,false,writable,readOnly,hasCaret,blocked);
            if(input){target=e;runtime=e.GetRuntimeId();}
            if(e.TryGetCurrentPattern(TextPattern.Pattern,out pat)){
                text=true;
                var r=((TextPattern)pat).GetSelection();
                if(r.Length==1) {
                    var ro=r[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                    if(ro is bool){richEdit=!(bool)ro;readOnly|=(bool)ro;}
                    if(edit || doc || richEdit)savedRange=r[0];
                }
            }
            input=Editable(edit,doc,text,writable||richEdit,readOnly,hasCaret,blocked);
            if(input){target=e;runtime=e.GetRuntimeId();}
        }catch(Exception ex){
            if(target==null || runtime==null){uncertain=hasCaret || input || web;input=false;}
            DeliveryTrace.Record(host+" capture-error="+ex.GetType().Name);
        }
    }
    bool SameWindow(){
        uint now;return top!=IntPtr.Zero && IsWindow(top) && GetWindowThreadProcessId(top,out now)==thread && now==pid;
    }
    internal void BringBack(){
        if(!CanInsert || native || !SameWindow())return;
        if(IsIconic(top))ShowWindowAsync(top,9);
        if(GetForegroundWindow()!=top)SetForegroundWindow(top);
    }
    bool FocusMatches(){
        if(!SameWindow() || GetForegroundWindow()!=top || runtime==null)return false;
        AutomationElement e=AutomationElement.FocusedElement;
        return e!=null && !e.Current.IsPassword && e.Current.IsEnabled &&
            runtime.SequenceEqual(e.GetRuntimeId()) && e.Current.HasKeyboardFocus && GetForegroundWindow()==top;
    }
    Result IntoEdit(string text,CancellationToken cancel){
        if(start<0 || end<start || !IsWindowEnabled(top) || !IsWindowEnabled(field) || !IsWindow(field) || GetAncestor(field,2)!=top || Class(field)!=cls || (Style(field,-16)&0x820)!=0)return Result.Held;
        IntPtr unused;
        if(SelectEdit(field,0xb1,(IntPtr)start,(IntPtr)end,2,400,out unused)==IntPtr.Zero)return Result.Held;
        if(cancel.IsCancellationRequested || !SameWindow() || !IsWindowEnabled(field) || !IsWindowEnabled(top) || GetAncestor(field,2)!=top || (Style(field,-16)&0x820)!=0)return Result.Held;
        return WriteEdit(field,0xc2,(IntPtr)1,text,2,900,out unused)!=IntPtr.Zero ? Result.Inserted : Result.Held;
    }
    internal static bool ModifiersDown(){
        foreach(var k in new[]{0x01,0x02,0x10,0x11,0x12,0x5b,0x5c})if(GetAsyncKeyState(k)<0)return true;
        return false;
    }
    internal static Input[] PasteKeys(){
        return new[]{
            new Input{type=1,vk=0x11,scan=0x1d},
            new Input{type=1,vk=0x56,scan=0x2f},
            new Input{type=1,vk=0x56,scan=0x2f,flags=2},
            new Input{type=1,vk=0x11,scan=0x1d,flags=2}
        };
    }
    Result Hold(string why){
        DeliveryTrace.Record(host+" hold="+why);
        return Result.Held;
    }
    // Listen only to this control, for the duration of a single paste. No reading its value.
    Result Paste(string text,IntPtr owner,CancellationToken cancel){
        int changed=0;
        bool watching=false;
        AutomationEventHandler onChange=delegate{Interlocked.Exchange(ref changed,1);};
        var lease=new PasteLease(owner);
        try{
            try{
                Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent,target,TreeScope.Element,onChange);
                watching=true;
            }catch{}
            if(cancel.IsCancellationRequested || !FocusMatches() || ModifiersDown())return Hold("before-paste");
            if(!lease.Put(text))return Result.ClipboardBusy;
            // A delayed clipboard provider may have allowed the user to switch fields.
            if(cancel.IsCancellationRequested || !FocusMatches() || ModifiersDown() ||
                GetForegroundWindow()!=top || cancel.IsCancellationRequested)return Hold("focus-changed");
            Input[] keys=PasteKeys();
            if(!lease.StillOurs())return Result.ClipboardChanged;
            Interlocked.Exchange(ref changed,0);
            uint n=SendInput((uint)keys.Length,keys,40);
            if(n!=keys.Length){
                // Release only keys pressed by this incomplete chord. Never replay a paste.
                if(n>0){
                    Input[] releases=n==2?new[]{keys[2],keys[3]}:new[]{keys[3]};
                    SendInput((uint)releases.Length,releases,40);
                    if(n>=2)Thread.Sleep(500);
                }
                DeliveryTrace.Record(host+" paste-keys="+n);
                return n==0?Result.Held:Result.Partial;
            }
            for(int i=0;i<24;i++){
                Thread.Sleep(40);
                if(i>=4 && Volatile.Read(ref changed)!=0)break;
            }
            bool observed=Volatile.Read(ref changed)!=0;
            DeliveryTrace.Record(host+" ctrl-v=sent text-event="+(!watching?"unsupported":observed?"yes":"none"));
            return observed?Result.Inserted:Result.Unconfirmed;
        }finally{
            lease.Dispose();
            DeliveryTrace.Record(host+" clipboard="+lease.Restored);
            if(watching)try{Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent,target,onChange);}catch{}
        }
    }
    public Result Deliver(string text,CancellationToken cancel,IntPtr owner=default(IntPtr)){
        if(blocked)return Result.Blocked;
        if(uncertain || cancel.IsCancellationRequested)return Hold("uncertain");
        if(!input)return Result.Copy;
        if(!SameWindow())return Hold("window");
        try{
            if(native)return IntoEdit(text,cancel);
            if(target==null || runtime==null || !target.GetRuntimeId().SequenceEqual(runtime))return Hold("identity");
            for(int i=0;i<30 && ModifiersDown();i++)Thread.Sleep(50);
            if(cancel.IsCancellationRequested || ModifiersDown())return Hold("keys-down");
            BringBack();
            for(int i=0;i<15 && GetForegroundWindow()!=top;i++)Thread.Sleep(30);
            if(cancel.IsCancellationRequested || GetForegroundWindow()!=top)return Hold("background");
            bool refocus=!FocusMatches();
            if(refocus){
                if(target.Current.IsOffscreen || !target.Current.IsEnabled || target.Current.IsPassword)return Hold("inactive");
                target.SetFocus();
                for(int i=0;i<14 && !FocusMatches();i++)Thread.Sleep(40);
            }
            if(!FocusMatches() || cancel.IsCancellationRequested)return Hold("focus");
            if(savedRange!=null && (!web || refocus)){try{savedRange.Select();}catch{}}
            if(web)return Paste(text,owner,cancel);
            Input[] keys=new Input[text.Length*2];
            for(int i=0;i<text.Length;i++){
                keys[2*i]=new Input{type=1,scan=text[i],flags=4};
                keys[2*i+1]=new Input{type=1,scan=text[i],flags=6};
            }
            if(cancel.IsCancellationRequested || !FocusMatches() || ModifiersDown() || GetForegroundWindow()!=top)return Result.Held;
            uint n=SendInput((uint)keys.Length,keys,40);
            return n==keys.Length ? Result.Unconfirmed : (n==0 ? Result.Held : Result.Partial);
        }catch(Exception ex){return Hold(ex.GetType().Name);}
    }
}
