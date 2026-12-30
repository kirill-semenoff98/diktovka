using System;
using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;

internal static class ClipboardCheck {
    [StructLayout(LayoutKind.Sequential)] struct Security {public int size;public IntPtr descriptor;public int inherit;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateWindowStation(string name,uint flags,uint access,ref Security security);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktop(string name,IntPtr dev,IntPtr dm,uint flags,uint access,ref Security security);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex,string c,string t,int style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr inst,IntPtr param);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint f);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint f,IntPtr p);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr p);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr p);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    static IntPtr owner;
    static uint extra;
    static void Check(bool ok,string detail){if(!ok)throw new Exception(detail+" "+new Win32Exception().Message);}
    static void Put(uint format,string s){
        var bytes=Encoding.Unicode.GetBytes(s+"\0");IntPtr handle=GlobalAlloc(0x42,(UIntPtr)bytes.Length);
        Marshal.Copy(bytes,0,GlobalLock(handle),bytes.Length);GlobalUnlock(handle);
        Check(SetClipboardData(format,handle)!=IntPtr.Zero,"write");
    }
    static void Set(string s,bool rich){
        Check(OpenClipboard(owner),"open");
        try{Check(EmptyClipboard(),"clear");Put(13,s);if(rich)Put(extra,"synthetic");}finally{CloseClipboard();}
    }
    static bool Is(uint format,string expected){
        Check(OpenClipboard(owner),"open check");
        try{
            IntPtr h=GetClipboardData(format);
            if(h==IntPtr.Zero)return expected==null;
            try{return Marshal.PtrToStringUni(GlobalLock(h))==expected;}finally{GlobalUnlock(h);}
        }finally{CloseClipboard();}
    }
    internal static readonly string FixtureName="Fixture"+Guid.NewGuid().ToString("N");
    internal static void Isolate(){
        // Fresh, noninteractive window station. Never attach to a user's clipboard or input desktop.
        var attributes=new Security{size=Marshal.SizeOf(typeof(Security)),inherit=1};
        var station=CreateWindowStation("DictationTest"+Guid.NewGuid().ToString("N"),0,0x37f,ref attributes);
        Check(station!=IntPtr.Zero && SetProcessWindowStation(station),"private station");
        var desktop=CreateDesktop(FixtureName,IntPtr.Zero,IntPtr.Zero,0,0x1ff,ref attributes);
        Check(desktop!=IntPtr.Zero && SetThreadDesktop(desktop),"fixture desktop");
    }
    static int Main(){
        try{
            Isolate();
            owner=CreateWindowEx(0,"STATIC","",0,0,0,0,0,(IntPtr)(-3),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            Check(owner!=IntPtr.Zero,"owner");extra=RegisterClipboardFormat(FixtureName);
            Check(Is(13,null),"clean");
            for(int i=0;i<4;i++){
                string initial=i==0?null:"Было №"+i;
                if(initial!=null)Set(initial,i>=2);
                string temp="Новый текст 👍"+new string('ж',12000);
                var lease=new PasteLease(owner);
                using(lease){
                    Check(lease.Put(temp),"prepare");
                    Check(lease.StillOurs(),"sequence");
                    Check(Is(13,temp) && Is(extra,null),"temporary");
                    Check(lease.StillOurs(),"after read");
                    if(i==3)Set("другое",false);
                }
                Check(Is(13,i==3?"другое":initial) && Is(extra,i==2?"synthetic":null),"restore");
                Console.WriteLine("OK private fixture "+i+" restore="+lease.Restored);
            }
            Set("fixture",true);
            Exception failure=null;
            var sta=new System.Threading.Thread(new System.Threading.ThreadStart(delegate{
                try{Check(IsClipboardFormatAvailable(extra),"private clipboard marker");System.Windows.Forms.Clipboard.SetDataObject("Скопировано из истории",true,6,40);}
                catch(Exception e){failure=e;}
            }));
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();sta.Join();
            if(failure!=null)throw failure;
            Check(Is(13,"Скопировано из истории"),"history data");
            var fromHistory=new PasteLease(owner);
            using(fromHistory){
                Check(fromHistory.Put("Тест"),"from history");
                Check(Is(13,"Тест") && fromHistory.StillOurs(),"temporary after history");
            }
            Check(Is(13,"Скопировано из истории"),"history restored");
            Console.WriteLine("OK WinForms clipboard restore="+fromHistory.Restored);
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 2;}
    }
}
