using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using Timer=System.Windows.Forms.Timer;

internal enum Stage { Ready, Listening, Busy, Done, Copied, Alert, Saved }
internal static class Face {
    public const int W=194,H=66,Split=149;
    internal static Size Pixels(float scale){
        return new Size((int)Math.Round(W*scale),(int)Math.Round(H*scale));
    }
    // Average each 4x4 block in premultiplied alpha. A box filter cannot introduce bright halos.
    // The two packed sums use independent 16-bit lanes. Reuse four scanlines, even at high DPI.
    [ThreadStatic] static int[] inputRows;
    [ThreadStatic] static int[] outputRow;
    static void Resolve(Bitmap source,Bitmap dest){
        int w=dest.Width,h=dest.Height;
        if(inputRows==null || inputRows.Length<w*16){inputRows=new int[w*16];outputRow=new int[w];}
        var src=source.LockBits(new Rectangle(0,0,w*4,h*4),ImageLockMode.ReadOnly,source.PixelFormat);
        try{
            var dst=dest.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,dest.PixelFormat);
            try{
                for(int y=0;y<h;y++){
                    Marshal.Copy(src.Scan0+y*4*src.Stride,inputRows,0,w*16);
                    for(int x=0;x<w;x++){
                        const int mask=0x00ff00ff;
                        int rb=0x80008,ga=0x80008;
                        for(int j=0;j<4;j++){
                            int off=4*(x+j*w);
                            for(int k=0;k<4;k++){
                                int px=inputRows[off+k];
                                rb+=px&mask;ga+=(px>>8)&mask;
                            }
                        }
                        outputRow[x]=((rb>>4)&mask)|(((ga>>4)&mask)<<8);
                    }
                    Marshal.Copy(outputRow,0,dst.Scan0+y*dst.Stride,w);
                }
            }finally{dest.UnlockBits(dst);}
        }finally{source.UnlockBits(src);}
    }
    internal static Rectangle CaptionArea(bool rec,float scale){
        return Rectangle.Round(new RectangleF((rec?68:50)*scale,10*scale,(rec?76:95)*scale,43*scale));
    }
    internal static float CaptionSize(string text,bool rec){
        return rec?18f:text.Length>10?12.5f:text.Length>8?13.5f:15.5f;
    }
    // Fit the E720 silhouette to whole output pixels. At 100% its 1.25 px stems
    // otherwise fall across two columns. Only the curved corners need coverage AA.
    static void DrawMic(Graphics g,Size size,Color color){
        float s=size.Height/(float)H;
        int cx=(int)Math.Round(32.0*size.Width/W),cy=(int)Math.Round(32*s);
        int stroke=Math.Max(1,(int)Math.Round(1.25*s));
        int height=(int)Math.Round(10*s),outer=(int)Math.Round(6.875*s);
        int half=Math.Min((int)Math.Round(4.375*s),outer-stroke-1);
        int bottom=cy+height,baseY=bottom-stroke;
        int cradle=Math.Min(cy+(int)Math.Round(7.5*s),baseY-1);
        int capsule=Math.Min(cy+(int)Math.Round(5*s),cradle-stroke-1);
        int bend=(int)Math.Round(4*s),radius=(int)Math.Round(2*s),foot=(int)Math.Round(3.125*s);
        int stem=Math.Max(1,(int)Math.Round(.625*s));
        var saved=g.Save();
        try{
            g.ResetTransform();g.ScaleTransform(4,4);
            using(var shape=Palette.Round(cx-half,cy-height,2*half,capsule-cy+height,radius))
            using(var hole=Palette.Round(cx-half+stroke,cy-height+stroke,2*(half-stroke),
                                          capsule-cy+height-2*stroke,Math.Max(.5f,radius-stroke)))
            using(var band=Palette.Round(cx-outer,cy-bend,2*outer,cradle-cy+bend,bend))
            using(var gap=Palette.Round(cx-outer+stroke,cy-bend-stroke,2*(outer-stroke),
                                         cradle-cy+bend,bend-stroke))
            using(var brush=new SolidBrush(color)){
                shape.AddPath(hole,false);g.FillPath(brush,shape);
                band.AddPath(gap,false);
                g.SetClip(new Rectangle(cx-outer,cy,2*outer,height));
                g.FillPath(brush,band);
                g.FillRectangle(brush,cx-stem,cradle,2*stem,baseY-cradle);
                g.FillRectangle(brush,cx-foot,baseY,2*foot,stroke);
            }
        }finally{g.Restore(saved);}
    }
    // Keep the original label weight and fractional type sizes. Only the shapes are supersampled.
    static void Caption(Bitmap face,string text,float scale,bool rec,Color ink){
        var box=CaptionArea(rec,1f);
        using(var g=Graphics.FromImage(face)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale,scale);
            Palette.Label(g,text,box.X,box.Y,box.Width,box.Height,CaptionSize(text,rec),ink,true,true);
        }
    }
    public static Bitmap Draw(Stage stage,string text,float scale,bool arrow,bool over,int tick,bool mute,bool historyOpen=false){
        Size size=Pixels(scale);
        bool rec=stage==Stage.Listening;
        var t=Theme.Current;
        var bg=rec?t.Accent:over && !arrow?t.WidgetHover:t.Background;
        using(var vector=new Bitmap(size.Width*4,size.Height*4,PixelFormat.Format32bppPArgb)){
          using(Graphics g=Graphics.FromImage(vector)){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.ScaleTransform(size.Width*4f/W,size.Height*4f/H);
            for(int i=6;i>=1;i--)Palette.Rect(g,Color.FromArgb(8+(6-i)*2,0,0,0),7-i,10-i,W-14+i*2,48+i*2,24+i);
            Palette.Rect(g,bg,7,7,W-14,50,25);
            bool highlight=arrow||historyOpen;
            var chevron=rec?Color.FromArgb(highlight?255:204,t.OnAccent):highlight?t.AccentText:t.Secondary;
            Symbols.Draw(g,historyOpen?Symbols.Up:Symbols.Down,162,32,12,chevron);
            var ink=rec?t.OnAccent:t.AccentText;
            if(rec){
                Symbols.Draw(g,Symbols.Stop,32,32,16,ink);
                using(var brush=new SolidBrush(Color.FromArgb((tick/(mute?3:6))%2==0?250:125,ink)))g.FillEllipse(brush,59,29,6,6);
            }else if(stage==Stage.Busy){
                using(var p=new Pen(ink,1.4f)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;g.DrawArc(p,23.5f,23.5f,17,17,(tick*28)%360,263);}
            }else if(stage==Stage.Copied || stage==Stage.Saved)Symbols.Draw(g,Symbols.Copy,32,32,17,ink);
            else if(stage==Stage.Done)Symbols.Draw(g,Symbols.Done,32,32,18,ink);
            else if(stage==Stage.Alert)Symbols.Draw(g,Symbols.Warning,32,32,19,ink);
            else DrawMic(g,size,ink);
          }
          var result=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
          try{
              Resolve(vector,result);
              Caption(result,text,scale,rec,rec?t.OnAccent:t.Text);
              return result;
          }catch{result.Dispose();throw;}
        }
    }
    public static Icon MakeIcon(bool active,bool fileIcon=false){
        using(var b=new Bitmap(64,64)){
            using(var g=Graphics.FromImage(b)){
                g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(2,2);
                var t=Theme.Current;
                var bg=fileIcon?Color.FromArgb(48,48,48):active?t.Accent:t.Background;
                using(var fill=new SolidBrush(bg))g.FillEllipse(fill,0,0,32,32);
                if(active)Symbols.Draw(g,Symbols.Stop,16,16,19,t.OnAccent);
                else Symbols.Draw(g,Symbols.Microphone,16,16,24,fileIcon?Color.White:t.AccentText);
            }
            IntPtr h=b.GetHicon();try{using(var i=Icon.FromHandle(h))return (Icon)i.Clone();}finally{Native.DestroyIcon(h);}
        }
    }
}
internal static class Native {
    [StructLayout(LayoutKind.Sequential, Pack=1)]struct Blend { public byte op,flags,alpha,format; }
    [DllImport("user32.dll")]internal static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")]internal static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")]static extern bool UpdateLayeredWindow(IntPtr w,IntPtr output,ref Point pos,ref Size size,IntPtr memory,ref Point origin,int key,ref Blend blend,uint flags);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("user32.dll")]internal static extern uint GetDpiForWindow(IntPtr h);
    public static void Draw(IntPtr hwnd,Bitmap b,Point at){
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero),hb=b.GetHbitmap(Color.FromArgb(0)),prev=SelectObject(dc,hb);
        try{DrawDC(hwnd,dc,b.Size,at);}
        finally{SelectObject(dc,prev);DeleteObject(hb);DeleteDC(dc);}
    }
    internal static void DrawDC(IntPtr hwnd,IntPtr dc,Size size,Point at,byte alpha=255){
        Point origin=Point.Empty;Blend blend=new Blend{alpha=alpha,format=1};
        if(!UpdateLayeredWindow(hwnd,IntPtr.Zero,ref at,ref size,dc,ref origin,0,ref blend,2))throw new InvalidOperationException("Layered window");
    }
}
internal sealed class Widget:Form {
    const int MaxSeconds=600;
    readonly Timer timer=new Timer{Interval=65};
    readonly Stopwatch clock=new Stopwatch();
    readonly Desktops desktops=new Desktops();
    readonly History history;
    readonly NotifyIcon tray;
    Icon normal=Face.MakeIcon(false),active=Face.MakeIcon(true);
    readonly ContextMenuStrip menu;
    readonly string posFile,contextFile;
    readonly ToolStripMenuItem contextItem;
    readonly Startup startup=new Startup();
    readonly ToolStripMenuItem startupItem=new ToolStripMenuItem();
    WindowVocabulary vocabulary;
    bool contextEnabled;
    HistoryPopup popup;
    WidgetLayer layer;
    bool fullscreenHidden,checkingOrder;
    Microphone mic;
    Task<Destination> remembered;
    CancellationTokenSource job;
    Stage state;
    Point grab,origin;
    bool dragging,pressed,arrowDown,hover,onArrow,ending,muted,dpiPending,themePending;
    string caption=Ui.Text("Диктовка","Dictation");
    float scale=1;
    int tick;
    DateTime resetAfter,flash;
    public Widget(string directory){
        history=new History(directory);posFile=Path.Combine(directory,"position.txt");
        contextFile=Path.Combine(directory,"context.txt");
        try{contextEnabled=File.ReadAllText(contextFile).Trim()=="on";}catch{}
        DeliveryTrace.DirectoryPath=directory;
        SetStyle(ControlStyles.Selectable,false);
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;Text=Ui.Text("Диктовка","Dictation");
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
        ClientSize=new Size(Face.W,Face.H);Cursor=Cursors.Hand;
        menu=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=false,
            Renderer=new MenuPaint(),BackColor=Theme.Current.Background,ForeColor=Theme.Current.Text};
        menu.Items.Add(Ui.Text("Показать у курсора","Show at cursor"),null,delegate{
            CloseHistory();if(layer!=null)layer.ForgetOffset();
            Reveal();Location=Fit(new Point(Cursor.Position.X-Width/2,Cursor.Position.Y-Height/2));SavePlace();
        });
        var visibilityItem=menu.Items.Add(Ui.Text("Скрыть виджет","Hide widget"),null,delegate{
            if(Visible || fullscreenHidden){fullscreenHidden=false;CloseHistory();Hide();}
            else Reveal();
        });
        contextItem=new ToolStripMenuItem();
        contextItem.ToolTipText=Ui.Text("При записи брать видимые слова и имена из активного окна для локальной расшифровки.","Use names and words visible in the active window to improve local transcription.");
        contextItem.Click+=delegate{ToggleContext();};
        menu.Items.Add(contextItem);
        startupItem.ToolTipText=Ui.Text("Открывать виджет при входе в Windows.","Open the widget when you sign in to Windows.");
        startupItem.Click+=delegate{
            try{
                bool enable=!startup.Enabled;
                startup.Set(enable);
                if(startup.Enabled!=enable)throw new IOException();
            }catch{Alert(Ui.Text("Не удалось изменить автозапуск. Проверьте папку автозагрузки Windows.","Couldn't change startup. Check your Windows Startup folder."));}
        };
        menu.Items.Add(startupItem);
        menu.Items.Add(Ui.Text("Выход","Exit"),null,delegate{Close();});
        foreach(ToolStripItem item in menu.Items)if(item is ToolStripMenuItem)item.Padding=new Padding(8,5,8,5);
        menu.Opening+=delegate{
            contextItem.Text=contextEnabled?Ui.Text("Контекст окна · вкл.","Window context · On"):Ui.Text("Контекст окна · выкл.","Window context · Off");
            contextItem.Enabled=mic==null && job==null;
            try{
                startupItem.Text=startup.Enabled?Ui.Text("Автозапуск · вкл.","Start with Windows · On"):Ui.Text("Автозапуск · выкл.","Start with Windows · Off");
                startupItem.Enabled=true;
            }catch{
                startupItem.Text=Ui.Text("Автозапуск недоступен","Startup unavailable");
                startupItem.Enabled=false;
            }
            visibilityItem.Enabled=mic==null && job==null;visibilityItem.Text=(Visible || fullscreenHidden)?Ui.Text("Скрыть виджет","Hide widget"):Ui.Text("Показать виджет","Show widget");
        };
        tray=new NotifyIcon{Icon=normal,Text=Ui.Text("Диктовка","Dictation"),ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Reveal();};
        var a=Screen.PrimaryScreen.WorkingArea;
        Location=Fit(new Point(a.Right-Width-18,a.Bottom-Height-18));
        try{var s=File.ReadAllText(posFile).Split(',');Location=Fit(new Point(Int32.Parse(s[0]),Int32.Parse(s[1])));}catch{}
        timer.Tick+=delegate{Pulse();};
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08080080;return p;}}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
        // Only a confirmed Windows shutdown or restart. Do not clear on an
        // aborted shutdown, an application update, logoff or an ordinary exit.
        if(m.Msg==0x16 && m.WParam!=IntPtr.Zero && (m.LParam.ToInt64()&0x80000001L)==0 && history!=null){
            ending=true;Cancel();history.OnSystemExit();
        }
        // Defer reading settings until Windows finishes broadcasting the change.
        if(m.Msg==0x15 || m.Msg==0x1a || m.Msg==0x031a || m.Msg==0x0320)themePending=true;
        if(m.Msg==0x02e0){ // WM_DPICHANGED: finish the move before rebuilding the layered bitmap.
            base.WndProc(ref m);
            if(!ending && IsHandleCreated && Visible && !dpiPending){
                dpiPending=true;
                BeginInvoke((MethodInvoker)delegate{
                    dpiPending=false;
                    if(ending || !IsHandleCreated || !Visible)return;
                    Rescale();RefreshFace();
                });
            }
            return;
        }
        // Do not let Control.WmMouseDown call Focus even on an already visible tool window.
        if(m.Msg==0x201 || m.Msg==0x203 || m.Msg==0x204){
            Point pt=PointToClient(Cursor.Position);
            OnMouseDown(new MouseEventArgs(m.Msg==0x204?MouseButtons.Right:MouseButtons.Left,1,pt.X,pt.Y,0));
            m.Result=IntPtr.Zero;return;
        }
        if(m.Msg==0x202){
            Point pt=PointToClient(Cursor.Position);
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,pt.X,pt.Y,0));
            m.Result=IntPtr.Zero;return;
        }
        if(m.Msg==0x218 && m.WParam.ToInt32()==4 && mic!=null)StopRecording();
        base.WndProc(ref m);
    }
    internal static Point Clamp(Point p,Size sz,Rectangle a){
        return new Point(Math.Max(a.Left,Math.Min(p.X,a.Right-sz.Width)),Math.Max(a.Top,Math.Min(p.Y,a.Bottom-sz.Height)));
    }
    Point Fit(Point p){return Clamp(p,Size,Screen.FromPoint(new Point(p.X+Width/2,p.Y+Height/2)).WorkingArea);}
    void SavePlace(){
        var place=layer==null?Location:layer.SavedPlace;
        try{Directory.CreateDirectory(history.Folder);File.WriteAllText(posFile,place.X+","+place.Y);}catch{}
    }
    protected override void OnShown(EventArgs e){
        base.OnShown(e);Rescale();RefreshFace();
        layer=new WidgetLayer(this,MaintainOrder);MaintainOrder();timer.Start();
        if(history.Error)Alert(Ui.Text("Не удалось открыть историю. Новые записи временно хранятся в памяти.","Could not open history. New entries are in memory only until you exit."));
        if(!File.Exists(Path.Combine(Recognition.Root,Recognition.Model)))Alert(Ui.Text("Не найден файл модели в папке models.","The model file is missing from the models folder."));
        if(!File.Exists(contextFile)){
            try{
                Directory.CreateDirectory(history.Folder);
                File.WriteAllText(contextFile,"off");
                tray.ShowBalloonTip(9000,Ui.Text("Подсказки для диктовки","Dictation hints"),
                    Ui.Text("Для подсказок из активного окна включите «Контекст окна» правой кнопкой на виджете. Обработка локальная.","Right-click the widget and turn on Window context to use words from the active window as hints. Processing stays on this PC."),ToolTipIcon.Info);
            }catch{}
        }
        Program.Ready.Set();
    }
    void ToggleContext(){
        if(mic!=null || job!=null)return;
        try{
            Directory.CreateDirectory(history.Folder);
            File.WriteAllText(contextFile,contextEnabled?"off":"on");
            contextEnabled=!contextEnabled;
        }catch{Alert(Ui.Text("Не удалось сохранить настройку контекста окна.","Could not save the Window context setting."));}
    }
    internal static Point ScaleOrigin(Point start,Point grip,float oldScale,float newScale){
        return new Point(grip.X-(int)Math.Round((grip.X-start.X)*newScale/oldScale),
                         grip.Y-(int)Math.Round((grip.Y-start.Y)*newScale/oldScale));
    }
    bool Rescale(){
        float next=Math.Max(1f,Native.GetDpiForWindow(Handle)/96f);
        Size target=Face.Pixels(next);
        if(next==scale && Size==target)return false;
        if(dragging)origin=ScaleOrigin(origin,grab,scale,next);
        scale=next;Size=target;
        if(dragging){
            Point cur=Cursor.Position;
            Location=new Point(origin.X+cur.X-grab.X,origin.Y+cur.Y-grab.Y);
        }else Location=Fit(Location);
        return true;
    }
    void Reveal(){
        fullscreenHidden=false;
        if(!Visible)Show();
        desktops.Follow(Handle);Location=Fit(Location);RefreshFace();
    }
    void MaintainOrder(){
        ApplyOrder(Destination.GetForegroundWindow());
    }
    void ApplyOrder(IntPtr foreground){
        if(ending || checkingOrder || !IsHandleCreated || (!Visible && !fullscreenHidden))return;
        checkingOrder=true;
        try{
            // Compare the foreground client area to this monitor, not its work area.
            // A maximized editor still leaves the taskbar or title bar outside its client.
            if(!pressed && WidgetLayer.Fullscreen(foreground,Screen.FromRectangle(Bounds).Bounds)){
                if(Visible){fullscreenHidden=true;CloseHistory();Hide();}
                return;
            }
            if(fullscreenHidden){Reveal();if(Rescale())RefreshFace();}
            if(layer!=null)layer.Maintain(popup,menu,pressed);
        }finally{checkingOrder=false;}
    }
    void RefreshFace(){
        if(!IsHandleCreated || ending || !Visible)return;
        using(var b=Face.Draw(state,caption,scale,onArrow,hover,tick,muted,popup!=null))Native.Draw(Handle,b,Location);
    }
    void Set(Stage s,string text){
        state=s;caption=text;tray.Icon=s==Stage.Listening?active:normal;
        tray.Text=s==Stage.Listening?Ui.Text("Идёт запись. Нажмите квадрат для остановки.","Recording. Click the square to stop."):Ui.Text("Диктовка · ","Dictation · ")+text;
        resetAfter=DateTime.UtcNow.AddSeconds(s==Stage.Alert||s==Stage.Saved?4.5:1.75);
        RefreshFace();
    }
    void Alert(string msg){
        if(ending)return;
        tray.ShowBalloonTip(4500,Ui.Text("Диктовка","Dictation"),msg,ToolTipIcon.Warning);
    }
    internal void UpdateTheme(Theme next){
        if(!Theme.Apply(next))return;
        var oldNormal=normal;var oldActive=active;
        normal=Face.MakeIcon(false);active=Face.MakeIcon(true);
        tray.Icon=state==Stage.Listening?active:normal;
        oldNormal.Dispose();oldActive.Dispose();
        menu.BackColor=next.Background;menu.ForeColor=next.Text;menu.Invalidate();
        if(popup!=null)popup.UpdateTheme();
        RefreshFace();
    }
    void Pulse(){
        if(ending)return;
        tick++;
        if(themePending || tick%60==0){
            themePending=false;
            UpdateTheme(Theme.Read());
        }
        if(Program.RevealRequest!=null && Program.RevealRequest.WaitOne(0))Reveal();
        MaintainOrder();
        if(tick%10==0 && !pressed && Visible){
            desktops.Follow(Handle);
            if(Rescale())RefreshFace();
        }
        if(mic!=null){
            try{
                mic.Drain(true);
                if(remembered.IsCompleted && remembered.Status==TaskStatus.RanToCompletion && remembered.Result.Blocked){
                    Cancel();Set(Stage.Alert,Ui.Text("Пароль","Password"));Alert(Ui.Text("Диктовка в поле пароля отключена.","Dictation is disabled in password fields."));return;
                }
                int sec=(int)clock.Elapsed.TotalSeconds;
                if(sec>=MaxSeconds){StopRecording();return;}
                muted=sec>=MaxSeconds-30;
                caption=(muted?"−":"")+TimeSpan.FromSeconds(muted?MaxSeconds-sec:sec).ToString(@"mm\:ss");
                if(tick%4==0)RefreshFace();
            }catch{Cancel();Set(Stage.Alert,Ui.Text("Микрофон","Microphone"));Alert(Ui.Text("Запись прервалась. Проверьте подключение микрофона.","Recording stopped. Check your microphone connection."));}
        }else if(state==Stage.Busy)RefreshFace();
        else if(state!=Stage.Ready && DateTime.UtcNow>=resetAfter)Set(Stage.Ready,Ui.Text("Диктовка","Dictation"));
        if(DateTime.UtcNow>flash && flash!=default(DateTime)){flash=default(DateTime);tray.Text=mic!=null?Ui.Text("Идёт запись","Recording"):Ui.Text("Диктовка","Dictation");}
    }
    void CloseHistory(){if(popup!=null)popup.Close();}
    void ShowHistory(){
        if(popup!=null){CloseHistory();return;}
        popup=new HistoryPopup(history,Copy,Bounds,scale);
        popup.FormClosed+=delegate{popup=null;RefreshFace();};
        popup.Open(this);RefreshFace();
    }
    void Copy(string text){
        try{
            Clipboard.SetDataObject(text,true,6,40);
            if(mic==null && job==null)Set(Stage.Copied,Ui.Text("Скопировано","Copied"));
            else{tray.Text=Ui.Text("Текст скопирован","Text copied");flash=DateTime.UtcNow.AddSeconds(2);}
        }catch{Alert(Ui.Text("Буфер обмена занят. Повторите копирование из истории.","The clipboard is busy. Try copying the text from history again."));}
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button==MouseButtons.Right){CloseHistory();menu.Show(Cursor.Position);return;}
        if(e.Button!=MouseButtons.Left)return;
        pressed=true;dragging=false;arrowDown=e.X>=Face.Split*scale;
        grab=Cursor.Position;origin=Location;Capture=true;
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);
        if(Capture || !pressed)return;
        pressed=arrowDown=false;
        if(!dragging)return;
        dragging=false;
        if(!ending && !Disposing && IsHandleCreated){Rescale();Location=Fit(Location);SavePlace();RefreshFace();}
    }
    protected override void OnMouseMove(MouseEventArgs e){
        bool prev=onArrow,first=!hover;hover=true;onArrow=e.X>=Face.Split*scale;
        if(pressed){
            Point cur=Cursor.Position;
            int dx=cur.X-grab.X,dy=cur.Y-grab.Y;
            if(!dragging && Math.Abs(dx)+Math.Abs(dy)>6*scale){
                dragging=true;CloseHistory();if(layer!=null)layer.ForgetOffset();
            }
            if(dragging){Location=new Point(origin.X+dx,origin.Y+dy);return;}
        }
        if(prev!=onArrow || first)RefreshFace();
    }
    protected override void OnMouseLeave(EventArgs e){hover=false;onArrow=false;RefreshFace();}
    protected override void OnMouseUp(MouseEventArgs e){
        if(!pressed || e.Button!=MouseButtons.Left)return;
        pressed=false;Capture=false;
        if(dragging){dragging=false;Rescale();Location=Fit(Location);SavePlace();RefreshFace();return;}
        if(!ClientRectangle.Contains(e.Location))return;
        if(arrowDown){ShowHistory();return;}
        CloseHistory();
        if(mic!=null)StopRecording();
        else if(job==null)StartRecording();
    }
    void StartRecording(){
        try{
            remembered=Destination.Capture();
            if(remembered.Status==TaskStatus.RanToCompletion && remembered.Result.Blocked){
                Set(Stage.Alert,Ui.Text("Пароль","Password"));return;
            }
            mic=new Microphone();mic.Start();clock.Restart();muted=false;
            if(contextEnabled)vocabulary=WindowVocabulary.Start(remembered);
            Set(Stage.Listening,"00:00");
        }catch{Cancel();Set(Stage.Alert,Ui.Text("Микрофон","Microphone"));Alert(Ui.Text("Не удалось открыть микрофон Windows. Проверьте устройство по умолчанию и доступ к нему.","Could not access the microphone. Check the default input device and microphone permissions in Windows."));}
    }
    async void StopRecording(){
        if(mic==null)return;
        var source=mic;mic=null;clock.Stop();muted=false;
        var here=new CancellationTokenSource();job=here;
        var token=here.Token;
        var captured=remembered;remembered=null;
        var words=vocabulary;vocabulary=null;
        try{
            byte[] pcm;
            using(source){pcm=source.Finish();}
            if(!Recognition.Audible(pcm)){Set(Stage.Alert,Ui.Text("Нет речи","No speech"));return;}
            Set(Stage.Busy,Ui.Text("Распознаю","Transcribing"));
            if(captured.Status==TaskStatus.RanToCompletion)captured.Result.BringBack();
            string text=await Task.Run(delegate{
                var hints=words==null?SpeechHints.Empty:words.Finish();
                if(words!=null)DeliveryTrace.Record(hints.Terms.Length==0?"context=unavailable":"context=ready");
                string backend;return Recognition.Run(pcm,token,hints,out backend);
            },token);
            if(ending || token.IsCancellationRequested)return;
            if(text.Length==0){Set(Stage.Alert,Ui.Text("Нет речи","No speech"));return;}
            var ready=await Task.WhenAny(captured,Task.Delay(900));
            if(ending || token.IsCancellationRequested)return;
            Destination target=ready==captured && captured.Status==TaskStatus.RanToCompletion ? captured.Result:null;
            if(target==null){
                DeliveryTrace.Record("capture-timeout");
                Set(Stage.Alert,Ui.Text("Нет поля","No field"));
                Alert(Ui.Text("Не удалось проверить поле ввода. Для защиты данных текст не сохранён.","Could not verify the input field. To protect your privacy, the text was not saved."));
                return;
            }
            if(target.Blocked){Set(Stage.Alert,Ui.Text("Пароль","Password"));return;}
            history.Add(text);CloseHistory();
            if(history.Error)Alert(Ui.Text("Не удалось записать историю на диск. До выхода текст можно скопировать из виджета.","Could not save history to disk. Copy the text from the widget before you exit."));
            Result outcome=Result.Held;
            var owner=Handle;
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token)){
                var deliveryToken=stop.Token;
                var task=Task.Run(delegate{return target.Deliver(text,deliveryToken,owner);});
                if(await Task.WhenAny(task,Task.Delay(5500))==task)outcome=await task;
                else {stop.Cancel();DeliveryTrace.Record("delivery-timeout");}
            }
            if(ending || token.IsCancellationRequested)return;
            DeliveryTrace.Record("result="+outcome);
            if(outcome==Result.Copy){
                try{Clipboard.SetDataObject(text,true,6,40);Set(Stage.Copied,Ui.Text("Скопировано","Copied"));}
                catch{DeliveryTrace.Record("copy-failed");Set(Stage.Saved,Ui.Text("В истории","In history"));Alert(Ui.Text("Буфер занят. Текст доступен по стрелке.","The clipboard is busy. Click the arrow to find your text in history."));}
            }else if(outcome==Result.Inserted)Set(Stage.Done,Ui.Text("Вставлено","Inserted"));
            else if(outcome==Result.Unconfirmed)Set(Stage.Saved,Ui.Text("Проверьте","Check text"));
            else{
                Set(Stage.Saved,Ui.Text("В истории","In history"));
                if(outcome==Result.ClipboardBusy)Alert(Ui.Text("Не удалось временно использовать буфер обмена. Текст доступен по стрелке.","Could not use the clipboard for pasting. Click the arrow to find your text in history."));
                else if(outcome==Result.ClipboardChanged)Alert(Ui.Text("Буфер обмена изменился. Текст доступен по стрелке.","The clipboard changed. Click the arrow to find your text in history."));
                else if(outcome==Result.Partial)Alert(Ui.Text("Ввод мог прерваться. Полная запись сохранена в истории.","Some text may be missing. The full transcription is in history."));
                else Alert(Ui.Text("Исходное поле недоступно. Запись сохранена по стрелке.","The original field is unavailable. Click the arrow to find your text in history."));
            }
        }catch(OperationCanceledException){}
        catch(Exception ex){
            if(!ending && !token.IsCancellationRequested){
                Set(Stage.Alert,Ui.Text("Ошибка","Error"));
                Alert(String.Format(Ui.Text("Сбой распознавания ({0}). Проверьте папки models и cpu рядом с программой.","Transcription failed ({0}). Check the models and cpu folders next to the app."),ex.GetType().Name));
            }
        }finally{
            if(words!=null)words.Cancel();
            if(job==here)job=null;here.Dispose();
        }
    }
    void Cancel(){
        if(vocabulary!=null){vocabulary.Cancel();vocabulary=null;}
        if(job!=null)job.Cancel();
        if(mic!=null){mic.Dispose();mic=null;}
        remembered=null;clock.Stop();muted=false;
        if(!ending)Set(Stage.Ready,Ui.Text("Диктовка","Dictation"));
    }
    protected override void OnFormClosed(FormClosedEventArgs e){
        ending=true;timer.Stop();
        if(layer!=null)layer.Dispose();
        CloseHistory();Cancel();SavePlace();
        if(history.Error)history.Save();
        tray.Visible=false;tray.Dispose();normal.Dispose();active.Dispose();timer.Dispose();menu.Dispose();
        base.OnFormClosed(e);
    }
}
internal static class Program {
    internal static EventWaitHandle Ready;
    internal static EventWaitHandle RevealRequest;
    [STAThread] static void Main(string[] args){
        if(args.Length==2 && args[0]=="--local-decoder"){
            Environment.ExitCode=LocalDecoder.Worker(args[1]);return;
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\KirLocalDictation_1",out first)){
            if(!first){
                try{using(var r=EventWaitHandle.OpenExisting(@"Local\KirLocalDictationShow_1"))r.Set();}catch{}
                return;
            }
            try{Native.SetProcessDpiAwarenessContext((IntPtr)(-4));}catch{}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(RevealRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\KirLocalDictationShow_1"))
            using(Ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\KirLocalDictationReady_1")){
                Ready.Reset();
                Application.Run(new Widget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KirDictation")));
            }
            mutex.ReleaseMutex();
        }
    }
}
