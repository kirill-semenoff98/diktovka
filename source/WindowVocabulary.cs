using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Rect=System.Windows.Rect;

// One read, only after the microphone is started. No polling, OCR, browser profile,
// network or clipboard access. A slow accessibility provider cannot stall dictation.
internal sealed class WindowVocabulary {
    static int busy;
    volatile bool cancelled;
    volatile SpeechHints quick=SpeechHints.Empty;
    readonly Stopwatch age=Stopwatch.StartNew();
    Task<SpeechHints> job;
    bool InTime(){return !cancelled && age.ElapsedMilliseconds<15000;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetWindowText(IntPtr handle,StringBuilder buffer,int length);
    static string Caption(IntPtr handle){
        var buffer=new StringBuilder(1024);
        return GetWindowText(handle,buffer,buffer.Capacity)>0?buffer.ToString():"";
    }
    static bool Exclude(string title){return PrivateWindow.IsMatch(title) || Vocabulary.Sensitive(title);}
    internal static SpeechHints TitleHints(string title){
        if(String.IsNullOrWhiteSpace(title) || Exclude(title))return SpeechHints.Empty;
        var v=new Vocabulary(Chat.IsMatch(title));
        v.Add(title,Vocabulary.Kind.Title);
        return v.Build();
    }
    internal static WindowVocabulary Start(Task<Destination> target){
        var request=new WindowVocabulary();
        request.job=Task.Run(delegate{
            bool owns=false;
            try{
                if(!target.Wait(4000) || !request.InTime())return SpeechHints.Empty;
                var d=target.Result;
                if(!d.ContextReady)return SpeechHints.Empty;
                var title=Caption(d.ContextWindow);
                if(Exclude(title))return SpeechHints.Empty;
                Func<bool> valid=()=>request.InTime() && d.ContextReady && Caption(d.ContextWindow)==title;
                if(!valid())return SpeechHints.Empty;
                request.quick=TitleHints(title);
                // A stuck provider cannot block title hints for later recordings.
                owns=Interlocked.CompareExchange(ref busy,1,0)==0;
                if(!owns)return request.quick;
                var focus=AutomationElement.FocusedElement;
                if(!valid() || !d.ContextMatches(focus))return SpeechHints.Empty;
                var root=AutomationElement.FromHandle(d.ContextWindow);
                var result=Extract(root,focus,d.ContextWeb,valid);
                return valid() && d.ContextMatches(AutomationElement.FocusedElement) && valid()?result:SpeechHints.Empty;
            }catch{return request.quick;}
            finally{if(owns)Interlocked.Exchange(ref busy,0);}
        });
        return request;
    }
    internal void Cancel(){cancelled=true;}
    internal SpeechHints Finish(){
        try{
            if(cancelled)return SpeechHints.Empty;
            if(job.Wait(100))return job.Result;
        }catch{}
        finally{Cancel();}
        return quick;
    }

    static readonly Regex PrivateWindow=new Regex(
        @"(?:incognito|инкогнито|inprivate|private browsing|приватн\w* окн|1password|bitwarden|keepass|lastpass|windows security|безопасность windows|менеджер паролей)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Chat=new Regex(@"(?:\bdiscord\b|\bdiscordptb\b|\bdiscordcanary\b|\btelegram\b|\bslack\b)",RegexOptions.IgnoreCase);
    static readonly Regex Author=new Regex(@"(?:username|user-name|displayname|display-name|member|recipient|author|avatar|participant|contact|mention|sender|nickname)",RegexOptions.IgnoreCase);
    static readonly Regex Heading=new Regex(@"(?:heading|header|title|headline|^h[1-6]$)",RegexOptions.IgnoreCase);
    static readonly ControlType[] labels={ControlType.Text,ControlType.Hyperlink,ControlType.ListItem,ControlType.TreeItem,
        ControlType.HeaderItem,ControlType.Button,ControlType.DataItem,ControlType.Image};
    static readonly Condition visible=new AndCondition(
        new PropertyCondition(AutomationElement.IsOffscreenProperty,false),
        new PropertyCondition(AutomationElement.IsPasswordProperty,false),
        new OrCondition(labels.Select(t=>(Condition)new PropertyCondition(AutomationElement.ControlTypeProperty,t)).ToArray()));
    static bool Overlap(Rect a,Rect b){
        return !a.IsEmpty && !b.IsEmpty && a.Width>0 && a.Height>0 && a.IntersectsWith(b);
    }
    static bool InWindow(AutomationElement root,AutomationElement focus,Func<bool> valid,out AutomationElement document){
        // Use the focused document, never a sibling browser tab. Prefer the outer
        // document if the composer itself is a nested editable document.
        document=null;
        var e=focus;
        var cache=new CacheRequest{TreeScope=TreeScope.Element};
        cache.Add(AutomationElement.IsPasswordProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        for(int level=0;e!=null && level<70;level++){
            if(!valid())return false;
            var info=level==0?e.Current:e.Cached;
            if(info.IsPassword)return false;
            if(Automation.Compare(e,root))return true;
            if(info.ControlType==ControlType.Document)document=e;
            e=TreeWalker.RawViewWalker.GetParent(e,cache);
        }
        return false;
    }
    internal static SpeechHints Extract(AutomationElement root,AutomationElement focus,bool browser,Func<bool> valid){
        if(root==null || focus==null || !valid())return SpeechHints.Empty;
        AutomationElement doc;
        if(!InWindow(root,focus,valid,out doc) || !valid())return SpeechHints.Empty;
        string title=root.Current.Name??"";
        if(Exclude(title) || !valid())return SpeechHints.Empty;
        string page=doc==null?"":doc.Current.Name??"";
        if(Exclude(page) || !valid())return SpeechHints.Empty;
        bool chat=Chat.IsMatch(title) || Chat.IsMatch(page);
        var terms=new Vocabulary(chat);
        terms.Add(page,Vocabulary.Kind.Title);
        terms.Add(title,Vocabulary.Kind.Title);
        if(browser && doc==null)return terms.Build();
        var scope=doc??root;
        var viewport=Rect.Intersect(scope.Current.BoundingRectangle,root.Current.BoundingRectangle);
        if(viewport.IsEmpty || !valid())return terms.Build();
        var field=focus.Current.ControlType==ControlType.Edit?focus.Current.BoundingRectangle:Rect.Empty;
        var cache=new CacheRequest{AutomationElementMode=AutomationElementMode.None,TreeScope=TreeScope.Element};
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        try{
            AutomationElementCollection nodes;
            if(!valid())return SpeechHints.Empty;
            using(cache.Activate())nodes=scope.FindAll(TreeScope.Descendants,visible);
            // Give the end of the current thread a chance even with long message lists.
            for(int n=0;n<Math.Min(420,nodes.Count);n++){
                if(n%12==0 && !valid())return SpeechHints.Empty;
                int index=n%2==0?nodes.Count-1-n/2:n/2;
                var element=nodes[index].Cached;
                Rect box=element.BoundingRectangle;
                if(!Overlap(box,viewport) || !field.IsEmpty && field.Contains(box))continue;
                string label=element.Name;
                if(String.IsNullOrWhiteSpace(label))continue;
                var type=element.ControlType;
                string role=element.ClassName+" "+element.AutomationId;
                bool person=Author.IsMatch(role) || chat && label.Length<=48 &&
                    (type==ControlType.ListItem || type==ControlType.TreeItem || type==ControlType.Button || type==ControlType.Hyperlink);
                if(type==ControlType.Image && !person)continue;
                if(type==ControlType.Button && !person && !Heading.IsMatch(role))continue;
                var kind=person && label.Length<=96?Vocabulary.Kind.Person:
                    type==ControlType.HeaderItem || Heading.IsMatch(role)?Vocabulary.Kind.Heading:
                    type==ControlType.Hyperlink?Vocabulary.Kind.Link:Vocabulary.Kind.Text;
                terms.Add(label,kind);
            }
        }catch(ElementNotAvailableException){return SpeechHints.Empty;}
        catch(InvalidOperationException){} // the active page title can still be useful
        if(!valid() || root.Current.Name!=title || (doc!=null && doc.Current.Name!=page))return SpeechHints.Empty;
        return terms.Build();
    }
}
