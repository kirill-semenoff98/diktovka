using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.ComponentModel;
using System.Runtime.InteropServices;

// Direct2D software surface for the existing no-activate layered window.
// All coordinates are final device pixels at 96 units per inch. No image scaling.
// The slots below are from d2d1.h and dwrite.h in the Windows SDK, including IUnknown.
internal sealed class HistoryCanvas : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct TargetProperties {
        public int type,format,alpha; public float dpiX,dpiY; public int usage,level;
    }
    [StructLayout(LayoutKind.Sequential)] struct PixelProperties {
        public int format,alpha; public float dpiX,dpiY;
    }
    [StructLayout(LayoutKind.Sequential)] struct TileProperties {
        public int extendX,extendY,filter;
    }
    [StructLayout(LayoutKind.Sequential)] struct Bounds {
        public int left,top,right,bottom;
    }
    [StructLayout(LayoutKind.Sequential)] struct Box {
        public float left,top,right,bottom;
        public Box(Rectangle r){left=r.Left;top=r.Top;right=r.Right;bottom=r.Bottom;}
    }
    [StructLayout(LayoutKind.Sequential)] struct Ink {
        public float r,g,b,a;
        public Ink(Color c){r=c.R/255f;g=c.G/255f;b=c.B/255f;a=c.A/255f;}
    }
    [StructLayout(LayoutKind.Sequential)] struct Trimming {
        public int granularity,delimiter,count;
    }
    [StructLayout(LayoutKind.Sequential)] struct BitmapHeader {
        public int size,width,height;
        public short planes,bits;
        public int compression,bytes,xDpi,yDpi,used,important;
    }
    [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader header,
        int colors,out IntPtr pixels,IntPtr section,int offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int type,ref Guid iid,IntPtr options,out IntPtr factory);
    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int type,ref Guid iid,out IntPtr factory);
    delegate int CreateDC(IntPtr self,ref TargetProperties props,out IntPtr dc);
    delegate int BindDC(IntPtr self,IntPtr dc,ref Bounds bounds);
    delegate int CreateBrush(IntPtr self,ref Ink color,IntPtr props,out IntPtr brush);
    delegate int CreateBitmap(IntPtr self,Size size,int[] pixels,int pitch,ref PixelProperties props,out IntPtr image);
    delegate int CreatePattern(IntPtr self,IntPtr image,ref TileProperties tile,IntPtr props,out IntPtr brush);
    delegate void SetInk(IntPtr self,ref Ink color);
    delegate void ClearTarget(IntPtr self,IntPtr color);
    delegate void FillRect(IntPtr self,ref Box box,IntPtr brush);
    delegate void DrawBitmap(IntPtr self,IntPtr bitmap,ref Box box,float alpha,int sampling,IntPtr source);
    delegate void DrawText(IntPtr self,[MarshalAs(UnmanagedType.LPWStr)] string value,int count,IntPtr format,
                           ref Box bounds,IntPtr brush,int options,int measuringMode);
    delegate void SetMode(IntPtr self,int mode);
    delegate int SetWrapping(IntPtr self,int mode);
    delegate void PushClip(IntPtr self,ref Box bounds,int mode);
    delegate void ActionOnTarget(IntPtr self);
    delegate int EndDraw(IntPtr self,IntPtr tag1,IntPtr tag2);
    delegate int CreateFormat(IntPtr self,[MarshalAs(UnmanagedType.LPWStr)] string family,IntPtr collection,
        int weight,int style,int stretch,float size,[MarshalAs(UnmanagedType.LPWStr)] string locale,out IntPtr format);
    delegate int CreateSign(IntPtr self,IntPtr format,out IntPtr sign);
    delegate int SetTrim(IntPtr self,ref Trimming options,IntPtr sign);
    delegate int SetSpacing(IntPtr self,int method,float height,float baseline);
    [StructLayout(LayoutKind.Sequential)] struct Span { internal int start,length; }
    delegate int CreateLayout(IntPtr self,[MarshalAs(UnmanagedType.LPWStr)] string label,int length,
        IntPtr format,float width,float height,out IntPtr layout);
    delegate int SetPairKerning(IntPtr self,int enabled,Span range);
    delegate void DrawLayout(IntPtr target,PointF origin,IntPtr layout,IntPtr brush,int options);

    static T Method<T>(IntPtr obj,int slot) where T:class {
        var address=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }
    static void Check(int result){Marshal.ThrowExceptionForHR(result);}
    readonly List<IntPtr> resources=new List<IntPtr>();
    void Own(int result,ref IntPtr obj){Check(result);resources.Add(obj);}
    readonly IntPtr target,brush,write,grain;
    readonly Dictionary<string,IntPtr> commands=new Dictionary<string,IntPtr>();
    readonly FillRect fill;
    readonly CreateBitmap createBitmap;
    readonly DrawBitmap drawBitmap;
    readonly DrawText text;
    readonly SetInk ink;
    readonly PushClip push;
    readonly ActionOnTarget pop,begin;
    readonly EndDraw end;
    readonly ClearTarget clear;
    internal readonly IntPtr Title,Body,More,Arrow,Command,TipTitle;
    readonly Size size;
    IntPtr dc,dib,previous,pixels;
    internal HistoryCanvas(float scale,Size size){
        this.size=size;
        try{
            var iid=new Guid("06152247-6f50-465a-9245-118bfd3b6007");
            IntPtr d2d;
            Own(D2D1CreateFactory(0,ref iid,IntPtr.Zero,out d2d),ref d2d);
            var props=new TargetProperties{type=1,format=87,alpha=1,dpiX=96,dpiY=96}; // BGRA premultiplied
            Own(Method<CreateDC>(d2d,16)(d2d,ref props,out target),ref target);
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)throw new Win32Exception();
            var header=new BitmapHeader{size=40,width=size.Width,height=-size.Height,planes=1,bits=32};
            dib=CreateDIBSection(dc,ref header,0,out pixels,IntPtr.Zero,0);
            if(dib==IntPtr.Zero)throw new Win32Exception();
            previous=SelectObject(dc,dib);
            if(previous==IntPtr.Zero)throw new Win32Exception();
            var bounds=new Bounds{right=size.Width,bottom=size.Height};
            Check(Method<BindDC>(target,57)(target,dc,ref bounds));
            begin=Method<ActionOnTarget>(target,48);end=Method<EndDraw>(target,49);
            clear=Method<ClearTarget>(target,47);
            push=Method<PushClip>(target,45);pop=Method<ActionOnTarget>(target,46);
            fill=Method<FillRect>(target,17);text=Method<DrawText>(target,27);
            createBitmap=Method<CreateBitmap>(target,4);drawBitmap=Method<DrawBitmap>(target,26);
            Method<SetMode>(target,34)(target,2); // D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE, as in Win+V
            var color=new Ink(Color.White);
            Own(Method<CreateBrush>(target,8)(target,ref color,IntPtr.Zero,out brush),ref brush);
            ink=Method<SetInk>(brush,8);
            grain=CreateGrain();
            iid=new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
            Own(DWriteCreateFactory(0,ref iid,out write),ref write);
            Title=Font("Segoe UI",15*scale,20*scale,16*scale);
            Command=Font("Segoe UI",14*scale,20*scale,15*scale);
            Body=Font("Segoe UI",12*scale,16*scale,13*scale);
            TipTitle=Font("Segoe UI",12*scale,16*scale,13*scale,700);
            More=Font("Segoe MDL2 Assets",12*scale,12*scale,12*scale);
            Arrow=Font("Segoe MDL2 Assets",8*scale,8*scale,8*scale);
        }catch{Dispose();throw;}
    }
    // The clipboard's dark acrylic has subtle luminance variation. A fixed texture
    // keeps the grain still while the list moves. Draw it before any glyphs.
    IntPtr CreateGrain(){
        var noise=new int[128*128];var rng=new Random(731);
        for(int i=0;i<noise.Length;i++){
            int amount=rng.Next(4)+rng.Next(4)-3;
            noise[i]=amount>0?amount*0x01010101:(-amount*7)<<24;
        }
        IntPtr image,pattern;
        var pixels=new PixelProperties{format=87,alpha=1,dpiX=96,dpiY=96};
        Own(Method<CreateBitmap>(target,4)(target,new Size(128,128),noise,512,ref pixels,out image),ref image);
        var wrap=new TileProperties{extendX=1,extendY=1};
        Own(Method<CreatePattern>(target,7)(target,image,ref wrap,IntPtr.Zero,out pattern),ref pattern);
        return pattern;
    }
    internal void Grain(){
        var r=new Box(new Rectangle(Point.Empty,size));fill(target,ref r,grain);
    }
    IntPtr Font(string family,float size,float line,float baseline,int weight=400){
        IntPtr format,sign;
        Own(Method<CreateFormat>(write,15)(write,family,IntPtr.Zero,weight,0,5,size,Ui.Text("ru-RU","en-US"),out format),ref format);
        Check(Method<SetSpacing>(format,10)(format,1,line,baseline));
        Check(Method<SetWrapping>(format,5)(format,2)); // allow a long unbroken word to wrap
        var trim=new Trimming{granularity=1}; // character ellipsis within the layout's available lines
        Own(Method<CreateSign>(write,20)(write,format,out sign),ref sign);
        Check(Method<SetTrim>(format,9)(format,ref trim,sign));
        return format;
    }
    internal void Render(Action draw){
        begin(target);
        try{clear(target,IntPtr.Zero);draw();}finally{Check(end(target,IntPtr.Zero,IntPtr.Zero));}
    }
    internal Bitmap Copy(){
        using(var image=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,pixels))
            return image.Clone(new Rectangle(Point.Empty,size),image.PixelFormat);
    }
    internal void Present(IntPtr handle,Point at,byte alpha=255){Native.DrawDC(handle,dc,size,at,alpha);}
    internal void Clip(Rectangle area){var r=new Box(area);push(target,ref r,1);}
    internal void Unclip(){pop(target);}
    void Set(Color color){var c=new Ink(color);ink(brush,ref c);}
    internal void Fill(Rectangle area,Color color){
        var r=new Box(area);Set(color);fill(target,ref r,brush);
    }
    // The light follows the pointer, while the text stays aligned to the original pixels.
    internal void Light(Rectangle area,int[] argb,float opacity){
        var format=new PixelProperties{format=87,alpha=1,dpiX=96,dpiY=96};
        IntPtr image;
        Check(createBitmap(target,area.Size,argb,4*area.Width,ref format,out image));
        var r=new Box(area);
        try{drawBitmap(target,image,ref r,opacity,0,IntPtr.Zero);}
        finally{Marshal.Release(image);}
    }
    internal void Label(string value,IntPtr format,Rectangle area,Color color){
        var r=new Box(area);Set(color);
        if(format==Command){
            // XAML enables pair kerning (particularly visible in the Russian Уд).
            IntPtr layout;
            if(!commands.TryGetValue(value,out layout)){
                Own(Method<CreateLayout>(write,18)(write,value,value.Length,format,area.Width,area.Height,out layout),ref layout);
                Guid iid=new Guid("9064D822-80A7-465C-A986-DF65F78B8FEB");
                IntPtr advanced;
                if(Marshal.QueryInterface(layout,ref iid,out advanced)==0){
                    try{Check(Method<SetPairKerning>(advanced,67)(advanced,1,new Span{length=value.Length}));}
                    finally{Marshal.Release(advanced);}
                }
                commands.Add(value,layout);
            }
            Method<DrawLayout>(target,28)(target,new PointF(r.left,r.top),layout,brush,2);
            return;
        }
        text(target,value,value.Length,format,ref r,brush,2,0); // clip, natural measuring
    }
    public void Dispose(){
        for(int i=resources.Count-1;i>=0;i--)Marshal.Release(resources[i]);
        resources.Clear();
        if(previous!=IntPtr.Zero){SelectObject(dc,previous);previous=IntPtr.Zero;}
        if(dib!=IntPtr.Zero){DeleteObject(dib);dib=IntPtr.Zero;}
        if(dc!=IntPtr.Zero){DeleteDC(dc);dc=IntPtr.Zero;}
    }
}
