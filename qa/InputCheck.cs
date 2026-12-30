using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading;
using System.Diagnostics;
class InputCheck {
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);}
    static void Pump(int ms){
        var watch=Stopwatch.StartNew();
        do{Application.DoEvents();Thread.Sleep(2);}while(watch.ElapsedMilliseconds<ms);
    }
    static void OpenFixture(HistoryPopup p,Form owner){
        p.Open(owner);
        // All button messages are local to the fixture. The guard reads
        // physical mouse state, which isn't related to these messages.
        var binding=BindingFlags.NonPublic|BindingFlags.Instance;
        ((System.Windows.Forms.Timer)typeof(HistoryPopup).GetField("guard",binding).GetValue(p)).Stop();
        Pump(50);
    }
    static void Key(IntPtr hwnd,Keys key){
        Check(PostMessage(hwnd,0x100,(IntPtr)key,(IntPtr)1),"keydown");
        Check(PostMessage(hwnd,0x100,(IntPtr)key,(IntPtr)0x40000001),"repeat");
        Check(PostMessage(hwnd,0x101,(IntPtr)key,(IntPtr)1),"keyup");
        Pump(65);
    }
    static void Dots(HistoryPopup p){
        int xy=258|(136<<16);
        SendMessage(p.Handle,0x201,(IntPtr)1,(IntPtr)xy);
        SendMessage(p.Handle,0x202,IntPtr.Zero,(IntPtr)xy);
        Pump(55);
        Check(p.Focused,"menu keyboard focus");
    }
    static void Keyboard(Form owner){
        var h=new History(Path.Combine(Environment.CurrentDirectory,"keytests",Guid.NewGuid().ToString("N")));
        h.Add("last");h.Add("target");h.Add("first");
        using(var p=new HistoryPopup(h,delegate{throw new Exception("unexpected copy");},owner.Bounds,1f)){
            OpenFixture(p,owner);

            Console.WriteLine("before menu owner="+owner.Focused+" p="+p.Focused+" foreground owner="+(Destination.GetForegroundWindow()==owner.Handle)+" fg null="+(Destination.GetForegroundWindow()==IntPtr.Zero)+" active owner="+(GetActiveWindow()==owner.Handle));
            Check(owner.Focused && !p.Focused,"start focus");
            Dots(p);
            Pump(550);
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            typeof(HistoryPopup).GetMethod("OnMouseMove",flags).Invoke(p,new object[]{new MouseEventArgs(MouseButtons.None,0,180,210,0)});
            Pump(1050);
            var hint=(Form)typeof(HistoryPopup).GetField("hint",flags).GetValue(p);
            foreach(string k in new[]{"menu","lit","pointer","pressed","opening","tip","shift"})
                Console.Write(k+"="+typeof(HistoryPopup).GetField(k,flags).GetValue(p)+" ");
            Console.WriteLine("focused="+p.Focused+" disposed="+p.IsDisposed);
            Console.WriteLine("stored owner="+((IntPtr)typeof(HistoryPopup).GetField("previousWindow",flags).GetValue(p)==owner.Handle)+" active menu="+(GetActiveWindow()==p.Handle)+" foreground menu="+(Destination.GetForegroundWindow()==p.Handle)+" fg null="+(Destination.GetForegroundWindow()==IntPtr.Zero));
            Check(hint!=null && IsWindowVisible(hint.Handle) && p.Focused,"menu waiting for shortcut with hint");
            Key(p.Handle,Keys.P);Check(h.Items[1].Pinned && !h.Items[0].Pinned && !h.Items[2].Pinned && hint.IsDisposed,"pin only targeted");
            Console.WriteLine("after P menu focused="+p.Focused+" owner focused="+owner.Focused);
            Check(!p.Focused && owner.Focused,"return focus");
            Key(p.Handle,Keys.Delete);Check(h.Items.Count==3,"no delete outside menu");
            Dots(p);Key(p.Handle,Keys.P);Check(h.Items[1].Pinned,"P cannot unpin");
            Key(p.Handle,Keys.U);Check(!h.Items[1].Pinned,"unpin with U");
            Dots(p);Key(p.Handle,Keys.Escape);Check(h.Items.Count==3 && !p.Focused,"escape");
            Dots(p);owner.Activate();owner.Focus();Pump(45);Key(p.Handle,Keys.Delete);
            Check(h.Items.Count==3 && owner.Focused && (int)typeof(HistoryPopup).GetField("menu",flags).GetValue(p)==-1,"switch away");
            Dots(p);Key(p.Handle,Keys.Delete);
            Check(h.Items.Count==2 && h.Items[1].Text=="last" && h.Items[0].Text=="first","Delete exactly one");
            Check(new History(h.Folder).Items.Count==2,"persistent Delete");
            Console.WriteLine("OK menu-only P, U, Esc, Delete, key repeat suppressed, target and restored focus");
            p.Close();
        }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr handle,int index,System.Text.StringBuilder buffer,int bytes,out int needed);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    static void Test(){
        // Bind before WinForms or STA initialisation. A separate window station
        // suppresses IsWindowVisible even for correctly shown windows.
        var fixture="DictationInput"+Guid.NewGuid().ToString("N");
        IntPtr desktop=CreateDesktop(fixture,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        Check(desktop!=IntPtr.Zero && SetThreadDesktop(desktop),"bind isolated desktop");
        int needed;
        var name=new System.Text.StringBuilder(256);
        Check(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,512,out needed) &&
              name.ToString()==fixture,"worker desktop isolation");
        Console.WriteLine("Verified private desktop.");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Console.WriteLine("scale 1, wheel lines "+SystemInformation.MouseWheelScrollLines);
        var h=new History(Path.Combine(Environment.CurrentDirectory,"empty"));
        for(int i=0;i<20;i++)h.Items.Add(new Entry{Text="Фраза "+i+" "+new string('Щ',12000)});
        using(var owner=new Form{StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(350,550,194,66)}){
            owner.Show();owner.Activate();owner.Focus();Pump(30);
            Keyboard(owner);Pump(150);owner.Activate();owner.Focus();Pump(60);
            for(int i=0;i<6;i++){
                string result="";
                Theme.Apply(new Theme(false,Color.Red,null,false,i%2==0));
                using(var p=new HistoryPopup(h,delegate(string s){result=s;},owner.Bounds,1f)){
                    OpenFixture(p,owner);
                    var ptr=p.Handle;
                    Check(p.Visible && !p.IsDisposed,"open");
                    Check(SendMessage(ptr,0x21,IntPtr.Zero,IntPtr.Zero).ToInt32()==3,"no activate");
                    if(i==0){
                        var binding=BindingFlags.NonPublic|BindingFlags.Instance;
                        int dots=258|(60<<16);
                        var move=typeof(HistoryPopup).GetMethod("OnMouseMove",binding);
                        move.Invoke(p,new object[]{new MouseEventArgs(MouseButtons.None,0,258,60,0)});
                        Pump(120);
                        SendMessage(ptr,0x201,(IntPtr)1,(IntPtr)dots);
                        SendMessage(ptr,0x202,IntPtr.Zero,(IntPtr)dots);
                        Pump(660);
                        Check((int)typeof(HistoryPopup).GetField("menu",binding).GetValue(p)==0,"compact menu");
                        Console.WriteLine("opening="+typeof(HistoryPopup).GetField("opening",binding).GetValue(p)+" disposed="+p.IsDisposed+" syncing="+typeof(HistoryPopup).GetField("syncing",binding).GetValue(p));
                        Check(!(bool)typeof(HistoryPopup).GetField("opening",binding).GetValue(p),"opening settled");
                        // WM_MOUSEMOVE would arm native TrackMouseEvent and synthesize
                        // a leave, since this isolated desktop has no physical mouse.
                        move.Invoke(p,new object[]{new MouseEventArgs(MouseButtons.None,0,185,130,0)});
                        var wait=Stopwatch.StartNew();
                        while(!p.IsDisposed && !(bool)typeof(HistoryPopup).GetField("tip",binding).GetValue(p) && wait.ElapsedMilliseconds<1800)Pump(10);
                        Check(!p.IsDisposed,"popup disposed before tip");
                        Console.WriteLine("hint after "+wait.ElapsedMilliseconds+" ms");
                        Pump(180);
                        var hint=(Form)typeof(HistoryPopup).GetField("hint",binding).GetValue(p);
                        foreach(string key in new[]{"hover","lit","pressed","pointer","tip","shift","syncing"})
                            Console.Write(key+"="+typeof(HistoryPopup).GetField(key,binding).GetValue(p)+" ");
                        Console.WriteLine(hint==null?"null":hint.Bounds.ToString());
                        Check(hint!=null && IsWindowVisible(hint.Handle) && hint.Width==278 && hint.Height==72,"tooltip geometry");
                        Check(p.Focused && (int)typeof(HistoryPopup).GetField("menu",binding).GetValue(p)==0,"hint took focus");
                        Check((bool)typeof(HistoryPopup).GetField("tip",binding).GetValue(p),"tooltip missing");
                        move.Invoke(p,new object[]{new MouseEventArgs(MouseButtons.None,0,243,130,0)});
                        Pump(70);
                        SendMessage(ptr,0x201,(IntPtr)1,(IntPtr)dots);
                        SendMessage(ptr,0x202,IntPtr.Zero,(IntPtr)dots);
                        Check(!(bool)typeof(HistoryPopup).GetField("tip",binding).GetValue(p),"tip did not close");
                        Check((int)typeof(HistoryPopup).GetField("menu",binding).GetValue(p)==-1 && h.Items.Count==20,"menu dismissed");
                        Console.WriteLine("OK opening, delayed hover hint, moving highlight, dismissal");
                    }
                    Point where=p.PointToScreen(new Point(40,100));
                    SendMessage(ptr,0x20A,(IntPtr)(-120<<16),(IntPtr)(where.X|(where.Y<<16)));
                    var end=Stopwatch.StartNew();
                    var scroll=typeof(HistoryPopup).GetField("offset",BindingFlags.NonPublic|BindingFlags.Instance);
                    int expected=SystemInformation.MouseWheelScrollLines*16,n;
                    do{Pump(20);n=(int)scroll.GetValue(p);}while(n!=expected && end.ElapsedMilliseconds<1200);
                    Check(n==expected,"scroll "+n);
                    int xy=45|((140-n)<<16);
                    SendMessage(ptr,0x201,(IntPtr)1,(IntPtr)xy);
                    SendMessage(ptr,0x202,IntPtr.Zero,(IntPtr)xy);
                    Pump(20);
                    Check(result==h.Items[1].Text && p.IsDisposed,"copy on WM_LBUTTONUP "+result.Length);
                    Check(owner.OwnedForms.Length==0,"leftover owner");
                }
            }
        }
        Console.WriteLine("OK private desktop, 6 open/wheel/down/up/close cycles, no activation, no visible desktop access");
    }
    static int Main(){
        try{

            Exception fault=null;
            var thread=new Thread(new ThreadStart(delegate{try{Test();}catch(Exception e){fault=e;}}));
            thread.Start();
            if(!thread.Join(15000))return 3;
            if(fault!=null)throw new Exception("Test failed",fault);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 2;}
    }
}
