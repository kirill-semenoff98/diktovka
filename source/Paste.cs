using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.IO;
using System.Linq;

// Short, content-free troubleshooting log. Never include a field value, title, process path, or clipboard contents.
internal static class DeliveryTrace {
    static readonly object gate=new object();
    internal static string DirectoryPath;
    internal static void Record(string code){
        if(String.IsNullOrEmpty(DirectoryPath))return;
        try{
            lock(gate){
                Directory.CreateDirectory(DirectoryPath);
                string file=Path.Combine(DirectoryPath,"delivery.log");
                var lines=File.Exists(file)?File.ReadAllLines(file):new string[0];
                var next=lines.Skip(Math.Max(0,lines.Length-39)).Concat(new[]{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+code});
                File.WriteAllLines(file,next.ToArray(),Encoding.UTF8);
            }
        }catch{}
    }
}

// Temporary plain text for Chromium's paste command. Original formats stay as opaque native handles in RAM.
internal sealed class PasteLease : IDisposable {
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll",SetLastError=true)] static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClipboardFormatName(uint f,StringBuilder name,int n);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr p);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr p);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr p);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr p);
    [DllImport("ole32.dll")] static extern IntPtr OleDuplicateData(IntPtr source,ushort format,uint flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr h);
    sealed class Item {
        public uint Format;
        public IntPtr Handle;
        public void Free(){
            if(Handle==IntPtr.Zero)return;
            if(Format==2||Format==9)DeleteObject(Handle);
            else if(Format==14)DeleteEnhMetaFile(Handle);
            else GlobalFree(Handle);
            Handle=IntPtr.Zero;
        }
        public bool Put(){
            if(SetClipboardData(Format,Handle)==IntPtr.Zero)return false;
            Handle=IntPtr.Zero;return true;
        }
    }
    readonly List<Item> old=new List<Item>();
    readonly IntPtr owner;
    uint stamp;
    bool installed;
    public PasteLease(IntPtr h){owner=h;}
    bool Open(){
        if(owner==IntPtr.Zero)return false;
        for(int i=0;i<12;i++){
            if(OpenClipboard(owner))return true;
            Thread.Sleep(15);
        }
        return false;
    }
    static string FormatName(uint format){
        if(format<0xc000)return "";
        StringBuilder n=new StringBuilder(160);GetClipboardFormatName(format,n,160);return n.ToString();
    }
    bool Save(){
        List<uint> formats=new List<uint>();
        for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f)){
            if(formats.Count>64 || formats.Contains(f))return false;
            formats.Add(f);
        }
        if(Marshal.GetLastWin32Error()!=0)return false;
        ulong bytes=0;
        foreach(uint format in formats){
            // OLE ownership structures are private to the original owner. Never restore stale pointers.
            string name=FormatName(format);
            if(name=="Ole Private Data" || name=="DataObject" || name=="Ole Clipboard Persistence On Flush")continue;
            if((format==1||format==7) && formats.Contains(13))continue;
            if(format==2 && (formats.Contains(8)||formats.Contains(17)))continue;
            if(format==3 && formats.Contains(14))continue;
            if(format==3 || (format>=0x80 && format<0xc000) || name=="FileContents")return false;
            IntPtr h=GetClipboardData(format);
            if(h==IntPtr.Zero)return false;
            if(format!=2 && format!=9 && format!=14){
                ulong size=GlobalSize(h).ToUInt64();
                if(size==0 || size>64*1024*1024 || (bytes+=size)>96*1024*1024)return false;
            }
            IntPtr copy=OleDuplicateData(h,(ushort)format,2);
            if(copy==IntPtr.Zero)return false;
            old.Add(new Item{Format=format,Handle=copy});
        }
        return formats.Count==0 || old.Count>0;
    }
    static Item Make(uint format,byte[] content){
        if(format==0)throw new IOException();
        Item result=new Item{Format=format,Handle=GlobalAlloc(0x42,(UIntPtr)content.Length)};
        if(result.Handle==IntPtr.Zero)throw new OutOfMemoryException();
        IntPtr ptr=GlobalLock(result.Handle);
        if(ptr==IntPtr.Zero){result.Free();throw new IOException();}
        try{Marshal.Copy(content,0,ptr,content.Length);}finally{GlobalUnlock(result.Handle);}
        return result;
    }
    bool RestoreOpened(){
        if(!EmptyClipboard())return false;
        bool ok=true;
        foreach(Item it in old)if(!it.Put())ok=false;
        return ok;
    }
    public bool Put(string text) {
        if(!Open())return false;
        var items=new List<Item>();
        try {
            if(!Save())return false;
            items.Add(Make(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),new byte[4]));
            items.Add(Make(RegisterClipboardFormat("CanUploadToCloudClipboard"),new byte[4]));
            items.Add(Make(RegisterClipboardFormat("CanIncludeInClipboardHistory"),new byte[4]));
            items.Add(Make(13,Encoding.Unicode.GetBytes(text+"\0")));
            if(!EmptyClipboard())return false;
            foreach(var item in items)if(!item.Put()){RestoreOpened();return false;}
            installed=true;
            return true;
        }finally{
            CloseClipboard();
            // Windows can synthesize locale/text formats when the writer closes the clipboard.
            if(installed)stamp=GetClipboardSequenceNumber();
            foreach(Item it in items)it.Free();
        }
    }
    public bool StillOurs(){
        return installed && stamp==GetClipboardSequenceNumber() && GetClipboardOwner()==owner;
    }
    public string Restored="untouched";
    public void Dispose(){
        try{
            if(!installed)return;
            if(!StillOurs()){Restored="changed";return;}
            if(!Open()){Restored="busy";return;}
            try{
                if(!StillOurs()){Restored="changed";return;}
                Restored=RestoreOpened()?"ok":"failed";
            }finally{CloseClipboard();}
        }finally{installed=false;foreach(var it in old)it.Free();old.Clear();}
    }
}
