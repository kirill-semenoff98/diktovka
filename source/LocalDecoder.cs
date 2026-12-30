using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

// One short-lived worker per recording. A redirected pipe carries keywords and PCM.
// Never put foreground content in process arguments, files or diagnostic messages.
// Native layout: whisper.cpp b5907, whisper.h 1.9.6, Windows x64, C++ bool = one byte.
internal static class LocalDecoder {
    [StructLayout(LayoutKind.Sequential)] struct Context {
        internal byte gpu,flash;
        internal int device;
        internal byte dtw;
        internal int preset,top;
        internal UIntPtr count;
        internal IntPtr heads;
        internal UIntPtr memory;
    }
    [StructLayout(LayoutKind.Sequential)] struct Parameters {
        internal int strategy,threads,history,offset,duration;
        internal byte translate,reset,noTimes,single,special,progress,realtime,printTimes,tokenTimes;
        internal float tokenThreshold,sumThreshold;
        internal int lineLength;
        internal byte split;
        internal int maxTokens;
        internal byte debug;
        internal int audioContext;
        internal byte diarize;
        internal IntPtr suppressRegex,initial;
        internal byte carry;
        internal IntPtr tokens;
        internal int tokenCount;
        internal IntPtr language;
        internal byte detect,blank,nonSpeech;
        internal float temp,initialTime,lengthPenalty,tempIncrement,entropy,prob,noSpeech;
        internal int best,beam;
        internal float patience;
        internal IntPtr segmentFn,segmentData,progressFn,progressData,beginFn,beginData,abortFn,abortData,filterFn,filterData;
        internal IntPtr rules;
        internal UIntPtr ruleCount,startRule;
        internal float penalty;
        internal byte vad;
        internal IntPtr vadModel;
        internal float threshold;
        internal int minSpeech,minSilence;
        internal float maxSpeech;
        internal int pad;
        internal float overlap;
    }
    const string Lib="whisper.dll";
    [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr AddDllDirectory(string path);
    [DllImport("ggml.dll")] static extern void ggml_backend_load_all_from_path(string path);
    [DllImport(Lib)] static extern IntPtr whisper_version();
    [DllImport(Lib)] static extern Context whisper_context_default_params();
    [DllImport(Lib)] static extern IntPtr whisper_init_from_file_with_params(string path,Context options);
    [DllImport(Lib)] static extern Parameters whisper_full_default_params(int strategy);
    [DllImport(Lib)] static extern int whisper_tokenize(IntPtr ctx,byte[] utf8,[Out] int[] ids,int capacity);
    [DllImport(Lib)] static extern int whisper_n_text_ctx(IntPtr ctx);
    [DllImport(Lib)] static extern int whisper_full(IntPtr ctx,Parameters options,float[] samples,int n);
    [DllImport(Lib)] static extern int whisper_full_n_segments(IntPtr ctx);
    [DllImport(Lib)] static extern IntPtr whisper_full_get_segment_text(IntPtr ctx,int index);
    [DllImport(Lib)] static extern void whisper_free(IntPtr ctx);

    static int[] Tokenize(IntPtr ctx,string[] terms){
        // Keep room for the previous audio segment even on long utterances.
        int limit=Math.Min(144,whisper_n_text_ctx(ctx)/2-1);
        var ids=new int[256];
        string prompt="";
        int used=0;
        foreach(string term in terms){
            string next=prompt+(used==0?"":", ")+term;
            int n=whisper_tokenize(ctx,Encoding.UTF8.GetBytes(next+".\0"),ids,ids.Length);
            if(n<=0 || n>limit)break;
            prompt=next;used++;
        }
        if(used==0)throw new InvalidDataException();
        int count=whisper_tokenize(ctx,Encoding.UTF8.GetBytes(prompt+".\0"),ids,ids.Length);
        if(count<=0 || count>limit)throw new InvalidDataException();
        Array.Resize(ref ids,count);
        Console.Error.WriteLine("hints="+used+" tokens="+count);
        return ids;
    }
    static string Decode(IntPtr ctx,string[] terms,byte[] pcm){
        var samples=new float[pcm.Length/2];
        for(int i=0;i<samples.Length;i++)samples[i]=BitConverter.ToInt16(pcm,i*2)/32768f;
        int[] tokens=Tokenize(ctx,terms);
        var args=whisper_full_default_params(0);
        args.threads=5;args.noTimes=1;args.progress=args.printTimes=args.realtime=0;
        args.nonSpeech=1;args.best=args.beam=1;args.carry=1;
        var pinned=GCHandle.Alloc(tokens,GCHandleType.Pinned);
        try{
            args.tokens=pinned.AddrOfPinnedObject();args.tokenCount=tokens.Length;
            args.language=Marshal.StringToHGlobalAnsi("auto");
            try{
                if(whisper_full(ctx,args,samples,samples.Length)!=0)throw new InvalidDataException();
                var result=new StringBuilder();
                int n=whisper_full_n_segments(ctx);
                for(int i=0;i<n;i++){
                    var p=whisper_full_get_segment_text(ctx,i);
                    if(p==IntPtr.Zero)continue;
                    int count=0;while(Marshal.ReadByte(p,count)!=0)count++;
                    var utf=new byte[count];Marshal.Copy(p,utf,0,count);
                    result.Append(Encoding.UTF8.GetString(utf));
                }
                return result.ToString();
            }finally{Marshal.FreeHGlobal(args.language);}
        }finally{pinned.Free();}
    }
    // Called before any WinForms initialization and before the single-instance mutex.
    internal static int Worker(string variant){
        try{
            if((variant!="cpu" && variant!="cuda") || !Console.IsInputRedirected || !Console.IsOutputRedirected)return 2;
            if(IntPtr.Size!=8 || Marshal.SizeOf(typeof(Context))!=48 || Marshal.SizeOf(typeof(Parameters))!=304)return 3;
            byte[] pcm;string[] terms;
            using(var pipe=new BinaryReader(Console.OpenStandardInput(),Encoding.UTF8)){
                int size=pipe.ReadInt32();
                if(size<=0 || size>8192)return 4;
                terms=Encoding.UTF8.GetString(pipe.ReadBytes(size)).Split('\n');
                int bytes=pipe.ReadInt32();
                if(bytes<8000 || bytes>32000*610 || bytes%2!=0 || terms.Length>64)return 4;
                pcm=pipe.ReadBytes(bytes);if(pcm.Length!=bytes || !Recognition.Audible(pcm))return 4;
            }
            string dir=Path.Combine(Recognition.Root,variant);
            if(!SetDefaultDllDirectories(0xc00) || AddDllDirectory(dir)==IntPtr.Zero)return 5;
            Directory.SetCurrentDirectory(dir);
            if(Marshal.PtrToStringAnsi(whisper_version())!="1.9.6")return 6;
            ggml_backend_load_all_from_path(".");
            var config=whisper_context_default_params();
            config.gpu=(byte)(variant=="cuda"?1:0);config.flash=1;
            var ctx=whisper_init_from_file_with_params("../"+Recognition.Model,config);
            if(ctx==IntPtr.Zero)return 7;
            try{
                var result=Encoding.UTF8.GetBytes(Decode(ctx,terms,pcm));
                using(var output=Console.OpenStandardOutput())output.Write(result,0,result.Length);
            }finally{whisper_free(ctx);}
            return 0;
        }catch{return 8;}
    }
}
