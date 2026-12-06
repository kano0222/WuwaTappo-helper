using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class ReleaseHandler : HttpMessageHandler {
        public HttpStatusCode Code=HttpStatusCode.OK; public string Body; public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            token.ThrowIfCancellationRequested();Requests++;
            if(request.RequestUri.ToString()!=Updates.LatestUrl||request.Method!=HttpMethod.Get||request.Headers.Authorization!=null||request.Headers.UserAgent.Count==0)
                throw new Exception("unexpected update request");
            return Task.FromResult(new HttpResponseMessage(Code) {Content=new StringContent(Body??"")});
        }
    }
    internal static class UpdateChecks {
        sealed class FeedHandler : HttpMessageHandler {
            readonly Func<Uri,Task<HttpResponseMessage>> reply;
            internal FeedHandler(Func<Uri,Task<HttpResponseMessage>> reply) {this.reply=reply;}
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
                Check(request.Method==HttpMethod.Get&&request.Headers.Authorization==null&&request.Headers.UserAgent.Count>0);
                return reply(request.RequestUri);
            }
        }
        static void Check(bool condition) {if(!condition)throw new Exception("update check failed");}
        static string Release(string version) {return "{\"tag_name\":\""+version+"\",\"html_url\":\"https://github.com/kano0222/WuwaTappo-helper/releases/tag/"+version+"\",\"draft\":false,\"prerelease\":false,\"body\":\"- note\"}";}
        public static async Task<int> Run() {
            int checks=0;
            Check(Updates.Parse(Release("v0.1.2"),"0.1.1").available);checks++;
            Check(!Updates.Parse(Release("v0.1.1"),"0.1.1").available);checks++;
            Check(!Updates.Parse(Release("v0.1.0"),"0.1.1").available);checks++;
            Check(Updates.Parse(Release("v0.1.12"),"0.1.12-beta.1").available);checks++;
            Check(!Updates.Parse(Release("v0.1.11"),"0.1.12-beta.1").available);checks++;
            Check(Updates.Parse(Release("v0.1.13"),"0.1.12-beta.1").available);checks++;
            Check(Updates.Parse(Release("v1.10.0"),"1.2.0").available);checks++;
            Check(Updates.ParseVersion(Updates.CurrentVersion)!=null&&Updates.BuildVersion.StartsWith(Updates.CurrentVersion));checks++;
            var framework=(System.Runtime.Versioning.TargetFrameworkAttribute)Attribute.GetCustomAttribute(typeof(Updates).Assembly,typeof(System.Runtime.Versioning.TargetFrameworkAttribute));
            Check(framework!=null&&framework.FrameworkName==".NETFramework,Version=v4.8");checks++;
            foreach(var json in new[]{"{}",Release("v0.1.2").Replace("false","true"),Release("v0.1.2").Replace("https://github.com/","https://other.invalid/"),Release("v0.1.2-beta"),Release("v0.1.2").Replace("https://github.com/","http://github.com/")}) {
                bool failed=false;try{Updates.Parse(json,"0.1.1");}catch{failed=true;}Check(failed);checks++;
            }
            var handler=new ReleaseHandler {Body=Release("v0.1.2")};
            var value=await Updates.Check(handler,"0.1.1",CancellationToken.None);
            Check(value.available&&handler.Requests==1);checks++;
            foreach(var code in new[]{HttpStatusCode.Forbidden,HttpStatusCode.NotFound,(HttpStatusCode)429,HttpStatusCode.ServiceUnavailable}) {
                bool failed=false;try{await Updates.Check(new ReleaseHandler {Code=code},"0.1.1",CancellationToken.None);}catch{failed=true;}Check(failed);checks++;
            }
            bool oversized=false;try{await Updates.Check(new ReleaseHandler {Body=new string('x',262145)},"0.1.1",CancellationToken.None);}catch(InvalidOperationException){oversized=true;}Check(oversized);checks++;
            using(var cancelled=new CancellationTokenSource()) {
                cancelled.Cancel();bool failed=false;try{await Updates.Check(new ReleaseHandler(),"0.1.1",cancelled.Token);}catch(OperationCanceledException){failed=true;}Check(failed);checks++;
            }
            return checks+await CoordinatedRequests();
        }
        static HttpResponseMessage Reply(HttpStatusCode code,string body) {
            return new HttpResponseMessage(code) {Content=new StringContent(body)};
        }
        static async Task<int> CoordinatedRequests() {
            var root=Path.Combine(Path.GetTempPath(),"tappo-github-release-"+Guid.NewGuid().ToString("N"));
            var store=new RuntimeStore(root);
            var now=DateTimeOffset.UtcNow;
            var requests=new List<string>();
            var pending=new TaskCompletionSource<HttpResponseMessage>();
            Func<Uri,Task<HttpResponseMessage>> reply=uri=>pending.Task;
            Func<HttpMessageHandler> transport=()=>new FeedHandler(uri=>{requests.Add(uri.AbsoluteUri);return reply(uri);});
            var client=new GitHubReleases(store,transport,()=>now);
            var token=CancellationToken.None;
            try {
                var update=client.CheckUpdate(token);
                var again=client.CheckUpdate(token);
                var notes=client.CheckNotes("0.1.2",token);
                Check(requests.Count==1&&requests[0]==Updates.LatestUrl);
                now=now.AddSeconds(3); // A slow response still starts a fresh reuse window when it completes.
                pending.SetResult(Reply(HttpStatusCode.OK,Release("v0.1.2")));
                Check((await update).version=="0.1.2"&&(await again).version=="0.1.2"&&(await notes).body=="- note"&&requests.Count==1);
                Check((await client.CheckNotes("0.1.2",token)).body=="- note"&&requests.Count==1);
                reply=uri=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v0.1.1")));
                Check((await client.CheckNotes("0.1.1",token)).version=="0.1.1"&&requests[1]==GitHubReleases.ByTag+"0.1.1");

                now=now.AddSeconds(3);
                pending=new TaskCompletionSource<HttpResponseMessage>();
                reply=uri=>pending.Task;
                notes=client.CheckNotes("0.1.1",token);
                update=client.CheckUpdate(token);
                Check(requests.Count==3); // The second endpoint must wait until the first response is known.
                var reset=now.AddMinutes(5).ToUnixTimeSeconds();
                var limited=Reply(HttpStatusCode.Forbidden,"API rate limit exceeded");
                limited.Headers.Add("X-RateLimit-Remaining","0");
                limited.Headers.Add("X-RateLimit-Reset",reset.ToString());
                pending.SetResult(limited);
                Check((await RateLimit(notes)).Contains("配额已用完")&&(await RateLimit(update)).Contains("配额已用完")&&requests.Count==3);
                Check(store.Read<GitHubLimitState>(GitHubReleases.LimitFile).retryAt==reset*1000);
                var restarted=new GitHubReleases(store,transport,()=>now);
                Check((await RateLimit(restarted.CheckUpdate(token))).Contains("后重试")&&requests.Count==3);

                now=DateTimeOffset.FromUnixTimeSeconds(reset+1);
                reply=uri=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v0.1.2")));
                Check((await restarted.CheckUpdate(token)).version=="0.1.2"&&requests.Count==4);
                reply=uri=>{
                    var response=Reply((HttpStatusCode)429,"secondary rate limit");
                    response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromMinutes(7));
                    return Task.FromResult(response);
                };
                Check((await RateLimit(restarted.CheckNotes("0.1.1",token))).Contains("暂时限流")&&requests.Count==5);
                Check(store.Read<GitHubLimitState>(GitHubReleases.LimitFile).retryAt>DateTimeOffset.UtcNow.AddMinutes(6).ToUnixTimeMilliseconds());

                var separate=new GitHubReleases(new RuntimeStore(Path.Combine(root,"forbidden")),transport);
                reply=uri=>Task.FromResult(Reply(HttpStatusCode.Forbidden,"Resource not accessible"));
                bool forbidden=false;
                try {await separate.CheckUpdate(token);}catch(HttpRequestException) {forbidden=true;}
                reply=uri=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v0.1.2")));
                Check(forbidden&&(await separate.CheckUpdate(token)).version=="0.1.2"&&requests.Count==7);
                using(var dated=Reply(HttpStatusCode.Forbidden,"secondary rate limit")) {
                    var retryAt=DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
                    dated.Headers.RetryAfter=new RetryConditionHeaderValue(DateTimeOffset.FromUnixTimeSeconds(retryAt));
                    var delay=await GitHubLimitState.Read(dated,token);
                    Check(!delay.primary&&delay.retryAt==retryAt*1000);
                }
                using(var last=Reply(HttpStatusCode.OK,Release("v0.1.2"))) {
                    last.Headers.Add("X-RateLimit-Remaining","0");
                    last.Headers.Add("X-RateLimit-Reset",reset.ToString());
                    var delay=await GitHubLimitState.Read(last,token);
                    Check(delay.primary&&delay.retryAt==reset*1000);
                }
                return 14;
            } finally {Directory.Delete(root,true);}
        }
        static async Task<string> RateLimit(Task request) {
            try {await request;}
            catch(GitHubRateLimitException error) {return error.Message;}
            throw new Exception("expected GitHub rate limit response");
        }
    }
}
