using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Coordinates are shared by hit testing and rendering. At 96 dpi the Win10
// narrow clipboard menu is 113 x 121 with 34-pixel items and a 9-pixel separator.
internal sealed partial class HistoryPopup {
    readonly Timer effects=new Timer{Interval=15},tipTimer=new Timer{Interval=800};
    readonly System.Diagnostics.Stopwatch elapsed=System.Diagnostics.Stopwatch.StartNew();
    int Now {get{return (int)elapsed.ElapsedMilliseconds;}}
    Point pointer;
    int lit=None,opened,downAt,tipChanged,tipHidden=-10000,shift;
    bool tip,opening;
    bool syncing;
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    HistoryHint hint;
    int[] lightPixels;
    bool Moving {get{return Visible && animate && !Theme.Current.HighContrast;}}
    Rectangle Button(int index){
        return new Rectangle(view.Right-Px(32),Tile(index).Top+Px(2),Px(26),Px(26));
    }
    Rectangle Flyout(){
        var button=Button(menu);
        int height=Px(121),right=view.Right-Px(6),y=Tile(menu).Top+Px(32);
        if(y+height>view.Bottom)y=button.Top-Px(4)-height;
        return new Rectangle(right-Px(113),Clamp(y,view.Top,view.Bottom-height),Px(113),height);
    }
    Rectangle CommandBox(int cmd){
        var box=Flyout();
        int y=cmd==DeleteCommand?5:cmd==PinCommand?39:82;
        return Rectangle.FromLTRB(box.Left+Px(1),box.Top+Px(y),box.Right-Px(1),box.Top+Px(y+34));
    }
    static bool IsCommand(int id){return id<=DeleteCommand && id>=ClearCommand;}
    // Recorded Windows 10 flyout: first visible frame shows half the height,
    // the whole menu moves as a unit behind a stationary rectangular clip.
    static readonly int[] times={0,6,12,18,29,47,65,82,100,124,153,182,235,294,365,495};
    static readonly double[] remaining={61,54,48,43,34,25,19,15,12,9,7,5.5,3.3,1.8,.65,0};
    internal static double Travel(int ms){
        for(int i=1;i<times.Length;i++){
            if(ms>=times[i])continue;
            double part=(double)(ms-times[i-1])/(times[i]-times[i-1]);
            return remaining[i-1]+(remaining[i]-remaining[i-1])*part;
        }
        return 0;
    }
    bool Advance(){
        int now=Now;
        if(!Moving || now-opened>=495)opening=false;
        bool fading=false;
        if(hint!=null){
            float alpha=Moving?Math.Min(1,(now-tipChanged)/(tip?165f:100f)):1;
            if(!tip && alpha>=1)DisposeHint();
            else{
                hint.OpacityLevel(tip?alpha:1-alpha);
                fading=alpha<1;
            }
        }
        RefreshPage();
        return opening || fading || (IsCommand(pressed) && now-downAt<175);
    }
    void SetupMotion(){
        effects.Tick+=delegate{if(!Advance())effects.Stop();};
        tipTimer.Tick+=delegate{
            tipTimer.Stop();
            if(pressed==None && IsCommand(hover) && hover==lit && Hit(pointer)==hover){
                ShowHint();RefreshPage();
            }
        };
    }
    // Let high-refresh displays present the fast first 100 ms of the slide.
    // Wait for composition off the UI thread, with a timer for remote sessions.
    void Wake(){
        if(!Moving || effects.Enabled || syncing)return;
        syncing=true;
        int before=Now;
        Task.Run(delegate{
            bool ok=false;
            try{ok=DwmFlush()==0;}catch(EntryPointNotFoundException){}
            try{
                // Explicit dispatch is needed even without a WinForms sync context.
                // The worker never reads or renders a Direct2D surface.
                BeginInvoke((MethodInvoker)delegate{
                    syncing=false;
                    if(IsDisposed || Disposing || !Visible)return;
                    if(!ok || Now-before<2){effects.Start();return;}
                    if(Advance())Wake();
                });
            }catch(InvalidOperationException){} // the panel was closed in the meantime
        });
    }
    void DisposeHint(){
        if(hint!=null){hint.Dispose();hint=null;}
    }
    void HideHint(bool immediate){
        tipTimer.Stop();
        if(tip){tip=false;tipChanged=tipHidden=Now;}
        if(immediate || !Moving)DisposeHint();
        else if(hint!=null)Wake();
    }
    void ResetLight(){
        lit=None;opening=false;shift=0;effects.Stop();HideHint(true);
    }
    void ShowCommands(int index){
        ResetLight();menu=index;editFailed=false;
        TakeMenuFocus();
        opened=Now;opening=Moving;Wake();
    }
    // The local menu is the only keyboard target. No global hotkeys or hooks.
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    IntPtr previousWindow;
    uint previousProcess,previousThread;
    Keys armed;
    void TakeMenuFocus(){
        if(!Visible || !IsHandleCreated)return;
        var previous=GetActiveWindow();
        if(previous==IntPtr.Zero || previous==Handle)previous=Destination.GetForegroundWindow();
        if(previous!=Handle){
            previousWindow=previous;
            previousThread=GetWindowThreadProcessId(previous,out previousProcess);
        }
        SetForegroundWindow(Handle);
        SetActiveWindow(Handle);
        SetFocus(Handle);
    }
    void ReleaseMenuFocus(){
        armed=Keys.None;
        var previous=previousWindow;previousWindow=IntPtr.Zero;
        if(previous==IntPtr.Zero || !IsHandleCreated)return;
        uint pid,local;
        if(previousThread==0 || GetWindowThreadProcessId(previous,out pid)!=previousThread || pid!=previousProcess)return;
        if(GetWindowThreadProcessId(Handle,out local)==previousThread){
            if(GetActiveWindow()==Handle)SetActiveWindow(previous);
        }else if(Destination.GetForegroundWindow()==Handle)SetForegroundWindow(previous);
    }
    void HideCommands(){
        menu=None;editFailed=false;hover=None;
        ResetLight();ReleaseMenuFocus();
    }
    protected override void OnDeactivate(EventArgs e){
        previousWindow=IntPtr.Zero;
        if(menu!=None && !Disposing && !IsDisposed){HideCommands();RefreshPage();}
        base.OnDeactivate(e);
    }
    bool MenuKey(Keys key,bool down,bool repeated){
        if(menu==None || !Focused || pressed!=None)return false;
        bool pinned=entries[menu].Pinned;
        if(key!=Keys.Delete && key!=Keys.P && key!=Keys.U && key!=Keys.Escape)return false;
        if(down){
            if(!repeated && armed==Keys.None)armed=key;
            return true;
        }
        // Commit on release so auto-repeat cannot delete the following item
        // or type a held key into the editor as focus is restored.
        if(armed!=key)return true;
        armed=Keys.None;
        if(key==Keys.Escape)HideCommands();
        else if(key==Keys.Delete || key==(pinned?Keys.U:Keys.P)){
            ResetLight();Edit(key==Keys.Delete?DeleteCommand:PinCommand);
        }
        hover=None;RefreshPage();return true;
    }
    protected override bool ProcessCmdKey(ref Message message,Keys keyData){
        if(message.Msg==0x100 && MenuKey(keyData,true,(message.LParam.ToInt64()&0x40000000)!=0))return true;
        return base.ProcessCmdKey(ref message,keyData);
    }
    void PressLight(Point position){
        pointer=position;HideHint(true);downAt=Now;
        lit=IsCommand(pressed)?pressed:None;
        if(lit!=None)Wake();
    }
    void TrackLight(Point position,int next){
        bool changed=hover!=next;
        var previous=pointer;
        pointer=position;hover=next;
        int target=IsCommand(next)?next:None;
        if(lit!=target){
            HideHint(false);
            lit=target;
            if(lit!=None && Visible && pressed==None){
                tipTimer.Interval=Now-tipHidden<1000?400:800;
                tipTimer.Start();
            }
            changed=true;
        }
        if(changed || (lit!=None && previous!=position))RefreshPage();
    }
    Size shadowSize;
    int[] shadowPixels;
    // Approximate the Gaussian integral over one axis of the rectangle.
    // Sample at pixel centres so fractional offsets never skip or double a row.
    static double Gaussian(double x){
        return .5+.5*Math.Tanh(.79788456*x*(1+.044715*x*x));
    }
    static double Coverage(double x,double extent,double sigma){
        return Gaussian(x/sigma)-Gaussian((x-extent)/sigma);
    }
    void Shadow(Rectangle box,float level){
        if(Theme.Current.HighContrast)return;
        int side=Px(26),top=Px(14);
        var area=new Rectangle(box.X-side,box.Y-top,box.Width+2*side,box.Height+top+Px(40));
        if(shadowSize!=box.Size){
            int width=area.Width;
            if(shadowPixels==null || shadowPixels.Length<width*area.Height)
                shadowPixels=new int[width*Math.Max(area.Height,Px(176))];
            var contact=new double[width];
            var ambient=new double[width];
            for(int x=0;x<width;x++){
                double dx=x-side+.5;
                contact[x]=42*Coverage(dx,box.Width,2.65*zoom);
                ambient[x]=52*Coverage(dx,box.Width,9.6*zoom);
            }
            for(int y=0;y<area.Height;y++){
                double dy=y-top+.5;
                double near=Coverage(dy-.5*zoom,box.Height,2.65*zoom);
                double far=Coverage(dy-12.7*zoom,box.Height,9.6*zoom);
                for(int x=0;x<width;x++)
                    shadowPixels[y*width+x]=(int)Math.Round(contact[x]*near+ambient[x]*far)<<24;
            }
            shadowSize=box.Size;
        }
        canvas.Light(area,shadowPixels,level);
    }
    void PaintDots(int index,Rectangle tile,Color ink,Color secondary){
        int id=More+index;
        bool hot=hover==id || (menu==index && opening && Now-opened<350 && Button(index).Contains(pointer));
        var dots=hot?(pressed==id?Color.FromArgb(204,ink):ink):secondary;
        canvas.Label("\uE10C",canvas.More,new Rectangle(Px(252),tile.Top+Px(9),Px(14),Px(14)),dots);
    }
    // Both Win+V samples have identical inner pixels. Keep diffuse light at
    // a fixed location, track the pointer with the 2-DIP rim and pulse on press.
    static readonly byte[] rimProfile={65,64,62,60,56,50,42,38,35,32,28,24,19,14,9,5,1,0};
    static readonly byte[] fillProfile={41,41,41,40,40,39,38,38,37,37,36,35,33,32,31,29,28,27,25,24,22,22,21,20,19,18,17,16,15,15,15,15};
    static double Falloff(double distance,byte[] profile){
        double p=Math.Min(profile.Length-1.00001,distance*.25);
        int i=(int)p;
        return (profile[i]+(profile[i+1]-profile[i])*(p-i))*255/212.0;
    }
    void Reveal(Rectangle r,bool down){
        var glow=new Point(r.Left+Px(20),r.Top+Px(10));
        int n=r.Width*r.Height;
        if(lightPixels==null || lightPixels.Length<n)lightPixels=new int[n];
        bool light=Theme.Current.Light;
        int border=Px(2);
        double wave=down?(Moving?Math.Min(1,(Now-downAt)/175.0):1):0;
        double radius=10+wave*105;
        double scale2=1.0/(zoom*zoom);
        int i=0;
        for(int y=0;y<r.Height;y++){
            double dy=r.Y+y+.5-pointer.Y,gy=r.Y+y+.5-glow.Y;
            for(int x=0;x<r.Width;x++){
                double dx=r.X+x+.5-pointer.X,gx=r.X+x+.5-glow.X;
                double d2=(dx*dx+dy*dy)*scale2;
                double g2=(gx*gx+gy*gy)*scale2;
                bool rim=x<border || y<border || x>=r.Width-border || y>=r.Height-border;
                double a=rim?Falloff(Math.Sqrt(d2),rimProfile):Falloff(Math.Sqrt(g2),fillProfile);
                if(down){
                    double band=(Math.Sqrt(d2)-radius)/13;
                    a=22+a*.48+44*Math.Max(0,1-band*band)*(1-.55*wave);
                }

                int alpha=(int)Math.Round(a*(light?.76:1));
                lightPixels[i++]=light?alpha<<24:unchecked(alpha*0x01010101);
            }
        }
        canvas.Light(r,lightPixels,1);
    }
    void PaintCommand(int command,string label,Color ink){
        Rectangle row=CommandBox(command);row.Offset(0,shift);
        var t=Theme.Current;
        if(command==ClearCommand && !canClear)ink=t.Disabled;
        else if(lit==command){
            if(t.HighContrast){canvas.Fill(row,SystemColors.Highlight);ink=SystemColors.HighlightText;}
            else Reveal(row,pressed==command);
        }
        canvas.Label(label,canvas.Command,
            new Rectangle(row.Left+Px(13),row.Top+Px(6),row.Width-Px(24),Px(21)),ink);
    }
    void PaintCommands(Color ink){
        var t=Theme.Current;
        Rectangle box=Flyout();
        int cut=opening && Moving?(int)Math.Round(zoom*Travel(Now-opened)):0;
        bool below=box.Top>=Button(menu).Bottom;
        shift=below?-cut:cut;
        Rectangle visible=box;
        visible.Height-=cut;
        if(!below)visible.Y+=cut;
        Color border=t.HighContrast?ink:Gray(t.Light?184:28);
        Color background=t.HighContrast?t.Background:Gray(t.Light?242:43);
        Shadow(visible,1);
        canvas.Clip(visible);
        canvas.Fill(box,background);
        PaintCommand(DeleteCommand,Ui.Text("Удалить","Delete"),ink);
        PaintCommand(PinCommand,entries[menu].Pinned?Ui.Text("Открепить","Unpin"):Ui.Text("Закрепить","Pin"),ink);
        canvas.Fill(new Rectangle(box.Left+Px(13),box.Top+Px(77)+shift,box.Width-2*Px(13),Px(1)),
            t.HighContrast?ink:Gray(128));
        PaintCommand(ClearCommand,Ui.Text("Очистить все","Clear all"),ink);
        Frame(visible,border,Px(1));
        canvas.Unclip();
    }
    void ShowHint(){
        string title,message;int width;
        if(lit==DeleteCommand){
            title=Ui.Text("Удалить (Delete)","Delete (Del)");width=302;
            message=Ui.Text("Окончательно удалить эту запись из истории\nдиктовок.",
                            "Permanently remove this entry from history.");
        }else if(lit==ClearCommand){
            title=Ui.Text("Очистить все","Clear all");width=312;
            message=Ui.Text("Удалить все диктовки из истории, кроме\nзакреплённых.",
                            "Delete all entries except pinned ones.");
        }else if(entries[menu].Pinned){
            title=Ui.Text("Открепить (U)","Unpin (U)");width=278;
            message=Ui.Text("Удалять эту диктовку при очистке истории\nили перезагрузке компьютера.",
                            "Remove this entry when you clear history\nor restart your PC.");
        }else{
            title=Ui.Text("Закрепить (P)","Pin (P)");width=278;
            message=Ui.Text("Сохранить эту диктовку при очистке\nистории или перезагрузке компьютера.",
                            "Keep this entry when you clear history\nor restart your PC.");
        }
        DisposeHint();
        var mouse=PointToScreen(pointer);
        var area=Screen.FromPoint(mouse).WorkingArea;
        int w=Px(width),h=Px(72);
        int x=Clamp(mouse.X,area.Left,area.Right-w);
        int y=mouse.Y-h-Px(12);
        if(y<area.Top)y=mouse.Y+Px(20);
        try{
            hint=new HistoryHint(this,new Rectangle(x,y,w,h),zoom,title,message,Moving);
            tip=true;tipChanged=Now;Wake();
        }catch(System.Runtime.InteropServices.COMException){DisposeHint();}
    }
    void PaintError(Color ink){
        if(!editFailed || menu==None)return;
        var t=Theme.Current;
        Rectangle panel=Flyout();
        var box=new Rectangle(Px(48),panel.Top>Px(43)?panel.Top-Px(37):panel.Bottom+Px(7),Px(232),Px(30));
        Shadow(box,.72f);
        canvas.Fill(box,t.HighContrast?t.Background:Gray(t.Light?249:43));
        Frame(box,t.HighContrast?ink:Gray(t.Light?165:112),Px(1));
        canvas.Label(Ui.Text("Не удалось сохранить изменения.","Could not save changes."),canvas.Body,
            new Rectangle(box.Left+Px(9),box.Top+Px(6),box.Width-Px(16),Px(18)),ink);
    }
}

// A tooltip may extend past the history panel. This surface is click-through
// so a press or release always reaches the item underneath.
internal sealed class HistoryHint:Form {
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
    readonly HistoryCanvas bitmap;
    readonly float scale;
    int Px(int units){return (int)Math.Round(units*scale);}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x080800A8;return p;}}
    internal HistoryHint(HistoryPopup popup,Rectangle box,float zoom,string title,string message,bool fade){
        scale=zoom;FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
        ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        Bounds=box;Owner=popup;
        try{
            bitmap=new HistoryCanvas(zoom,box.Size);
            var t=Theme.Current;
            var ink=t.HighContrast?t.Text:t.Light?Color.Black:Color.White;
            bitmap.Render(delegate{
                bitmap.Fill(ClientRectangle,t.HighContrast?ink:t.Light?Color.FromArgb(184,184,184):Color.FromArgb(28,28,28));
                bitmap.Fill(Rectangle.Inflate(ClientRectangle,-Px(1),-Px(1)),t.HighContrast?t.Background:
                    t.Light?Color.FromArgb(242,242,242):Color.FromArgb(43,43,43));
                bitmap.Label(title,bitmap.TipTitle,new Rectangle(Px(9),Px(5),Width-Px(18),Px(18)),ink);
                bitmap.Label(message,bitmap.Body,new Rectangle(Px(9),Px(31),Width-Px(18),(int)Math.Ceiling(33*scale)),ink);
            });
            OpacityLevel(fade?0:1);
            ShowWindow(Handle,4); // SW_SHOWNOACTIVATE, also on first creation
        }catch{Dispose();throw;}
    }
    internal void OpacityLevel(float alpha){
        if(!IsDisposed)bitmap.Present(Handle,Location,(byte)Math.Round(255*alpha));
    }
    protected override void Dispose(bool disposing){
        if(disposing && bitmap!=null)bitmap.Dispose();
        base.Dispose(disposing);
    }
}
