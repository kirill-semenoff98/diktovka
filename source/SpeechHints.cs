using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Short-lived vocabulary, specific to one recording. The input labels are data:
// extract individual terms only, never pass instructions or full messages along.
internal sealed class SpeechHints {
    internal static readonly SpeechHints Empty=new SpeechHints(new string[0]);
    internal readonly string[] Terms;
    internal SpeechHints(string[] terms){Terms=terms;}
    internal byte[] Payload(){return Encoding.UTF8.GetBytes(String.Join("\n",Terms));}

    // A pronunciation cannot reliably be inferred from a made-up name. Normalize
    // spelling only when the alphanumeric sequence agrees exactly and is unique.
    static readonly Regex Units=new Regex(@"[\p{L}\p{Nd}]+",RegexOptions.CultureInvariant);
    static string Key(string value){return String.Concat(Units.Matches(value).Cast<Match>().Select(m=>m.Value)).ToLowerInvariant();}
    internal string RestoreSpelling(string transcript){
        if(Terms.Length==0 || String.IsNullOrEmpty(transcript))return transcript;
        var forms=new Dictionary<string,string>();
        foreach(var term in Terms){
            string key=Key(term);
            if(key.Length<3 || key.Length>32)continue;
            string prior;
            if(forms.TryGetValue(key,out prior) && prior!=term)forms[key]=null;
            else forms[key]=term;
        }
        var words=Units.Matches(transcript);
        var result=new StringBuilder();int last=0;
        for(int i=0;i<words.Count;i++){
            int start=words[i].Index,stop=start;
            if(start>0 && "@#/\\.".IndexOf(transcript[start-1])>=0)continue;
            string key="",replace=null;int final=i;
            for(int j=i;j<words.Count && j<i+8;j++){
                if(j>i){
                    string gap=transcript.Substring(stop,words[j].Index-stop);
                    if(gap.Length>3 || gap.Any(c=>" -_".IndexOf(c)<0))break;
                }
                stop=words[j].Index+words[j].Length;
                key+=words[j].Value.ToLowerInvariant();
                if(key.Length>32)break;
                string term;
                if(!forms.TryGetValue(key,out term) || term==null)continue;
                if(stop<transcript.Length && ("@#/+\\_".IndexOf(transcript[stop])>=0 ||
                    (transcript[stop]=='.' && stop+1<transcript.Length && Char.IsLetterOrDigit(transcript[stop+1]))))continue;
                bool compound=term.Skip(1).Any(c=>c>='A' && c<='Z');
                if(!compound && !term.Any(c=>"-._".IndexOf(c)>=0) && !term.Any(Char.IsDigit))continue;
                if(term.Any(c=>"#+'’@".IndexOf(c)>=0))continue;
                // Don't join ordinary words to invent an unrelated identifier.
                if(j!=i && !compound && !term.Any(c=>"-._".IndexOf(c)>=0) && !term.Any(Char.IsDigit) &&
                   !Enumerable.Range(i,j-i+1).All(k=>words[k].Length==1))continue;
                replace=term;final=j;
            }
            if(replace==null)continue;
            result.Append(transcript,last,start-last);result.Append(replace);
            last=words[final].Index+words[final].Length;i=final;
        }
        return result.Append(transcript,last,transcript.Length-last).ToString();
    }
}

internal sealed class Vocabulary {
    internal enum Kind { Text, Title, Heading, Person, Link }
    sealed class Term {
        internal string value;
        internal int weight,seen,last;
    }
    readonly Dictionary<string,Term> words=new Dictionary<string,Term>(StringComparer.OrdinalIgnoreCase);
    readonly bool chat;
    int order;
    internal Vocabulary(bool chat){this.chat=chat;}
    static readonly Regex PrivateLine=new Regex(
        @"(?:парол[ьяеи]|код (?:доступа|входа|подтверждения)|одноразов|секретн|ключ (?:доступа|api)|password|passcode|sign.in code|one.time|pin.code|private.key|api[ _-]?key|access[ _-]?token|bearer |authorization|cookie|secret|recovery phrase|seed phrase|cvv|cvc|[a-z]+://|www\.|\S+@\S+\.\S+|(?:\d[ -]?){6}|[a-z]:\\|sk-[a-z\d]{8})",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Word=new Regex(@"@?[\p{L}\p{Nd}_]+(?:[.'’_:\-][\p{L}\p{Nd}_]+)*(?:\+\+|#\d{0,4})?",RegexOptions.CultureInvariant);
    static readonly HashSet<string> Ignore=new HashSet<string>((
        "для или как это что его ещё еще когда где меня тебя тебе мне наш вашу если без про кто все всё так там где этом этот этой сейчас было будет чтобы очень просто можно уже есть " +
        "отправить ответить сообщение сообщения написать ответ копировать удалить добавить назад новая новый закрыть настройки поиск перейти открыть меню кнопка войти показать скрыть последние поделиться редактировать продолжить русский канал " +
        "and the are for from with your you this that about open search button copy close send click account settings home online offline idle away status message messages channel chat new more next menu previous navigation " +
        "google chrome edge firefox brave opera браузер вкладка вкладки панель друзья личные сети участников участники каналы онлайн доступен статус " +
        "свернуть развернуть восстановить переместить размер выход справка свернуто развернуто minimize maximize restore system settings back forward refresh page").Split(' '),StringComparer.OrdinalIgnoreCase);

    internal static bool Sensitive(string value){return !String.IsNullOrEmpty(value) && (value.Length>3072 || PrivateLine.IsMatch(value));}
    internal void Add(string label,Kind kind){
        if(String.IsNullOrWhiteSpace(label))return;
        if(label.Length>3072)label=label.Substring(0,3072);
        foreach(string line in label.Split('\r','\n')){
            if(Sensitive(line))continue;
            int k=0;
            foreach(Match match in Word.Matches(line)){
                if(++k>96)break;
                string s=match.Value.TrimStart('@');
                if(s.Length<2 || s.Length>36 || !s.Any(Char.IsLetter) || Ignore.Contains(s))continue;
                int digits=s.Count(Char.IsDigit);
                if(digits>5 || s.Length>18 && (digits>=2 || s.Count(Char.IsUpper)>4))continue;
                bool punct=s.Any(c=>".-+#_:".IndexOf(c)>=0);
                bool latin=s.Any(c=>c>='A' && c<='Z' || c>='a' && c<='z');
                bool caps=s.Skip(1).Any(Char.IsUpper);
                bool handle=match.Value[0]=='@' || kind==Kind.Person;
                if(s.Length==2 && !handle && !caps && !punct)continue;
                int score=kind==Kind.Title?65:kind==Kind.Heading?54:handle?52:kind==Kind.Link?14:0;
                if(chat && handle)score+=14;
                if(punct)score+=30;
                if(digits!=0)score+=17;
                if(caps)score+=21;
                if(latin)score+=8;
                if(Char.IsUpper(s[0]))score+=6;
                if(s.Length>=6)score+=5;
                Term t;
                if(!words.TryGetValue(s,out t)){
                    if(words.Count>=1800)continue;
                    words.Add(s,t=new Term());
                }
                if(t.value==null || score>t.weight){t.value=s;t.weight=score;}
                t.seen++;t.last=++order;
            }
        }
    }
    internal SpeechHints Build(){
        var ranked=words.Values.OrderByDescending(t=>t.weight+Math.Min(t.seen-1,5)*7).ThenByDescending(t=>t.last);
        var result=new List<string>();
        foreach(var t in ranked){
            if(result.Count>=36)break;
            if(t.weight<5 && t.seen==1)continue;
            result.Add(t.value);
        }
        return result.Count==0?SpeechHints.Empty:new SpeechHints(result.ToArray());
    }
}
