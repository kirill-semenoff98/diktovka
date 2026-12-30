using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Automation;
using System.Drawing;
using System.Reflection;
using System.Collections.Generic;

internal static class ContextCheck {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    static void VocabularyCases(){
        Check(WindowVocabulary.TitleHints("Водопады Исландии — Google Chrome").Terms.Contains("Водопады"),"quick title");
        foreach(var label in new[]{"Private browsing", "Инкогнито", "Пароль TestSecret", "Bitwarden", "InPrivate", "https://example.test"})
            Check(WindowVocabulary.TitleHints(label).Terms.Length==0,"private title");
        var v=new Vocabulary(false);
        v.Add("Водопады Исландии — Google Chrome",Vocabulary.Kind.Title);
        v.Add("Скоугафосс и Деттифосс. Водопады бывают каскадные.",Vocabulary.Kind.Text);
        v.Add("https://example.test/HiddenPath email@example.org",Vocabulary.Kind.Text);
        v.Add("Пароль SecretData",Vocabulary.Kind.Text);
        v.Add("Код подтверждения 981273",Vocabulary.Kind.Text);
        v.Add("API_KEY=NeverAccept",Vocabulary.Kind.Text);
        var a=v.Build();
        Check(a.Terms.Contains("Водопады") && a.Terms.Contains("Деттифосс") && a.Terms.Contains("Исландии"),"topic");
        Check(!a.Terms.Intersect(new[]{"SecretData","HiddenPath","NeverAccept","Chrome","example"}).Any(),"secrets");
        v=new Vocabulary(true);
        foreach(string value in new[]{"Nova-47","Zero_Arc","Mira.X","FJ-8","Sea_Cat","Sky.Net","Шторм42"})
            v.Add(value,Vocabulary.Kind.Person);
        v.Add("DirectWrite C++ C# ggml-cuda WhisperKit #проект",Vocabulary.Kind.Heading);
        var h=v.Build();
        Check(h.Terms.Contains("Nova-47") && h.Terms.Contains("C++") && h.Terms.Contains("C#") && h.Terms.Contains("DirectWrite"),"terms");
        Check(h.RestoreSpelling("Привет, nova47, Zero Arc! Directwrite. skyNet.")=="Привет, Nova-47, Zero_Arc! DirectWrite. Sky.Net.","canonical spelling");
        Check(h.RestoreSpelling("привет, проект. @nova47 test@nova47.net")=="привет, проект. @nova47 test@nova47.net","email");
        Check(new SpeechHints(new[]{"Sp-7","Sp_7"}).RestoreSpelling("sp7")=="sp7","ambiguous");
        Check(!h.Terms.Contains("Исландии"),"no context bleed");
        for(int i=0;i<800;i++)v.Add("Word"+i,Vocabulary.Kind.Text);
        Check(v.Build().Terms.Length<=36,"bound");
        var target=new TaskCompletionSource<Destination>();
        var request=WindowVocabulary.Start(target.Task);
        var sw=Stopwatch.StartNew();
        Check(request.Finish().Terms.Length==0 && sw.ElapsedMilliseconds<400,"slow provider");
        target.SetResult(new Destination());
        Console.WriteLine("OK browser topics, user names, technical terms, filters, exact spelling, ambiguity, bound, timeout "+sw.ElapsedMilliseconds+" ms");
    }
    static void Fixture(){
        Application.EnableVisualStyles();
        using(var form=new Form{Text="Ледниковые водопады — Discord",Size=new Size(770,490),StartPosition=FormStartPosition.Manual,Location=new Point(20,30)})
        using(var editor=new TextBox{Text="PrivateDraft",Width=500,Location=new Point(30,300)})
        using(var secure=new TextBox{UseSystemPasswordChar=true,Text="SkipMe",Width=500,Location=new Point(30,350)}){
            form.Controls.Add(new Label{Text="Деттифосс, Скоугафосс, OpenGL, DirectWrite и PixelForge",AutoSize=true,Location=new Point(30,30)});
            form.Controls.Add(new Button{Text="Nova-47",Width=160,Height=35,Location=new Point(30,110)});
            form.Controls.Add(new Label{Text="GhostContact",Visible=false,AutoSize=true,Location=new Point(30,160)});
            form.Controls.Add(new Label{Text="Пароль TestSecret",AutoSize=true,Location=new Point(30,200)});
            form.Controls.Add(new Label{Text="OutsideScroll",AutoSize=true,Location=new Point(30,800)});
            var tab=new Panel{AccessibleRole=AccessibleRole.Document,AccessibleName="Путешествие в Исландию",Bounds=new Rectangle(350,70,380,195)};
            var compose=new TextBox{Text="UnsavedDraft",Bounds=new Rectangle(10,110,310,30)};
            tab.Controls.Add(new Label{Text="Водопад Гюдльфосс",AutoSize=true,Location=new Point(10,20)});
            tab.Controls.Add(compose);
            form.Controls.Add(tab);
            form.Controls.Add(editor);form.Controls.Add(secure);
            form.Show();Application.DoEvents();
            var main=form.Handle;var edit=editor.Handle;var blocked=secure.Handle;var web=compose.Handle;var doc=tab.Handle;
            var task=Task.Run(delegate{
                var elapsed=Stopwatch.StartNew();
                var root=AutomationElement.FromHandle(main);
                Console.WriteLine("root "+elapsed.ElapsedMilliseconds);
                var focus=AutomationElement.FromHandle(edit);
                Console.WriteLine("focus "+elapsed.ElapsedMilliseconds);
                var result=WindowVocabulary.Extract(root,focus,false,()=>true);
                Console.WriteLine("first read ms="+elapsed.ElapsedMilliseconds);
                Console.WriteLine("private fixture: "+String.Join(", ",result.Terms));
                foreach(var good in new[]{"Водопады","Деттифосс","DirectWrite","Nova-47"})
                    Check(result.Terms.Contains(good,StringComparer.OrdinalIgnoreCase),"missing "+good);
                foreach(var bad in new[]{"PrivateDraft","TestSecret","GhostContact","SkipMe","OutsideScroll","Свернуть","Развернуть"})
                    Check(!result.Terms.Contains(bad),"exposed "+bad);
                Check(WindowVocabulary.Extract(root,AutomationElement.FromHandle(blocked),false,()=>true).Terms.Length==0,"password");
                Check(WindowVocabulary.Extract(root,focus,false,()=>false).Terms.Length==0,"focus lost");
                var type=AutomationElement.FromHandle(doc).Current.ControlType;
                Console.WriteLine("exposed document type="+type.ProgrammaticName);
                var terms=WindowVocabulary.Extract(root,AutomationElement.FromHandle(web),true,()=>true).Terms;
                Console.WriteLine("active document terms: "+String.Join(", ",terms));
                Check(terms.Contains("Гюдльфосс") && !terms.Contains("Nova-47") && !terms.Contains("UnsavedDraft"),"document isolation");
                Console.WriteLine("OK private UIA names, title, labels, hidden/off-screen, draft and password exclusion, cancelled capture");

            });
            var sw=Stopwatch.StartNew();
            while(!task.IsCompleted && sw.ElapsedMilliseconds<55000){Application.DoEvents();Thread.Sleep(1);}
            Check(task.IsCompleted,"timeout");task.GetAwaiter().GetResult();
        }
    }
    static int Main(string[] args){
        try{
            if(args.Length==0){VocabularyCases();return 0;}
            ClipboardCheck.Isolate();
            Exception fault=null;
            var t=new Thread(new ThreadStart(delegate{try{Fixture();}catch(Exception ex){fault=ex;}}));
            t.IsBackground=true;t.SetApartmentState(ApartmentState.STA);t.Start();
            if(!t.Join(60000))throw new Exception("station timeout");
            if(fault!=null)throw fault;
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
