using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

internal class Entry {
    public DateTime When;
    public string Text;
    public bool Pinned;
}
internal sealed class History {
    internal const int Limit=20;
    [StructLayout(LayoutKind.Sequential)] struct BootEnvironment {
        internal Guid id;
        internal int firmware;
        internal long flags;
    }
    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int key,out BootEnvironment info,int bytes,out int written);
    internal static Guid CurrentBoot(){
        // A boot identifier survives app restarts, sleep and wall-clock changes.
        // If unavailable, never infer a restart from the age of a dictation.
        try{
            BootEnvironment info;int written;
            if(NtQuerySystemInformation(90,out info,Marshal.SizeOf(typeof(BootEnvironment)),out written)==0 && written>=16)
                return info.id;
        }catch(EntryPointNotFoundException){}
        return Guid.Empty;
    }
    const int Legacy=0x31444b48,WithPins=0x32444b48;
    public readonly List<Entry> Items=new List<Entry>();
    public readonly string Folder;
    public bool Error {get;private set;}
    bool unreadable,bootSaved;
    readonly Guid boot;
    internal History(string path):this(path,CurrentBoot()){}
    internal History(string path,Guid bootId){
        Folder=path;boot=bootId;
        string file=Path.Combine(path,"history.dat");
        if(!File.Exists(file))return;
        byte[] data=null;
        try{
            data=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
            using(var r=new BinaryReader(new MemoryStream(data),Encoding.UTF8)){
                int version=r.ReadInt32();
                if(version!=Legacy && version!=WithPins)throw new IOException();
                int count=r.ReadInt32();
                if(count<0 || count>(data.Length-8)/9 || (version==Legacy && count>Limit))throw new IOException();
                for(int i=0;i<count;i++){
                    var item=new Entry{When=DateTime.FromBinary(r.ReadInt64()),Text=r.ReadString()};
                    if(version==WithPins)item.Pinned=r.ReadBoolean();
                    Items.Add(item);
                }
            }
        }catch{Items.Clear();Error=unreadable=true;}
        finally{if(data!=null)Array.Clear(data,0,data.Length);}
        if(!unreadable)CheckBoot();
    }
    string Marker {get{return Path.Combine(Folder,"history.boot");}}
    void RememberBoot(){
        if(bootSaved || boot==Guid.Empty)return;
        string file=Marker,temp=file+".new";
        File.WriteAllBytes(temp,boot.ToByteArray());
        if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        bootSaved=true;
    }
    void CheckBoot(){
        if(boot==Guid.Empty)return;
        try{
            if(File.Exists(Marker)){
                var previous=File.ReadAllBytes(Marker);
                if(previous.Length==16){
                    Guid prior=new Guid(previous);
                    if(prior==boot){bootSaved=true;return;}
                    if(prior!=Guid.Empty && Items.RemoveAll(e=>!e.Pinned)>0){
                        // Persist the filtered list before advancing the boot marker.
                        Save();return;
                    }
                }
            }
            // First upgrade keeps the existing history exactly as it is.
            RememberBoot();
        }catch(IOException){Error=true;}
        catch(UnauthorizedAccessException){Error=true;}
    }
    static void Trim(List<Entry> entries,Entry keep){
        int used=0;
        foreach(var e in entries)if(!e.Pinned)used++;
        for(int i=entries.Count-1;used>Limit && i>=0;i--){
            if(entries[i].Pinned || entries[i]==keep)continue;
            entries.RemoveAt(i);used--;
        }
    }
    public void Add(string text){
        if(String.IsNullOrWhiteSpace(text))return;
        Items.Insert(0,new Entry{When=DateTime.Now,Text=text});
        Trim(Items,Items[0]);
        Save();
    }
    internal bool TogglePin(Entry item){
        int i=Items.IndexOf(item);
        if(i<0)return false;
        var next=new List<Entry>(Items);
        next[i]=new Entry{When=item.When,Text=item.Text,Pinned=!item.Pinned};
        if(!next[i].Pinned)Trim(next,next[i]);
        return Commit(next);
    }
    internal bool Delete(Entry item){
        var next=new List<Entry>(Items);
        return next.Remove(item) && Commit(next);
    }
    internal bool ClearUnpinned(){return Commit(Items.FindAll(e=>e.Pinned));}
    // User edits are transactional, including an empty history. A failed disk
    // write must not appear successful or evict the last in-memory dictation.
    bool Commit(List<Entry> next){
        if(!Write(next))return false;
        Items.Clear();Items.AddRange(next);Error=false;return true;
    }
    public void Save(){Error=!Write(Items);}
    internal void OnSystemExit(){
        if(!unreadable && Items.RemoveAll(e=>!e.Pinned)>0)Save();
    }
    bool Write(List<Entry> entries){
        if(unreadable)return false;
        string p=Path.Combine(Folder,"history.dat"),temp=p+".new";
        byte[] data=null;
        try{
            Directory.CreateDirectory(Folder);
            var buffer=new MemoryStream();
            using(var w=new BinaryWriter(buffer,Encoding.UTF8)){
                bool pins=entries.Count>Limit || entries.Exists(e=>e.Pinned);
                w.Write(pins?WithPins:Legacy);w.Write(entries.Count);
                foreach(var e in entries){
                    w.Write(e.When.ToBinary());w.Write(e.Text);
                    if(pins)w.Write(e.Pinned);
                }
            }
            data=buffer.ToArray();
            byte[] encrypted=ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temp,encrypted);
            if(File.Exists(p))File.Replace(temp,p,null);else File.Move(temp,p);
            // A marker failure cannot roll back a history write already committed.
            try{RememberBoot();}catch(IOException){}catch(UnauthorizedAccessException){}
            return true;
        }catch{try{File.Delete(temp);}catch{}return false;}
        finally{if(data!=null)Array.Clear(data,0,data.Length);}
    }
}
internal static class Palette {
    public static GraphicsPath Round(float x,float y,float w,float h,float r){
        var p=new GraphicsPath();
        p.AddArc(x,y,2*r,2*r,180,90);p.AddArc(x+w-2*r,y,2*r,2*r,270,90);
        p.AddArc(x+w-2*r,y+h-2*r,2*r,2*r,0,90);p.AddArc(x,y+h-2*r,2*r,2*r,90,90);p.CloseFigure();return p;
    }
    public static void Rect(Graphics g,Color c,float x,float y,float w,float h,float r){
        using(var path=Round(x,y,w,h,r))using(var b=new SolidBrush(c))g.FillPath(b,path);
    }
    public static void Label(Graphics g,string value,float x,float y,float w,float h,float size,Color color,bool bold,bool center=false,bool wrap=false){
        using(var font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(color))
        using(var fmt=new StringFormat()){
            fmt.Alignment=center?StringAlignment.Center:StringAlignment.Near;
            fmt.LineAlignment=wrap?StringAlignment.Near:StringAlignment.Center;
            fmt.Trimming=StringTrimming.EllipsisCharacter;
            fmt.FormatFlags=wrap?StringFormatFlags.LineLimit:StringFormatFlags.NoWrap;
            g.DrawString(value,font,b,new RectangleF(x,y,w,h),fmt);
        }
    }
}
