using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal class LayerCheck {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder buffer,int bytes,out int needed);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr OpenDesktop(string name,uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr handle,int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int w,int h,uint flags);
    static string desktop;
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);}
    static void Pump(int ms){
        var watch=Stopwatch.StartNew();
        do{Application.DoEvents();Thread.Sleep(2);}while(watch.ElapsedMilliseconds<ms);
    }
    static bool Above(IntPtr high,IntPtr low){
        for(int i=0;i<80 && low!=IntPtr.Zero;i++){
            low=GetWindow(low,3);if(low==high)return true;
        }
        return false;
    }
    class Toast:Form {
        internal Toast(Rectangle rect){
            ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;Bounds=rect;TopMost=true;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
    }
    static void CompetingProcess(){
        using(var toast=new Toast(new Rectangle(360,550,200,60))){
            toast.Show();
            Check(SetWindowPos(toast.Handle,(IntPtr)(-1),0,0,0,0,0x13),"external toast priority");
            Console.WriteLine(toast.Handle.ToInt64());Console.Out.Flush();
            var done=System.Threading.Tasks.Task.Run(()=>Console.ReadLine());
            var clock=Stopwatch.StartNew();
            while(!done.IsCompleted && clock.ElapsedMilliseconds<6000)Pump(5);
            toast.Close();
        }
    }
    static object Field(Widget w,string name){return typeof(Widget).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);}
    static void Invoke(Widget w,string name,params object[] args){typeof(Widget).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(w,args);}
    static HistoryPopup OpenFixture(Widget w){
        Invoke(w,"ShowHistory");
        var p=(HistoryPopup)Field(w,"popup");
        Check(p!=null,"fixture panel created");
        // A physical click outside the private fixture is unrelated to Z order.
        var guard=typeof(HistoryPopup).GetField("guard",BindingFlags.Instance|BindingFlags.NonPublic);
        ((System.Windows.Forms.Timer)guard.GetValue(p)).Stop();
        return p;
    }
    static void CheckPanelMotion(Widget w) {
        var saved=w.Bounds;
        var work=Screen.FromRectangle(saved).WorkingArea;
        foreach(var inset in new[]{new Point(306,80),new Point(306,255),new Point(357,151),new Point(194,0)}){
            w.Location=new Point(work.Right-inset.X,work.Bottom-w.Height-inset.Y);
            var home=w.Bounds;
            var panel=OpenFixture(w);
            var at=panel.Bounds;
            int moves=0,panels=0;
            EventHandler count=delegate{moves++;};
            EventHandler countPanel=delegate{panels++;};
            w.LocationChanged+=count;
            panel.LocationChanged+=countPanel;
            try{
                for(int n=0;n<100;n++){Invoke(w,"MaintainOrder");Pump(2);}
                Console.WriteLine("Open history at {0}: backdrop={1}, checks=100, widget moves={2}, panel moves={3}",home.Location,panel.Owner!=w,moves,panels);
                Check(w.Bounds==home && panel.Bounds==at && moves==0 && panels==0,"panel alone moved");
                // Simulate an extra utility surface that follows the drop shadow.
                // Its bounds overlap history but its owner is the widget group.
                using(var shadow=new Toast(at)){
                    shadow.Owner=panel.Owner;shadow.Show();
                    for(int i=0;i<32;i++){
                        var box=panel.Bounds;box.Offset(2,2);
                        Check(SetWindowPos(shadow.Handle,(IntPtr)(-1),box.X,box.Y,box.Width,box.Height,0x10),"shadow placement");
                        Invoke(w,"MaintainOrder");
                    }
                    Check(moves==0 && panels==0 && w.Bounds==home && panel.Bounds==at,"following surface moved the panel "+moves+" times");
                }
            }finally{
                panel.LocationChanged-=countPanel;
                w.LocationChanged-=count;
                Invoke(w,"CloseHistory");
            }
            Invoke(w,"MaintainOrder");
            Check(w.Bounds==home && ((WidgetLayer)Field(w,"layer")).SavedPlace==home.Location,"position after close");
        }
        w.Bounds=saved;
    }
    static void Test(){
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Program.Ready=new EventWaitHandle(false,EventResetMode.ManualReset);
        using(var w=new Widget(Path.Combine(Environment.CurrentDirectory,"synthetic-widget"))){
            w.Location=new Point(350,550);w.Show();Pump(100);
            Check(Program.Ready.WaitOne(0),"ready");
            var menu=(ContextMenuStrip)Field(w,"menu");
            typeof(ContextMenuStrip).GetMethod("OnOpening",BindingFlags.NonPublic|BindingFlags.Instance)
                .Invoke(menu,new object[]{new System.ComponentModel.CancelEventArgs()});
            Check(menu.Items.Count==5 && menu.Items[1].Text==Ui.Text("Скрыть виджет","Hide widget")
                && menu.Items[2]==Field(w,"contextItem") && menu.Items[3]==Field(w,"startupItem")
                && menu.Items[4].Text==Ui.Text("Выход","Exit"),"compact menu and startup position");
            Console.WriteLine("OK five commands, startup immediately after window context");
            var timer=(System.Windows.Forms.Timer)Field(w,"timer");
            var original=w.Bounds;
            Invoke(w,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,25,25,0));
            w.Capture=false;
            bool released=!(bool)Field(w,"pressed") && !(bool)Field(w,"dragging") && Field(w,"mic")==null;
            FormClosingEventHandler cancelClose=delegate(object sender,FormClosingEventArgs e){e.Cancel=true;};
            w.FormClosing+=cancelClose;
            w.Close();
            w.FormClosing-=cancelClose;
            Check(!w.IsDisposed && !(bool)Field(w,"ending") && timer.Enabled && ((NotifyIcon)Field(w,"tray")).Visible,"aborted close");
            Check(released,"capture loss");
            Console.WriteLine("OK lost capture and cancelled close");
            int activations=0;
            w.Activated+=delegate{activations++;};
            timer.Stop();
            CheckPanelMotion(w);
            var si=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,desktop){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            };
            using(var child=Process.Start(si)){
                var line=child.StandardOutput.ReadLine();
                Check(line!=null,"fixture launch");
                IntPtr toast=(IntPtr)long.Parse(line);
                // A passive notification can appear behind the widget. Require an
                // actual overlap in Z order before starting the recovery check.
                if(!Above(toast,w.Handle)){
                    Check(SetWindowPos(w.Handle,toast,0,0,0,0,0x13),"start widget below toast");
                    Console.WriteLine("Passive window launched behind widget, initialized below this topmost fixture");
                }
                Check(Above(toast,w.Handle),"precondition: competing process must cover widget");
                Check(activations==0,"widget activated before raise");
                var watch=Stopwatch.StartNew();
                while(!Above(w.Handle,toast) && watch.ElapsedMilliseconds<240)Pump(1);
                bool events=Above(w.Handle,toast);
                Console.WriteLine("external notification, event-only return="+events+" ms="+watch.ElapsedMilliseconds);
                timer.Start();Pump(130);
                Check(Above(w.Handle,toast),"return above other PID");
                Check(w.Bounds==original && activations==0,"widget moved or took focus");
                var pop=OpenFixture(w);Pump(70);
                Check(pop.Visible && Above(pop.Handle,w.Handle),"popup order");
                Check(SetWindowPos(toast,(IntPtr)(-1),pop.Left+18,pop.Top+80,230,60,0x10),"move test toast");
                if(!Above(toast,pop.Handle))Check(SetWindowPos(w.Handle,toast,0,0,0,0,0x13),"place below toast");
                Check(Above(toast,pop.Handle),"toast must cover history first");
                Pump(170);
                Check(Above(pop.Handle,toast) && Above(w.Handle,toast),"history above toast");
                if(pop.Owner!=w)Check(Above(pop.Handle,pop.Owner.Handle) && Above(pop.Owner.Handle,w.Handle),"glass order");
                Check(activations==0 && w.Bounds==original,"widget activated or moved while raising history");
                Console.WriteLine("OK popup/blur/widget above second process, no widget activation or position change");
                Invoke(w,"CloseHistory");
                child.StandardInput.WriteLine("done");Check(child.WaitForExit(2000),"fixture exit");
            }
            timer.Stop();
            var layer=(WidgetLayer)Field(w,"layer");
            var work=Screen.FromRectangle(original).WorkingArea;
            var toastBox=new Rectangle(original.Left-55,original.Top-20,original.Width+110,original.Height+40);
            layer.Avoid(null,work,new[]{toastBox});
            Check(!w.Bounds.IntersectsWith(toastBox) && layer.SavedPlace==original.Location,"escape system toast");
            var temp=w.Bounds;
            layer.Avoid(null,work,new[]{toastBox});
            Check(temp==w.Bounds,"no oscillation");
            layer.Avoid(null,work,new Rectangle[0]);
            Check(w.Bounds==original && activations==0,"restore after toast");
            var panel=OpenFixture(w);
            var panelAt=panel.Bounds;
            layer.Avoid(panel,work,new[]{toastBox});
            Check(!w.Bounds.IntersectsWith(toastBox) && !panel.Bounds.IntersectsWith(toastBox),"history must follow");
            Check(w.Left-original.Left==panel.Left-panelAt.Left && w.Top-original.Top==panel.Top-panelAt.Top,"panel delta");
            if(panel.Owner!=w)Check(panel.Owner.Bounds==panel.Bounds,"backdrop follows");
            var away=w.Bounds;
            var panelAway=panel.Bounds;
            for(int i=0;i<100;i++){
                layer.Avoid(panel,work,new[]{toastBox});
                Check(w.Bounds==away && panel.Bounds==panelAway && layer.SavedPlace==original.Location,"oscillated under a persistent banner");
            }
            layer.Avoid(panel,work,new Rectangle[0]);
            Check(w.Bounds==original && panel.Bounds==panelAt && activations==0,"restore panel");
            Invoke(w,"CloseHistory");
            Console.WriteLine("OK simulated persistent system-layer obstruction, panel and original position restored");
            using(var rival=new Toast(new Rectangle(380,550,200,60))){
                rival.Show();
                for(int i=0;i<30;i++){
                    Check(SetWindowPos(rival.Handle,(IntPtr)(-1),0,0,0,0,0x13),"request top");
                    Check(Above(rival.Handle,w.Handle),"topmost contender "+i);
                    Invoke(w,"MaintainOrder");
                    Check(Above(w.Handle,rival.Handle),"restore "+i);
                }
                Console.WriteLine("OK 30 simulated repeated topmost interruptions");
                var monitor=Screen.FromRectangle(w.Bounds).Bounds;
                rival.Bounds=monitor;
                Check(WidgetLayer.Fullscreen(rival.Handle,monitor),"full client");
                Check(!WidgetLayer.Fullscreen(rival.Handle,new Rectangle(monitor.Right,monitor.Top,monitor.Width,monitor.Height)),"other screen");
                Invoke(w,"ApplyOrder",rival.Handle);Check(!w.Visible,"yield");
                rival.Height-=37;
                Invoke(w,"ApplyOrder",rival.Handle);Check(w.Visible && w.Bounds==original,"return");
                w.Hide();Invoke(w,"ApplyOrder",rival.Handle);Check(!w.Visible,"manual hide");
                Console.WriteLine("OK fullscreen yield, restore, separate monitor, work area and manual hide");
            }
            w.Close();
        }
        Program.Ready.Dispose();
    }
    static int Main(string[] args){
        try{
            // A noninteractive station suppresses both native visibility and SysShadow.
            // Use an undisplayed desktop and bind the actual UI thread before WinForms.
            // The child joins this same fixture. Never switch the input desktop.
            const string prefix="DictationLayer";
            desktop=args.Length==0?prefix+Guid.NewGuid().ToString("N"):args[0];
            Guid token;
            Check(desktop.StartsWith(prefix) && Guid.TryParseExact(desktop.Substring(prefix.Length),"N",out token),"test only");
            IntPtr target=args.Length==0?CreateDesktop(desktop,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero)
                                           :OpenDesktop(desktop,0,false,0x1ff);
            Check(target!=IntPtr.Zero && SetThreadDesktop(target),"attach test desktop");
            var actual=new StringBuilder(160);int bytes;
            Check(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,actual,320,out bytes)
                && actual.ToString()==desktop,"worker desktop isolation");
            if(args.Length==0)Test();else CompetingProcess();
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 2;}
    }
}
