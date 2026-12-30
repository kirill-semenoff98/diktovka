using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;

// Narrow Win+V layout on Windows 10. Scale edges once, then use the same physical
// rectangles for painting, clipping and input, including a partially visible card.
internal sealed partial class HistoryPopup:Form {
    const int None=-1,Up=-2,Down=-3,Thumb=-4,Track=-5,Dismiss=-6;
    const int DeleteCommand=-7,PinCommand=-8,ClearCommand=-9;
    int More {get{return entries.Length;}}
    readonly Action<string> copy;
    readonly History history;
    Entry[] entries;
    string[] previews;
    bool canClear,editFailed;
    Rectangle anchor;
    readonly Rectangle view,rail;
    readonly float zoom;
    readonly bool animate;
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint arg,out int result,uint flags);
    readonly int pitch;
    int maximum;
    readonly Timer guard=new Timer{Interval=30},repeat=new Timer(),motion=new Timer{Interval=15};
    HistoryCanvas canvas;
    HistoryBackdrop backdrop;
    int offset,hover=None,pressed=None,menu=None,grab;
    int from,to,started;
    double remainder;
    int Px(int units){return (int)Math.Round(units*zoom);}
    static int Clamp(int value,int lo,int hi){return Math.Max(lo,Math.Min(hi,value));}

    // Collapse line breaks for the preview only. DirectWrite decides what actually
    // fits in 212 x 48 DIPs and trims the last line. Never alter the original.
    static string Preview(string text){
        var b=new StringBuilder();bool space=false;
        foreach(char ch in text){
            if(Char.IsWhiteSpace(ch) || Char.IsControl(ch)){space=b.Length!=0;continue;}
            if(b.Length>=1024 && !Char.IsLowSurrogate(ch)){b.Append('…');break;}
            if(space)b.Append(' ');
            space=false;b.Append(ch);
        }
        return b.ToString();
    }
    public HistoryPopup(History h,Action<string> onCopy,Rectangle widget,float scale){
        anchor=widget;copy=onCopy;
        int enabled;
        animate=SystemParametersInfo(0x1042,0,out enabled,0) && enabled!=0; // SPI_GETCLIENTAREAANIMATION
        history=h;
        SetStyle(ControlStyles.Selectable,false);SetStyle(ControlStyles.Opaque,true);
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        BackColor=Theme.Current.Background;
        var area=Screen.FromRectangle(anchor).WorkingArea;
        zoom=Math.Min(scale,Math.Min((area.Width-10)/294f,(area.Height-8)/392f));
        ClientSize=new Size(Px(294),Px(392));
        int left=Clamp(anchor.Right-Width-5,area.Left+5,area.Right-5-Width);
        int y=anchor.Top-Height-4;
        if(y<area.Top+4)y=anchor.Bottom+4;
        if(y+Height>area.Bottom-4){
            y=area.Bottom-Height-4;
            if(anchor.Left-Width-6>area.Left)left=anchor.Left-Width-6;
            else if(anchor.Right+Width+6<=area.Right)left=anchor.Right+6;
        }
        Location=new Point(left,y);
        view=Rectangle.FromLTRB(Px(17),Px(45),Px(277),Px(391));
        rail=Rectangle.FromLTRB(view.Right,view.Top,Px(293),view.Bottom);
        pitch=Px(76);
        SetupMotion();
        ReloadEntries();
        guard.Tick+=delegate{
            if(pressed!=None && (MouseButtons&MouseButtons.Left)==0)CancelPress();
            if((MouseButtons&(MouseButtons.Left|MouseButtons.Right))!=0 &&
               !Bounds.Contains(Cursor.Position) && !anchor.Contains(Cursor.Position) && pressed==None)Close();
        };
        repeat.Tick+=delegate{
            repeat.Interval=55;
            Point pt=PointToClient(Cursor.Position);
            if(Hit(pt)==pressed)Nudge(pt);
        };
        motion.Tick+=delegate{
            double remaining=Math.Max(0,1-unchecked(Environment.TickCount-started)/100.0);
            int now=to+(int)Math.Round((from-to)*remaining*remaining);
            if(now==to)motion.Stop();
            ScrollTo(now,PointToClient(Cursor.Position));
        };
    }
    void ReloadEntries(){
        entries=history.Items.ToArray();
        previews=Array.ConvertAll(entries,delegate(Entry e){return Preview(e.Text);});
        canClear=history.Items.Exists(e=>!e.Pinned);
        maximum=Math.Max(0,entries.Length*pitch-view.Height);
        offset=Clamp(offset,0,maximum);remainder=0;
        menu=None;editFailed=false;
    }
    internal void Open(Form owner){
        if(Theme.Current.Transparency)backdrop=HistoryBackdrop.TryOpen(owner,Bounds);
        Owner=(Form)backdrop??owner;
        Show();
        guard.Start();
    }
    internal void FollowWidget(Point at){
        int dx=at.X-anchor.X,dy=at.Y-anchor.Y;
        if(dx==0 && dy==0)return;
        anchor.Location=at;
        Location=new Point(Left+dx,Top+dy);
        if(backdrop!=null)backdrop.Location=Location;
        ResetLight();hover=None;RefreshPage();
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    // Include WS_EX_TOPMOST at creation. Form.TopMost calls SetWindowPos
    // without SWP_NOACTIVATE when creating an initially hidden window.
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08080088;return p;}}
    protected override void OnShown(EventArgs e){base.OnShown(e);RefreshPage();}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x21){m.Result=(IntPtr)3;return;} // MA_NOACTIVATE
        if(menu!=None && (m.Msg==0x100 || m.Msg==0x101)){
            var key=(Keys)m.WParam.ToInt32();
            if(m.Msg==0x101 && key==armed && ModifierKeys!=Keys.None)armed=Keys.None;
            if(MenuKey(key|ModifierKeys,m.Msg==0x100,(m.LParam.ToInt64()&0x40000000)!=0)){
                m.Result=IntPtr.Zero;return;
            }
        }
        // Bypass WinForms' Focus() on button down, just like the widget.
        if(m.Msg==0x201 || m.Msg==0x203 || m.Msg==0x202 || m.Msg==0x204 || m.Msg==0x205){
            long l=m.LParam.ToInt64();
            var e=new MouseEventArgs(m.Msg>=0x204?MouseButtons.Right:MouseButtons.Left,1,(short)l,(short)(l>>16),0);
            if(m.Msg==0x202 || m.Msg==0x205)OnMouseUp(e);else OnMouseDown(e);
            m.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref m);
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(menu!=None)HideCommands();
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            guard.Dispose();repeat.Dispose();motion.Dispose();effects.Dispose();tipTimer.Dispose();DisposeHint();
            if(canvas!=null){canvas.Dispose();canvas=null;}
            if(backdrop!=null){Owner=null;backdrop.Dispose();backdrop=null;}
        }
        base.Dispose(disposing);
    }
    Rectangle Tile(int index){return new Rectangle(view.Left,view.Top+index*pitch-offset,view.Width,Px(68));}
    Rectangle Slider(){
        int track=rail.Height-2*rail.Width;
        int length=Math.Max(Px(16),(int)Math.Round(track*view.Height/(double)(maximum+view.Height)));
        int top=rail.Top+rail.Width+(int)Math.Round(offset*(track-length)/(double)Math.Max(1,maximum));
        return new Rectangle(rail.X,top,rail.Width,length);
    }
    int Hit(Point pt){
        if(menu!=None){
            if(!Flyout().Contains(pt))return Dismiss;
            pt.Y-=shift;
            for(int cmd=DeleteCommand;cmd>=ClearCommand;cmd--)
                if(CommandBox(cmd).Contains(pt) && (cmd!=ClearCommand || canClear))return cmd;
            return Dismiss;
        }
        if(maximum>0 && rail.Contains(pt)){
            if(pt.Y<rail.Top+rail.Width)return Up;
            if(pt.Y>=rail.Bottom-rail.Width)return Down;
            return Slider().Contains(pt)?Thumb:Track;
        }
        if(!view.Contains(pt))return None;
        int index=(pt.Y-view.Top+offset)/pitch;
        if(index>=entries.Length || !Tile(index).Contains(pt))return None;
        return Button(index).Contains(pt)?More+index:index;
    }
    void PointAt(Point pt){
        int next=Hit(pt);
        TrackLight(pt,next);
    }
    void ScrollTo(int target,Point pt){
        offset=Clamp(target,0,maximum);ResetLight();hover=Hit(pt);RefreshPage();
    }
    void Nudge(Point pt){ScrollTo(offset+(pressed==Up?-Px(16):Px(16)),pt);}
    void DragSlider(Point pt){
        int range=rail.Height-rail.Width*2-Slider().Height;
        if(range>0)ScrollTo((int)Math.Round((pt.Y-grab-rail.Top-rail.Width)*(double)maximum/range),pt);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if(pressed!=None)return;
        HideCommands();
        int lines=SystemInformation.MouseWheelScrollLines;
        int step=lines<0?view.Height:Math.Min(view.Height,Math.Min(lines,24)*Px(16));
        remainder-=e.Delta*step/120.0;
        int delta=(int)remainder;remainder-=delta;
        // Precision devices send sub-notch deltas. Only interpolate full wheel ticks.
        if(Visible && Math.Abs(e.Delta)>=120 && animate){
            from=offset;to=Clamp((motion.Enabled?to:offset)+delta,0,maximum);
            started=Environment.TickCount;motion.Start();
        }else{
            motion.Stop();ScrollTo(offset+delta,e.Location);
        }
    }
    protected override void OnMouseLeave(EventArgs e){PointAt(new Point(-1,-1));}
    protected override void OnMouseMove(MouseEventArgs e){
        if(pressed==Thumb)DragSlider(e.Location);
        else PointAt(e.Location);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        motion.Stop();
        if(e.Button!=MouseButtons.Left || pressed!=None)return;
        hover=pressed=Hit(e.Location);
        PressLight(e.Location);
        if(pressed==None)return;
        Capture=true;
        if(pressed==Thumb || pressed==Track){
            grab=pressed==Thumb?e.Y-Slider().Top:Slider().Height/2;
            pressed=Thumb;DragSlider(e.Location);return;
        }
        if(pressed==Up || pressed==Down){Nudge(e.Location);repeat.Interval=380;repeat.Start();return;}
        RefreshPage();
    }
    void CancelPress(){
        pressed=None;repeat.Stop();Capture=false;ResetLight();RefreshPage();
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);
        if(!Capture && pressed!=None)CancelPress();
    }
    void CopyEntry(int index){
        string text=entries[index].Text;Close();copy(text);
    }
    void Edit(int command){
        if(menu<0)return;
        bool ok=command==PinCommand?history.TogglePin(entries[menu]):
                command==DeleteCommand?history.Delete(entries[menu]):
                command==ClearCommand && canClear && history.ClearUnpinned();
        if(ok){ReloadEntries();ReleaseMenuFocus();}
        else editFailed=true;
    }
    protected override void OnMouseUp(MouseEventArgs e){
        int action=Hit(e.Location);
        if(e.Button==MouseButtons.Right && pressed==None){
            motion.Stop();
            if(action>=0)ShowCommands(action%More);
            else HideCommands();
            hover=None;RefreshPage();return;
        }
        if(e.Button!=MouseButtons.Left || pressed==None)return;
        int start=pressed;pressed=None;repeat.Stop();Capture=false;
        if(action==start){
            if(action>=0 && action<More){CopyEntry(action);return;}
            if(action>=More)ShowCommands(action-More);
            else if(action<=DeleteCommand && action>=ClearCommand){ResetLight();Edit(action);}
            else if(action==Dismiss)HideCommands();
        }
        TrackLight(e.Location,Hit(e.Location));RefreshPage();
    }

    internal void UpdateTheme(){
        BackColor=Theme.Current.Background;
        HideHint(true);
        RefreshPage();
    }
    internal Bitmap RenderPage(){Render();return canvas.Copy();}
    void RefreshPage(){
        if(!IsHandleCreated || !Visible || Disposing || IsDisposed)return;
        try{Render();canvas.Present(Handle,Location);}
        catch(COMException){Close();}
    }
    void Render(){
        if(canvas==null)canvas=new HistoryCanvas(zoom,ClientSize);
        canvas.Render(PaintPage);
    }
    static Color Gray(int value){return Color.FromArgb(value,value,value);}
    void Frame(Rectangle r,Color color,int width){
        canvas.Fill(new Rectangle(r.X,r.Y,r.Width,width),color);
        canvas.Fill(new Rectangle(r.X,r.Bottom-width,r.Width,width),color);
        canvas.Fill(new Rectangle(r.X,r.Top+width,width,r.Height-width*2),color);
        canvas.Fill(new Rectangle(r.Right-width,r.Top+width,width,r.Height-width*2),color);
    }
    void PaintPage(){
        var t=Theme.Current;var g=canvas;
        bool hc=t.HighContrast,light=t.Light,glass=t.Transparency && backdrop!=null;
        Color ink=hc?t.Text:light?Color.Black:Color.White;
        Color secondary=hc?ink:Color.FromArgb(153,ink);
        Color background=hc?t.Background:glass?Color.FromArgb(229,Gray(light?255:34)):Gray(light?233:33);
        Color tile=hc?t.Item:light?Color.White:Color.FromArgb(41,Color.White);
        Color edge=hc?ink:Gray(light?185:51);
        g.Fill(ClientRectangle,background);
        if(!hc && !light && t.Transparency)g.Grain();
        g.Label(Ui.Text("История диктовок","Dictation history"),g.Title,new Rectangle(view.Left,Px(11),view.Width,Px(22)),secondary);
        if(entries.Length==0)
            g.Label(Ui.Text("Здесь появятся готовые диктовки","Your dictations will appear here."),g.Body,new Rectangle(view.Left,view.Top,view.Width,Px(48)),secondary);
        g.Clip(view);
        for(int i=offset/pitch;i<entries.Length;i++){
            var r=Tile(i);
            if(r.Top>=view.Bottom)break;
            bool over=hover==i || hover==More+i;
            g.Fill(r,tile);
            if(i==0)Frame(r,t.Accent,Px(2));
            else if(over && pressed!=i)Frame(r,hc?ink:Gray(169),Px(2));
            g.Label(previews[i],g.Body,new Rectangle(Px(29),r.Top+Px(8),Px(212),(int)Math.Ceiling(48*zoom)),ink);
            PaintDots(i,r,ink,secondary);
            if(entries[i].Pinned)g.Label("\uE718",g.More,new Rectangle(Px(252),r.Top+Px(41),Px(16),Px(16)),ink);
        }
        g.Unclip();
        if(maximum>0){
            var thumb=Slider();
            g.Fill(rail,hc?t.Background:Gray(light?240:30));
            g.Fill(thumb,hc?ink:Gray(light?(pressed==Thumb?100:hover==Thumb?135:185):(pressed==Thumb?148:hover==Thumb?110:75)));
            int x=rail.Left+Px(4);
            g.Label("\uE70E",g.Arrow,new Rectangle(x,rail.Top+Px(4),Px(10),Px(10)),hover==Up?t.Accent:ink);
            g.Label("\uE70D",g.Arrow,new Rectangle(x,rail.Bottom-Px(12),Px(10),Px(10)),hover==Down?t.Accent:ink);
        }
        if(menu!=None)PaintCommands(ink);
        PaintError(ink);
        Frame(ClientRectangle,edge,Math.Max(1,Px(1)));
    }
}

// DWM supplies the blurred background, without reading any screen pixels. Keep it
// behind the layered surface so the compositor never filters the text or borders.
internal sealed class HistoryBackdrop:Form {
    [StructLayout(LayoutKind.Sequential)] struct Policy { public int state,flags,tint,animation; }
    [StructLayout(LayoutKind.Sequential)] struct Attribute { public int id;public IntPtr data;public int size; }
    [DllImport("user32.dll")] static extern bool SetWindowCompositionAttribute(IntPtr hwnd,ref Attribute value);
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000088;p.ClassStyle|=0x20000;return p;}}
    protected override void OnPaintBackground(PaintEventArgs e){}
    internal static HistoryBackdrop TryOpen(Form owner,Rectangle bounds){
        var layer=new HistoryBackdrop{FormBorderStyle=FormBorderStyle.None,AutoScaleMode=AutoScaleMode.None,
            StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,Bounds=bounds};
        var a=new Attribute{id=19,size=Marshal.SizeOf(typeof(Policy))};
        a.data=Marshal.AllocHGlobal(a.size);
        try{
            Marshal.StructureToPtr(new Policy{state=3},a.data,false); // ACCENT_ENABLE_BLURBEHIND
            if(SetWindowCompositionAttribute(layer.Handle,ref a)){
                layer.Owner=owner;
                layer.Show();return layer;
            }
        }catch(EntryPointNotFoundException){}
        finally{Marshal.FreeHGlobal(a.data);}
        layer.Dispose();return null;
    }
}
