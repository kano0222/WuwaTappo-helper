using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tappo {
    internal static class UiText {
        internal static string Language="zh-Hans";
        static readonly Lazy<Dictionary<string,string>> English=new Lazy<Dictionary<string,string>>(()=>
            Resources.Text("English.tsv").Split('\n').Select(line=>line.TrimEnd('\r')).Where(line=>line.Length>0&&line[0]!='#')
                .Select(line=>line.Split(new[]{'\t'},2)).ToDictionary(pair=>pair[0].Replace("\\n","\n"),pair=>pair[1]=="\"\""?"":pair[1].Replace("\\n","\n")));
        const string TextProperty=@"(?:Text|Content|Title|ToolTip|Header|AutomationProperties\.Name)";
        const string TextValue=@"(?<quote>[""'])(?<value>[^""'<>]*)\k<quote>";
        static readonly Regex Attributes=new Regex(@"(?<start>\b"+TextProperty+"=)"+TextValue);
        static readonly Regex Setters=new Regex(@"(?<start><Setter\b[^<>]*?\bProperty=[""']"+TextProperty+@"[""'][^<>]*?\bValue=)"+TextValue);
        static readonly Regex Placeholder=new Regex(@"\{([0-9]+)\}");
        static readonly Lazy<KeyValuePair<Regex,string>[]> Templates=new Lazy<KeyValuePair<Regex,string>[]>(()=>
            English.Value.Where(pair=>Placeholder.IsMatch(pair.Key)).OrderByDescending(pair=>pair.Key.Length)
                .Select(pair=>new KeyValuePair<Regex,string>(new Regex("^"+new Regex(@"\\\{([0-9]+)\}").Replace(Regex.Escape(pair.Key),
                    match=>"(?<p"+match.Groups[1].Value+">.+?)")+"$",RegexOptions.Singleline),pair.Value)).ToArray());

        internal static string DefaultPetName(string name) {
            return name=="桌宠 1"||name=="桌宠 2"?Get(name):name;
        }
        internal static string Get(string text) {return Translate(text,Language);}
        internal static string Translate(string text,string language) {
            string translated;
            return language=="en"&&text!=null&&English.Value.TryGetValue(text,out translated)?translated:text;
        }
        internal static string Format(string text,params object[] values) {return string.Format(Get(text),values);}
        internal static string Display(string text) {return Display(text,0);}
        static string Display(string text,int depth) {
            if(Language!="en"||string.IsNullOrEmpty(text)||depth>=4)return text;
            string translated;
            if(English.Value.TryGetValue(text,out translated))return translated;
            foreach(var template in Templates.Value) {
                var match=template.Key.Match(text);
                if(match.Success)return Placeholder.Replace(template.Value,item=>Display(match.Groups["p"+item.Groups[1].Value].Value,depth+1));
            }
            return text;
        }
        internal static string Xaml(string source,Func<string,string> key) {
            MatchEvaluator reference=match=>{
                var value=match.Groups["value"].Value;
                if(!English.Value.ContainsKey(value))return match.Value;
                var quote=match.Groups["quote"].Value;
                return match.Groups["start"].Value+quote+"{DynamicResource "+key(value)+"}"+quote;
            };
            return Setters.Replace(Attributes.Replace(source,reference),reference);
        }
    }
}
