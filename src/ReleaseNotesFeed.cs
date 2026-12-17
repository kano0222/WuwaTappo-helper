using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class ReleaseNotesFeed {
        internal const string Url="https://raw.githubusercontent.com/kano0222/WuwaTappo-helper/main/CHANGELOG.md";
        const int ReuseMilliseconds=2000;
        static readonly Regex Section=new Regex(@"^## \[(\d+\.\d+\.\d+(?:-beta\.[1-9]\d*)?)\] - (\d{4}-\d{2}-\d{2})[^\S\n]*\n(.*?)(?=^## |\z)",
            RegexOptions.Multiline|RegexOptions.Singleline);
        static readonly Regex ReleaseOnly=new Regex(@"<!--\s*release-only\s*-->.*?<!--\s*/release-only\s*-->",RegexOptions.Singleline);
        static readonly Regex ReleaseOnlyMarker=new Regex(@"<!--\s*/?release-only\b");
        static readonly Regex English=new Regex(@"<!--\s*en\s+(.*?)-->",RegexOptions.Singleline);
        static readonly Regex Comment=new Regex(@"<!--.*?-->",RegexOptions.Singleline);
        static readonly Lazy<ReleaseNote[]> embedded=new Lazy<ReleaseNote[]>(()=>Parse(Resources.Text("CHANGELOG.md")).Values.ToArray());

        readonly RuntimeStore install;
        readonly object sync=new object();
        Task<Dictionary<string,ReleaseNote>> request;
        long started;

        internal ReleaseNotesFeed(RuntimeStore install) {this.install=install;}
        internal static ReleaseNote[] Embedded {get{return embedded.Value;}}

        static string CacheFile(string version) {return "release-notes-cache-"+version+".json";}
        ReleaseNote ReadCache(string version) {
            try {
                var cached=install.Read<ReleaseNote>(CacheFile(version));
                if(cached!=null&&cached.version==version&&!string.IsNullOrWhiteSpace(cached.body))return cached;
            } catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
            return null;
        }
        internal ReleaseNote WithCache(ReleaseNote fallback) {
            var cached=ReleaseNotes.Valid(fallback.version)?ReadCache(fallback.version):null;
            if(cached==null)return fallback;
            if(string.IsNullOrEmpty(cached.date))cached.date=fallback.date;
            return cached;
        }

        internal Task<Dictionary<string,ReleaseNote>> Refresh(string version,Func<CancellationToken,Task<string>> fetch,long now,CancellationToken token) {
            if(fetch==null||!ReleaseNotes.Valid(version)||token.IsCancellationRequested)
                return Task.FromResult<Dictionary<string,ReleaseNote>>(null);
            lock(sync) {
                if(request!=null&&(!request.IsCompleted||now>=started&&now-started<ReuseMilliseconds))return request;
                started=now;
                return request=FetchAndCache(version,fetch,token);
            }
        }

        async Task<Dictionary<string,ReleaseNote>> FetchAndCache(string version,Func<CancellationToken,Task<string>> fetch,CancellationToken token) {
            Dictionary<string,ReleaseNote> notes;
            try {notes=Parse(await fetch(token).ConfigureAwait(false));}
            catch(HttpRequestException) {return null;}
            catch(OperationCanceledException) {return null;}
            catch(IOException) {return null;}
            catch(ArgumentException) {return null;}
            catch(InvalidOperationException) {return null;}
            if(token.IsCancellationRequested)return null;

            foreach(var note in notes.Values) {
                if(ReleaseNotes.Compare(note.version,version)>0)continue;
                var cached=ReadCache(note.version);
                if(cached!=null&&cached.body==note.body&&cached.bodyEn==note.bodyEn&&cached.date==note.date)continue;
                try {install.Write(CacheFile(note.version),note);}
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
            }
            return notes;
        }

        internal static Task<string> Check(CancellationToken token) {
            return Check(new HttpClientHandler(),token);
        }
        internal static Task<string> Check(HttpMessageHandler handler,CancellationToken token) {
            return RemoteFeed.Get(handler,Url,Updates.DisplayVersion,"text/plain",token);
        }
        internal static Dictionary<string,ReleaseNote> Parse(string markdown) {
            var notes=new Dictionary<string,ReleaseNote>(StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(Match section in Section.Matches(markdown.Replace("\r\n","\n").Replace('\r','\n'))) {
                var version=section.Groups[1].Value;
                if(!ReleaseNotes.Valid(version))continue;
                if(!seen.Add(version))throw new InvalidOperationException("Duplicate release notes version.");
                var body=ReleaseOnly.Replace(section.Groups[3].Value,"");
                var translations=English.Matches(body);
                if(ReleaseOnlyMarker.IsMatch(body)||translations.Count>1)continue;
                var primary=StripComments(English.Replace(body,""));
                var english=translations.Count==0?"":StripComments(translations[0].Groups[1].Value);
                if(!string.IsNullOrEmpty(primary)&&english!=null)
                    notes.Add(version,new ReleaseNote {version=version,date=section.Groups[2].Value,body=primary,bodyEn=english});
            }
            return notes;
        }
        static string StripComments(string body) {
            var text=Comment.Replace(body,"").Trim();
            return text.Contains("<!--")||text.Contains("-->")?null:text;
        }
    }
}
