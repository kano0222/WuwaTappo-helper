using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class ReleaseNotesFeed {
        const string ByTag="https://api.github.com/repos/kano0222/WuwaTappo-helper/releases/tags/v";
        const int ReuseMilliseconds=2000;
        static readonly Regex ReleaseOnly=new Regex(@"<!--\s*release-only\s*-->.*?<!--\s*/release-only\s*-->",RegexOptions.Singleline);
        static readonly Regex ReleaseOnlyMarker=new Regex(@"<!--\s*/?release-only\b");
        static readonly Regex English=new Regex(@"<!--\s*en\s+(.*?)-->",RegexOptions.Singleline);
        static readonly Regex Comment=new Regex(@"<!--.*?-->",RegexOptions.Singleline);

        sealed class TaggedRelease { public string tag_name,html_url,body; public bool draft; }
        sealed class Request {
            internal Task<ReleaseNote> result;
            internal long started;
        }

        readonly RuntimeStore install;
        readonly Dictionary<string,Request> requests=new Dictionary<string,Request>(StringComparer.Ordinal);
        internal ReleaseNotesFeed(RuntimeStore install) {this.install=install;}

        static string CacheFile(string version) {return "release-notes-cache-"+version+".json";}
        static bool HasBody(ReleaseNote note,string version) {
            return note!=null&&note.version==version&&!string.IsNullOrWhiteSpace(note.body);
        }
        internal ReleaseNote WithCache(ReleaseNote embedded) {
            if(!ReleaseNotes.Valid(embedded.version))return embedded;
            try {
                var cached=install.Read<ReleaseNote>(CacheFile(embedded.version));
                return HasBody(cached,embedded.version)?cached:embedded;
            } catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
            return embedded;
        }

        internal Task<ReleaseNote> Refresh(string version,Func<string,CancellationToken,Task<ReleaseNote>> fetch,long now,CancellationToken token) {
            if(fetch==null||!ReleaseNotes.Valid(version)||token.IsCancellationRequested)return Task.FromResult<ReleaseNote>(null);
            lock(requests) {
                Request prior;
                if(requests.TryGetValue(version,out prior)&&(!prior.result.IsCompleted||
                    now>=prior.started&&now-prior.started<ReuseMilliseconds))return prior.result;
                var result=FetchAndCache(version,fetch,token);
                requests[version]=new Request {result=result,started=now};
                return result;
            }
        }
        async Task<ReleaseNote> FetchAndCache(string version,Func<string,CancellationToken,Task<ReleaseNote>> fetch,CancellationToken token) {
            ReleaseNote note;
            try {note=await fetch(version,token).ConfigureAwait(false);}
            catch(HttpRequestException) {return null;}
            catch(OperationCanceledException) {return null;}
            catch(IOException) {return null;}
            catch(ArgumentException) {return null;}
            catch(InvalidOperationException) {return null;}
            if(token.IsCancellationRequested||!HasBody(note,version))return null;
            try {install.Write(CacheFile(version),note);}
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            return note;
        }

        internal static Task<ReleaseNote> Check(string version,CancellationToken token) {
            return Check(new HttpClientHandler(),version,token);
        }
        internal static async Task<ReleaseNote> Check(HttpMessageHandler handler,string version,CancellationToken token) {
            if(!ReleaseNotes.Valid(version)) {
                handler.Dispose();
                throw new ArgumentException("Invalid release version.","version");
            }
            var json=await Updates.GetFeed(handler,ByTag+version,Updates.DisplayVersion,"application/vnd.github+json",token).ConfigureAwait(false);
            var release=Json.Decode<TaggedRelease>(json);
            if(release==null||release.draft||release.tag_name!="v"+version||
                release.html_url!=Updates.ReleasesUrl+"/tag/v"+version||string.IsNullOrWhiteSpace(release.body))
                throw new InvalidOperationException("Invalid release notes.");
            var body=ReleaseOnly.Replace(release.body.Replace("\r\n","\n").Replace('\r','\n'),"");
            var translations=English.Matches(body);
            if(ReleaseOnlyMarker.IsMatch(body)||translations.Count>1)
                throw new InvalidOperationException("Invalid release notes sections.");
            var primary=StripComments(English.Replace(body,""));
            if(primary.Length==0)throw new InvalidOperationException("Missing release notes.");
            return new ReleaseNote {version=version,body=primary,
                bodyEn=translations.Count==0?"":StripComments(translations[0].Groups[1].Value)};
        }
        static string StripComments(string body) {
            var text=Comment.Replace(body,"").Trim();
            if(text.Contains("<!--")||text.Contains("-->"))throw new InvalidOperationException("Invalid release notes comment.");
            return text;
        }
    }
}
