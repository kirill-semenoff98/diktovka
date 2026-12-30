using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Linq;
using System.Text;

class HistoryCheck {
    static readonly Rectangle anchor=new Rectangle(350,550,194,66);
    static string path;
    static History Reload(){var h=new History(path);Check(!h.Error,"reading");return h;}
    static void Check(bool success,string detail){if(!success)throw new Exception(detail);}
    static void Click(HistoryPopup p,int x,int y){
        foreach(var name in new[]{"OnMouseDown","OnMouseUp"}){
            typeof(HistoryPopup).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(p,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,0)});
        }
    }
    static void Legacy(){
        byte[] plain;
        using(var b=new MemoryStream()){
            using(var w=new BinaryWriter(b)){
                w.Write(0x31444b48);w.Write(20);
                for(int i=0;i<20;i++){
                    w.Write(new DateTime(2026,12,29,17,29,0).AddMinutes(-i).ToBinary());
                    w.Write(i==0?"Проверить время встречи и отправить приглашение.":i==1?"Новая диктовка.":i==2?"Купить продукты по дороге домой.":"Запись "+i);
                }
            }
            plain=b.ToArray();
        }
        File.WriteAllBytes(Path.Combine(path,"history.dat"),ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
    }
    static void Menu(){
        Legacy();
        var h=Reload();
        Check(h.Items.Count==20 && !h.Items.Any(e=>e.Pinned),"old format");
        using(var page=new Bitmap(634,426))
        using(var g=Graphics.FromImage(page))
        using(var p=new HistoryPopup(h,delegate{throw new Exception("unexpected copy");},anchor,1f)){
            g.Clear(Color.FromArgb(16,16,16));
            Click(p,258,136);
            using(var b=p.RenderPage())g.DrawImageUnscaled(b,16,17);
            Click(p,200,207);
            Check(h.Items[1].Pinned && Reload().Items[1].Pinned && h.Items[1].Text=="Новая диктовка.","pin");
            Click(p,258,136);
            using(var b=p.RenderPage())g.DrawImageUnscaled(b,324,17);
            page.Save("Меню.png");
            Click(p,200,207);Check(!Reload().Items[1].Pinned,"unpin");
            Click(p,258,212);Click(p,258,212);
            Check(h.Items.Count==20 && Reload().Items.Count==20,"double-click dots must not clear");
            Click(p,258,136);Click(p,200,207);
            Click(p,258,60);Click(p,200,98);
            Check(h.Items.Count==19 && Reload().Items[0].Pinned && h.Items[0].Text=="Новая диктовка.","delete first");
            Click(p,258,288);Click(p,200,252);
            Check(h.Items.Count==1 && Reload().Items.Single().Pinned,"clear but keep pinned");
            Click(p,258,60);Click(p,200,174);
            Check(h.Items.Count==1 && Reload().Items.Single().Pinned,"clear inactive");
            Click(p,258,60);Click(p,200,98);
            Check(h.Items.Count==0 && Reload().Items.Count==0,"delete last pinned");
            using(var b=p.RenderPage())b.Save("Пустая история.png");
        }
        Console.WriteLine("OK legacy DPAPI, actual menu clicks, pin/unpin, delete, clear, disabled clear, durable empty history");
    }
    static void Rollover(){
        Legacy();var h=Reload();h.TogglePin(h.Items[19]);
        for(int i=0;i<35;i++)h.Add("Фраза "+i);
        h=Reload();
        Check(h.Items.Count==21 && h.Items[0].Text=="Фраза 34" && h.Items.Last().Text=="Запись 19","rollover");
        foreach(var item in h.Items.ToArray())if(!item.Pinned)Check(h.TogglePin(item),"pin all");
        for(int i=0;i<24;i++){h.Add("Закрепить "+i);Check(h.TogglePin(h.Items[0]),"extra pins");}
        for(int i=0;i<30;i++)h.Add("Обычная "+i);
        h=Reload();
        Check(h.Items.Count==65 && h.Items[0].Text=="Обычная 29" && h.Items.Count(e=>e.Pinned)==45,"pins separate");
        Check(h.TogglePin(h.Items.Last()),"unpin");
        h=Reload();
        Check(h.Items.Count==64 && h.Items.Count(e=>e.Pinned)==44 && !h.Items.Last().Pinned &&
              !h.Items.Any(e=>e.Text=="Обычная 10"),"oldest unpinned is kept");
        Check(h.TogglePin(h.Items.Last()),"pin again");
        h.ClearUnpinned();h=Reload();
        Check(h.Items.Count==45 && h.Items.All(e=>e.Pinned),"pins after clear");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(path,"history.dat"))).Contains("Фраза"),"plaintext");
        Check(!h.Delete(new Entry{Text=h.Items[0].Text}),"identity");
        var first=h.Items[0];
        using(var locked=new FileStream(Path.Combine(path,"history.dat"),FileMode.Open,FileAccess.Read,FileShare.None)){
            Check(!h.Delete(first) && !h.TogglePin(first) && h.Items[0]==first && first.Pinned,"write failure rollback");
        }
        Check(Reload().Items.Count==45 && Reload().Items[0].Pinned && Reload().Items[0].Text==first.Text,"survived failure");
        Console.WriteLine("OK 45 pins plus 20 ordinary, unpin at limit, clear, identity, disk failure rollback");
    }
    static void Boot(){
        var boot=History.CurrentBoot();
        Check(boot!=Guid.Empty && History.CurrentBoot()==boot,"system boot marker");
        string directory=Path.Combine(path,Guid.NewGuid().ToString("N"));
        var a=Guid.NewGuid();var b=Guid.NewGuid();
        var h=new History(directory,a);
        h.Add("keep");Check(h.TogglePin(h.Items[0]),"pin first");
        h.Add("temporary");
        h=new History(directory,a);Check(h.Items.Count==2,"ordinary restart");
        h=new History(directory,Guid.Empty);Check(h.Items.Count==2,"unknown boot not destructive");
        h=new History(directory,b);Check(!h.Error && h.Items.Count==1 && h.Items[0].Text=="keep" && h.Items[0].Pinned,"new boot");
        h.Add("new session");h=new History(directory,b);Check(h.Items.Count==2,"no repeated clearing");
        h.OnSystemExit();h=new History(directory,b);Check(h.Items.Single().Text=="keep","system exit");
        Check(h.TogglePin(h.Items[0]),"remove pin");
        h=new History(directory,a);Check(h.Items.Count==0 && !h.Error,"now unpinned expires");
        Console.WriteLine("OK stable Windows boot ID, synthetic boot change, app restart, confirmed exit, pinned retention");
    }
    static void Scrolled(){
        Legacy();var h=Reload();
        using(var p=new HistoryPopup(h,delegate{throw new Exception("unexpected copy");},anchor,1f)){
            typeof(HistoryPopup).GetMethod("OnMouseWheel",BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(p,new object[]{new MouseEventArgs(MouseButtons.None,0,45,250,-12000)});
            Click(p,258,330);
            using(var b=p.RenderPage())b.Save("Нижняя плитка.png");
            Click(p,200,246);
            Check(h.Items[19].Pinned && Reload().Items[19].Pinned,"last pin");
            Click(p,258,330);Click(p,200,289);
            Check(h.Items.Count==1 && h.Items[0].Text=="Запись 19","scrolled clear");
            Click(p,258,60);Click(p,200,132);Check(!h.Items[0].Pinned,"unpin remaining");
            Click(p,258,60);Click(p,200,174);Check(Reload().Items.Count==0,"clear last");
        }
        Console.WriteLine("OK bottom flyout and clamping after clear");
    }
    static void Placement(){
        var h=new History(Path.Combine(path,"empty"));
        for(int i=0;i<20;i++)h.Items.Add(new Entry{Text="Пример "+i});
        var f=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(HistoryPopup);
        int samples=0;
        foreach(float scale in new[]{1f,1.125f,1.25f,1.5f,1.75f,2f,2.25f,2.5f,3f}){
            using(var p=new HistoryPopup(h,delegate{},anchor,scale)){
                var view=(Rectangle)type.GetField("view",f).GetValue(p);
                var offset=type.GetField("offset",f);
                var fly=type.GetMethod("Flyout",f);
                var button=type.GetMethod("Button",f);
                type.GetField("menu",f).SetValue(p,6);
                int limit=(int)type.GetField("maximum",f).GetValue(p);
                for(int n=0;n<=limit;n++){
                    offset.SetValue(p,n);
                    Rectangle b=(Rectangle)button.Invoke(p,new object[]{6});
                    if(!((Rectangle)type.GetMethod("Tile",f).Invoke(p,new object[]{6})).IntersectsWith(view))continue;
                    Rectangle menu=(Rectangle)fly.Invoke(p,null);
                    Check(view.Contains(menu) && !b.IntersectsWith(menu),"unsafe flyout placement");
                    samples++;
                }
            }
        }
        Console.WriteLine("OK "+samples+" menu positions inside panel, never over trigger");
    }
    [STAThread] static int Main(){
        try{
            Native.SetProcessDpiAwarenessContext((IntPtr)(-4));Application.EnableVisualStyles();
            path=Path.Combine(Environment.CurrentDirectory,"synthetic-edits");
            Directory.CreateDirectory(path);
            Placement();Menu();Rollover();Boot();Scrolled();return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
