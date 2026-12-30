using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Reflection;
internal static class Check {
    static int checks;
    static void Expect(bool b,string what){
        if(!b)throw new Exception(what);
        checks++;Console.WriteLine("OK "+what);
    }
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        try{
            if(args.Length>0 && args[0]=="pipe"){
                var s=new MemoryStream();Console.OpenStandardInput().CopyTo(s);
                string backend;var sw=Stopwatch.StartNew();
                string result=Recognition.Run(s.ToArray(),CancellationToken.None,out backend);
                Console.Error.WriteLine("engine="+backend+" duration_ms="+sw.ElapsedMilliseconds);
                Console.Write(result);return 0;
            }
            Application.EnableVisualStyles();
            var initial=Thread.CurrentThread.CurrentUICulture;
            foreach(string tag in new[]{"ru-RU","ru-KZ","en-US","ja-JP","zh-CN","de-DE"}){
                Thread.CurrentThread.CurrentUICulture=new System.Globalization.CultureInfo(tag);
                Expect(Ui.Text("Диктовка","Dictation")==(tag.StartsWith("ru-")?"Диктовка":"Dictation"),"UI "+tag);
            }
            Thread.CurrentThread.CurrentUICulture=initial;
            Expect(Recognition.Clean(" 你好   Hello  Привет ")=="你好 Hello Привет","multilingual output");
            var root=Environment.CurrentDirectory;
            var directory=Path.Combine(root,"synthetic");
            if(args.Length>0 && args[0]=="reload"){
                var check=new History(directory);Expect(!check.Error && check.Items.Count==20 && check.Items.Last().Text=="Фраза 6","history reopened in a second process");return 0;
            }
            Directory.CreateDirectory(directory);
            // Exercise real shell links in disposable storage, never the Windows Startup folder.
            var links=Path.Combine(directory,"startup-test");
            var login=new Startup(links,Application.ExecutablePath);
            Expect(!login.Enabled && !Directory.Exists(links),"startup opt-in only");
            login.Set(true);
            Expect(login.Enabled && Directory.GetFiles(links).Length==1,"create and verify shortcut");
            var moved=new Startup(links,Path.Combine(directory,"Диктовка.exe"));
            File.Copy(Application.ExecutablePath,Path.Combine(directory,"Диктовка.exe"),true);
            Expect(!moved.Enabled,"different executable path");
            moved.Set(true);
            Expect(moved.Enabled && !login.Enabled,"update moved application");
            moved.Set(false);
            Expect(!moved.Enabled && Directory.GetFiles(links).Length==0,"remove own shortcut");
            string conflict=Path.Combine(links,"Diktovka.lnk");
            File.WriteAllText(conflict,"unrelated");
            bool refused=false;
            try{login.Set(true);}catch{refused=true;}
            Expect(refused && File.ReadAllText(conflict)=="unrelated","preserve foreign shortcut");
            Console.WriteLine("WinMM input devices "+Microphone.waveInGetNumDevs());
            if(args.Contains("device"))Expect(Microphone.SupportsInput(),"default input accepts 16kHz mono via format query");
            Expect(!Recognition.Audible(new byte[32000]),"silence discarded");
            byte[] wave=Recognition.Wave(new byte[80000]);
            Expect(wave.Length==80044 && BitConverter.ToInt32(wave,24)==16000,"16 kHz PCM");
            Expect(Destination.Shell("WorkerW") && Destination.Shell("Progman"),"desktop classes");
            Expect(new Destination().Deliver("test",CancellationToken.None)==Result.Copy,"no field routes to copy");
            var chord=Destination.PasteKeys();
            Expect(chord.Select(k=>(int)k.vk).SequenceEqual(new[]{17,86,86,17}) &&
                   chord.Select(k=>(int)k.flags).SequenceEqual(new[]{0,0,2,2}) && chord.All(k=>k.type==1) &&
                   System.Runtime.InteropServices.Marshal.SizeOf(chord[0])==40,"x64 paste is Ctrl+V only, no Enter");
            DeliveryTrace.DirectoryPath=directory;
            for(int i=0;i<42;i++)DeliveryTrace.Record("test="+i);
            var log=File.ReadAllLines(Path.Combine(directory,"delivery.log"));
            Expect(log.Length==40 && log[0].EndsWith("test=2") && log[39].EndsWith("test=41"),"delivery trace bounded");
            Expect(Destination.Editable(true,false,true,false,false,false,false) &&
                   !Destination.Editable(false,true,true,false,true,false,false) &&
                   !Destination.Editable(true,false,true,true,false,true,true),"app edit / read-only / password");
            using(var first=new Form())using(var second=new Form())using(var text=new TextBox())using(var other=new TextBox()){
                first.Controls.Add(text);second.Controls.Add(other);text.Text="АБ";other.Text="Paint";
                IntPtr main=first.Handle;IntPtr edit=text.Handle;IntPtr secondEdit=other.Handle;
                text.Select(1,0);
                var field=Destination.TestEdit(edit,main);
                text.Select(2,0);
                other.Select(0,4);
                var result=field.Deliver(" привет! ",CancellationToken.None);
                Expect(result==Result.Inserted && text.Text=="А привет! Б" && other.Text=="Paint","original edit and saved selection; second field unchanged");
                text.Enabled=false;
                Expect(field.Deliver("no",CancellationToken.None)==Result.Held && text.Text=="А привет! Б","disabled field held");
                text.Enabled=true;
                text.ReadOnly=true;
                Expect(field.Deliver("no",CancellationToken.None)==Result.Held,"read-only change held");
                text.ReadOnly=false;
                text.PasswordChar='*';
                Expect(Destination.TestEdit(edit,main).Blocked,"password edit is blocked");
                text.PasswordChar='\0';
                Expect(field.Deliver("no",new CancellationToken(true))==Result.Held,"cancel before paste");
                typeof(Destination).GetField("start",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(field,-1);
                Expect(field.Deliver("no",CancellationToken.None)==Result.Held,"unknown selection held");
                field=Destination.TestEdit(edit,main);
                text.Dispose();
                Expect(field.Deliver("no",CancellationToken.None)==Result.Held && other.Text=="Paint","closed target held, no fallback to another field");
            }
            var p=Widget.Clamp(new Point(-900,400),new Size(194,66),new Rectangle(-1920,0,1920,1080));
            Expect(p.X==-900 && p.Y==400,"left-hand display");
            var store=new History(directory);
            for(int i=1;i<=24;i++)store.Add("Фраза "+i);
            string test="Проверка длинной записи. "+new string('Ю',12000)+" до конца.";
            store.Add(test);store.Add("");
            Expect(!store.Error,"DPAPI save");
            var read=new History(directory);
            Expect(read.Items.Count==20 && read.Items[0].Text==test && read.Items[19].Text=="Фраза 6","kept latest 20, entire text");
            Expect(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory,"history.dat"))).Contains("Фраза"),"no cleartext");
            string copied="";
            using(var popup=new HistoryPopup(read,delegate(string s){copied=s;},new Rectangle(500,500,194,66),1f)){
                typeof(HistoryPopup).GetMethod("OnMouseDown",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(popup,new object[]{new MouseEventArgs(MouseButtons.Left,1,25,85,0)});
                typeof(HistoryPopup).GetMethod("OnMouseUp",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(popup,new object[]{new MouseEventArgs(MouseButtons.Left,1,25,85,0)});
                Expect(copied==test,"row copies 12000+ characters without selection");
            }

            // Render the actual controls with synthetic text, without capturing the desktop.
            foreach(string tag in new[]{"en-US","ru-RU"}){
                Thread.CurrentThread.CurrentUICulture=new System.Globalization.CultureInfo(tag);
                var examples=new History(Path.Combine(root,"demo"));
                foreach(string phrase in new[]{"Please send the updated notes before lunch.",
                    "明天上午十点见。","Завтра встречаемся у входа в парк.",
                    "The first draft is ready. Could you check the last paragraph?"})
                    examples.Items.Add(new Entry{Text=phrase});
                examples.Items[2].Pinned=true;
                using(var preview=new Bitmap(1152,864))
                using(Graphics g=Graphics.FromImage(preview)){
                    g.Clear(Color.FromArgb(229,234,242));
                    Stage[] ss={Stage.Ready,Stage.Listening,Stage.Busy,Stage.Done};
                    string[] labels={Ui.Text("Диктовка","Dictation"),"00:12",Ui.Text("Распознаю","Transcribing"),Ui.Text("Вставлено","Inserted")};
                    for(int i=0;i<ss.Length;i++)using(Bitmap b=Face.Draw(ss[i],labels[i],2,false,false,1,false))
                        g.DrawImageUnscaled(b,60,114+168*i);
                    using(var popup=new HistoryPopup(examples,delegate{},new Rectangle(500,500,194,66),2f))
                    using(var page=popup.RenderPage())g.DrawImageUnscaled(page,510,40);
                    preview.Save(Path.Combine(root,"demo-"+tag+".png"));
                }
            }
            Thread.CurrentThread.CurrentUICulture=initial;
            Console.WriteLine("Total "+checks);return 0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());return 2;}
    }
}
