using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// WinMM owns each buffer from waveInAddBuffer until WHDR_DONE. Only the UI thread drains it.
internal sealed class Microphone : IDisposable {
    [StructLayout(LayoutKind.Sequential, Pack=2)]
    struct Format { public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public IntPtr data; public uint length, recorded; public IntPtr user;
        public uint flags, loops; public IntPtr next, reserved;
    }
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, uint id, ref Format format, IntPtr callback, IntPtr data, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr p,int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr p,int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr p,int size);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] internal static extern uint waveInGetNumDevs();
    public static bool SupportsInput(){
        Format f=new Format{tag=1,channels=1,rate=16000,bytes=32000,align=2,bits=16};
        IntPtr unused;
        // WAVE_FORMAT_QUERY validates the format without opening the microphone.
        return waveInOpen(out unused,0xffffffff,ref f,IntPtr.Zero,IntPtr.Zero,1)==0;
    }
    const int size=3200;
    static readonly int hs=Marshal.SizeOf(typeof(Header));
    readonly List<IntPtr> buffers=new List<IntPtr>();
    readonly byte[] chunk=new byte[size];
    readonly MemoryStream pcm=new MemoryStream();
    int index;
    IntPtr h;
    public double Peak { get; private set; }
    public double Seconds { get {return pcm.Length/32000.0;} }
    static void Check(int error){ if(error!=0) throw new IOException("WinMM "+error); }
    public void Start() {
        Format f=new Format{tag=1,channels=1,rate=16000,bytes=32000,align=2,bits=16};
        Check(waveInOpen(out h,0xffffffff,ref f,IntPtr.Zero,IntPtr.Zero,0));
        try {
            for(int i=0;i<32;i++) {
                IntPtr p=Marshal.AllocHGlobal(hs+size);
                Header b=new Header{data=IntPtr.Add(p,hs),length=size};
                Marshal.StructureToPtr(b,p,false);
                int rc=waveInPrepareHeader(h,p,hs);
                if(rc!=0){Marshal.FreeHGlobal(p);Check(rc);}
                buffers.Add(p);
                Check(waveInAddBuffer(h,p,hs));
            }
            Check(waveInStart(h));
        } catch {Dispose();throw;}
    }
    public void Drain(bool again) {
        for(int i=0;i<buffers.Count;i++){
            IntPtr p=buffers[index];
            var b=(Header)Marshal.PtrToStructure(p,typeof(Header));
            if((b.flags&1)==0) break;
            int n=(int)Math.Min(b.recorded,size);
            if(n>0) {
                Marshal.Copy(b.data,chunk,0,n);
                pcm.Write(chunk,0,n);
                int peak=0;
                for(int k=0;k+1<n;k+=2)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(chunk,k)));
                Peak=peak/32768.0;
            }
            if(again) Check(waveInAddBuffer(h,p,hs));
            index=(index+1)%buffers.Count;
        }
    }
    public byte[] Finish(){
        Check(waveInReset(h));Drain(false);
        byte[] result=pcm.ToArray();Dispose();return result;
    }
    public void Dispose(){
        if(h==IntPtr.Zero)return;
        waveInReset(h);
        foreach(IntPtr p in buffers)if(waveInUnprepareHeader(h,p,hs)==0)Marshal.FreeHGlobal(p);
        buffers.Clear();waveInClose(h);h=IntPtr.Zero;
        pcm.Dispose();
    }
}

internal static class Recognition {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public const string Model="models/ggml-large-v3-turbo-q8_0.bin";
    public static string Clean(string s){
        s=Regex.Replace(s,@"\[(?:BLANK_AUDIO|MUSIC|silence|музыка|тишина|аплодисменты)\]"," ",RegexOptions.IgnoreCase);
        s=Regex.Replace(s,@"\s+"," ").Trim();
        if(!Regex.IsMatch(s,@"[\p{L}\d]"))return "";
        return s;
    }
    public static bool Audible(byte[] data){
        if(data.Length<8000)return false;
        int strong=0;
        for(int i=0;i+1<data.Length;i+=640) {
            double e=0;int last=Math.Min(i+640,data.Length-1);
            for(int j=i;j<last;j+=2){double x=BitConverter.ToInt16(data,j);e+=x*x;}
            if(e>320*85*85 && ++strong>=4)return true;
        }
        return false;
    }
    public static byte[] Wave(byte[] pcm) {
        var b=new MemoryStream();
        using(var wr=new BinaryWriter(b)){
            wr.Write(0x46464952);wr.Write(pcm.Length+36);wr.Write(0x45564157);
            wr.Write(0x20746d66);wr.Write(16);wr.Write((short)1);wr.Write((short)1);
            wr.Write(16000);wr.Write(32000);wr.Write((short)2);wr.Write((short)16);
            wr.Write(0x61746164);wr.Write(pcm.Length);wr.Write(pcm);
        }
        return b.ToArray();
    }
    public static string Run(byte[] pcm,CancellationToken cancel,out string backend) {
        return Run(pcm,cancel,SpeechHints.Empty,out backend);
    }
    public static string Run(byte[] pcm,CancellationToken cancel,SpeechHints hints,out string backend) {
        backend="";
        if(!Audible(pcm))return "";
        if(!File.Exists(Path.Combine(Root,Model)))throw new FileNotFoundException(Model);
        // Keep the original CLI as a fallback for older or incompatible native builds.
        // Only the private worker ever sees contextual vocabulary.
        if(hints.Terms.Length!=0){
            try{
                string text=Transcribe(pcm,cancel,hints.Payload(),out backend);
                return hints.RestoreSpelling(text);
            }catch(OperationCanceledException){throw;}
            catch{DeliveryTrace.Record("context=decoder-fallback");}
        }
        return Transcribe(pcm,cancel,null,out backend);
    }
    static string Transcribe(byte[] pcm,CancellationToken cancel,byte[] hints,out string backend){
        backend="";
        var audio=hints==null?Wave(pcm):pcm;
        foreach(string variant in new[]{"cuda","cpu"}) {
            cancel.ThrowIfCancellationRequested();
            if(variant=="cuda" && !File.Exists(Path.Combine(Root,variant,"whisper.dll")))continue;
            try {
                string exe=hints==null?Path.Combine(Root,variant,"whisper-cli.exe"):
                    typeof(Recognition).Assembly.EntryPoint.DeclaringType==typeof(Program)?
                    typeof(Recognition).Assembly.Location:Path.Combine(Root,"Диктовка.exe");
                string args=hints==null?"-m "+Model+" -t 5 -l auto -nt -sns -bs 1 -bo 1 -otxt -of - -f -":
                    "--local-decoder "+variant;
                ProcessStartInfo si=new ProcessStartInfo(exe,args);
                si.WorkingDirectory=Root;
                si.UseShellExecute=false;si.CreateNoWindow=true;
                si.RedirectStandardInput=si.RedirectStandardOutput=si.RedirectStandardError=true;
                si.StandardOutputEncoding=si.StandardErrorEncoding=new UTF8Encoding(false);
                using(var child=Process.Start(si))
                using(cancel.Register(delegate{try{if(!child.HasExited)child.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}})){
                    try {
                        var output=child.StandardOutput.ReadToEndAsync();
                        var diagnostic=child.StandardError.ReadToEndAsync();
                        var writer=Task.Run(delegate{
                            using(var input=new BinaryWriter(child.StandardInput.BaseStream)){
                                if(hints!=null){input.Write(hints.Length);input.Write(hints);input.Write(audio.Length);}
                                input.Write(audio);
                            }
                        });
                        var time=Stopwatch.StartNew();
                        while(!child.WaitForExit(75)){
                            cancel.ThrowIfCancellationRequested();
                            if(time.Elapsed.TotalSeconds>60+pcm.Length/16000.0)throw new TimeoutException();
                        }
                        cancel.ThrowIfCancellationRequested();
                        if(child.ExitCode!=0)throw new IOException("Whisper "+child.ExitCode);
                        writer.GetAwaiter().GetResult();
                        backend=diagnostic.Result.Contains("using CUDA")?"CUDA":"CPU";
                        return Clean(output.Result);
                    } finally {
                        try {if(!child.HasExited)child.Kill();}catch{}
                    }
                }
            }catch(OperationCanceledException){throw;}
            catch{ cancel.ThrowIfCancellationRequested();if(variant=="cpu")throw; }
        }
        throw new IOException("Whisper");
    }
}
