using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

// The widget follows shell surfaces (Win+V). Read only the current Windows user's colours.
internal sealed class Theme {
    internal readonly Color Background,Item,Hover,WidgetHover,Text,Secondary,Disabled,Accent,OnAccent,AccentText,AccentIcon;
    internal static Theme Current=Read();
    internal readonly bool Light,HighContrast,Transparency;

    static Color Gray(int value){return Color.FromArgb(value,value,value);}
    static double Channel(byte c){
        double v=c/255.0;
        return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);
    }
    static double Luminance(Color c){return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);}
    internal static double Contrast(Color a,Color b){
        double x=Luminance(a),y=Luminance(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    // Preserve the actual accent on fills. For small marks use the closest readable Windows shade.
    static Color Legible(Color accent,Color surface,Color foreground,byte[] shades,double minimum){
        if(Contrast(accent,surface)>=minimum)return accent;
        bool lighter=Luminance(surface)<Luminance(foreground);
        if(shades!=null && shades.Length>=28 && shades[12]==accent.R && shades[13]==accent.G && shades[14]==accent.B){
            for(int step=1;step<=3;step++){
                int i=12+(lighter?-4:4)*step;
                var shade=Color.FromArgb(shades[i],shades[i+1],shades[i+2]);
                if(Contrast(shade,surface)>=minimum)return shade;
            }
        }
        for(int i=1;i<=16;i++){
            int n=16-i;
            var shade=Color.FromArgb((accent.R*n+foreground.R*i)/16,(accent.G*n+foreground.G*i)/16,(accent.B*n+foreground.B*i)/16);
            if(Contrast(shade,surface)>=minimum)return shade;
        }
        return foreground;
    }
    internal Theme(bool light,Color accent,byte[] shades=null,bool highContrast=false,bool transparency=false){
        Light=light;HighContrast=highContrast;Transparency=transparency && !highContrast;
        Background=Gray(light?242:32);
        Item=Gray(light?255:51);
        Hover=Gray(light?224:68);
        Text=Gray(light?20:255);
        Secondary=Gray(light?76:203);
        Disabled=Gray(light?157:116);
        if(highContrast){
            Background=SystemColors.Window;Item=SystemColors.Control;Hover=SystemColors.Control;
            Text=Secondary=SystemColors.WindowText;Disabled=SystemColors.GrayText;
            accent=SystemColors.Highlight;
        }
        WidgetHover=highContrast?Background:Gray(light?232:43);
        Accent=accent;
        OnAccent=highContrast?SystemColors.HighlightText:
            Contrast(Color.White,accent)>=4.5?Color.White:Color.Black;
        AccentText=Legible(accent,Background,Text,shades,4.5);
        AccentIcon=Legible(accent,Hover,Text,shades,3.0);
    }
    internal static Color FromColorRef(int raw){
        return Color.FromArgb(raw&255,(raw>>8)&255,(raw>>16)&255);
    }
    internal static Theme Read(){
        try{
            const string user=@"Software\Microsoft\Windows\CurrentVersion\";
            bool light=SystemColors.Window.GetBrightness()>.5f,transparency=false;
            using(var key=Registry.CurrentUser.OpenSubKey(user+@"Themes\Personalize")){
                if(key!=null)light=Convert.ToInt32(key.GetValue("SystemUsesLightTheme",key.GetValue("AppsUseLightTheme",light?1:0)))!=0;
                if(key!=null)transparency=Convert.ToInt32(key.GetValue("EnableTransparency",0))!=0;
            }
            object raw=null;byte[] shades=null;
            using(var key=Registry.CurrentUser.OpenSubKey(user+@"Explorer\Accent")){
                if(key!=null){raw=key.GetValue("AccentColorMenu");shades=key.GetValue("AccentPalette") as byte[];}
            }
            if(!(raw is int))using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM")){
                if(key!=null)raw=key.GetValue("AccentColor");
            }
            return new Theme(light,raw is int?FromColorRef((int)raw):SystemColors.Highlight,shades,SystemInformation.HighContrast,transparency);
        }catch{
            return Current??new Theme(SystemColors.Window.GetBrightness()>.5f,SystemColors.Highlight);
        }
    }
    internal static bool Apply(Theme next){
        if(Current.Transparency==next.Transparency && Current.HighContrast==next.HighContrast &&
           Current.Background==next.Background && Current.Item==next.Item && Current.Text==next.Text &&
           Current.Accent==next.Accent && Current.AccentText==next.AccentText && Current.AccentIcon==next.AccentIcon)return false;
        Current=next;return true;
    }
}

// Windows 10 system icon outlines. Position the visible contour, not the font advance.
internal static class Symbols {
    internal const string Microphone="\uE720",Down="\uE972",Up="\uE971",Back="\uE973",Next="\uE974";
    internal const string Close="\uE711",Copy="\uE8C8",Done="\uE8FB",Stop="\uE71A",Warning="\uE7BA";
    static readonly FontFamily family=new FontFamily("Segoe MDL2 Assets");
    internal static void Draw(Graphics g,string icon,float x,float y,float size,Color color){
        using(var path=new GraphicsPath())
        using(var fmt=StringFormat.GenericTypographic)
        using(var offset=new Matrix())
        using(var brush=new SolidBrush(color)){
            path.AddString(icon,family,0,size,PointF.Empty,fmt);
            var bounds=path.GetBounds();
            offset.Translate(x-bounds.X-bounds.Width/2f,y-bounds.Y-bounds.Height/2f);
            path.Transform(offset);
            var old=g.PixelOffsetMode;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            try{g.FillPath(brush,path);}finally{g.PixelOffsetMode=old;}
        }
    }
}

internal sealed class MenuPaint:ToolStripProfessionalRenderer {
    internal MenuPaint(){RoundedEdges=false;}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
        e.Graphics.Clear(Theme.Current.Background);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){}
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
        if(!e.Item.Selected || !e.Item.Enabled)return;
        var t=Theme.Current;
        using(var fill=new SolidBrush(t.Hover))e.Graphics.FillRectangle(fill,0,0,e.Item.Width,e.Item.Height);
        using(var bar=new SolidBrush(t.Accent))e.Graphics.FillRectangle(bar,0,0,3,e.Item.Height);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
        TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,
            e.Item.Enabled?Theme.Current.Text:Theme.Current.Disabled,e.TextFormat|TextFormatFlags.NoPrefix);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
        int y=e.Item.Height/2;
        using(var p=new Pen(Theme.Current.Hover))e.Graphics.DrawLine(p,8,y,e.Item.Width-9,y);
    }
}
