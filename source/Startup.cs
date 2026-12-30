using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A user-controlled shortcut. Never register the application during installation or startup.
internal sealed class Startup {
    const string Marker="Diktovka - start at sign-in";
    readonly string folder,executable;
    internal Startup():this(Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.DoNotVerify),Application.ExecutablePath){}
    internal Startup(string directory,string path){folder=directory;executable=path;}
    string Shortcut {
        get {
            if(String.IsNullOrEmpty(folder))throw new DirectoryNotFoundException();
            return Path.Combine(folder,"Diktovka.lnk");
        }
    }
    // Only touch shortcuts created by this feature. A portable copy can move.
    bool Inspect(string path,bool create){
        dynamic shell=null,link=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            link=shell.CreateShortcut(path);
            if(create){
                link.TargetPath=executable;
                link.WorkingDirectory=Path.GetDirectoryName(executable);
                link.Description=Marker;
                link.Save();
                return true;
            }
            if(link.Description!=Marker || !String.IsNullOrEmpty((string)link.Arguments))
                throw new IOException("Unmanaged shortcut");
            return String.Equals((string)link.TargetPath,executable,StringComparison.OrdinalIgnoreCase);
        }finally{
            if(link!=null)Marshal.ReleaseComObject(link);
            if(shell!=null)Marshal.ReleaseComObject(shell);
        }
    }
    internal bool Enabled {
        get {string path=Shortcut;return File.Exists(path) && Inspect(path,false);}
    }
    internal void Set(bool enabled){
        string path=Shortcut;
        bool exists=File.Exists(path);
        bool current=exists && Inspect(path,false);
        if(!enabled){
            if(current)File.Delete(path);
            return;
        }
        if(current)return;
        Directory.CreateDirectory(folder);
        string temporary=Path.Combine(folder,"Diktovka-"+Guid.NewGuid().ToString("N")+".lnk");
        try{
            Inspect(temporary,true);
            if(!Inspect(temporary,false))throw new IOException("Shortcut verification failed");
            if(exists)File.Replace(temporary,path,null);else File.Move(temporary,path);
        }finally{
            if(File.Exists(temporary))File.Delete(temporary);
        }
    }
}
