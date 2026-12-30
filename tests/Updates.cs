using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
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
        internal static string Release(string version,bool withPackage=true) {
            var asset=new ReleaseAsset {name=UpdateInstaller.PackageName,state="uploaded",size=1234,
                browser_download_url=Updates.ReleasesUrl+"/download/"+version+"/"+UpdateInstaller.PackageName,
                digest="sha256:"+new string('a',64)};
            return Json.Encode(new ReleaseInfo {tag_name=version,html_url=Updates.ReleasesUrl+"/tag/"+version,
                assets=withPackage?new[]{asset}:new ReleaseAsset[0]});
        }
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
            foreach(var code in new[]{HttpStatusCode.Forbidden,HttpStatusCode.NotFound,(HttpStatusCode)429,HttpStatusCode.ServiceUnavailable}) {
                var client=new GitHubReleases(()=>new FeedHandler(uri=>Task.FromResult(Reply(code,""))));
                bool failed=false;
                try {await client.CheckUpdate(CancellationToken.None);}catch(InvalidOperationException) {failed=true;}catch(HttpRequestException) {failed=true;}
                Check(failed);checks++;
            }
            int lookups=0;
            var publishing=new GitHubReleases(()=>new FeedHandler(uri=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v99.1.2",++lookups>1)))));
            try {await publishing.CheckUpdate(CancellationToken.None);throw new Exception("missing Windows package offered");}
            catch(InvalidOperationException) {checks++;}
            var published=await publishing.CheckUpdate(CancellationToken.None);
            Check(lookups==2&&published.available&&published.asset!=null);checks++;
            var oversized=new GitHubReleases(()=>new FeedHandler(uri=>Task.FromResult(Reply(HttpStatusCode.OK,new string('x',262145)))));
            bool tooLarge=false;
            try {await oversized.CheckUpdate(CancellationToken.None);}catch(InvalidOperationException) {tooLarge=true;}
            Check(tooLarge);checks++;
            var cancelled=new GitHubReleases(()=>{throw new Exception("cancelled check started a request");});
            try {await cancelled.CheckUpdate(new CancellationToken(true));throw new Exception("check ignored cancellation");}
            catch(OperationCanceledException) {checks++;}
            return checks+await CoordinatedRequests()+await AnonymousPrimaryRetry();
        }
        static HttpResponseMessage Reply(HttpStatusCode code,string body) {
            return new HttpResponseMessage(code) {Content=new StringContent(body)};
        }
        static async Task<int> CoordinatedRequests() {
            var now=DateTimeOffset.FromUnixTimeSeconds(2000000000);
            var requests=new List<string>();
            var pending=new TaskCompletionSource<HttpResponseMessage>();
            Func<Task<HttpResponseMessage>> reply=()=>pending.Task;
            Func<HttpMessageHandler> transport=()=>new FeedHandler(uri=>{
                requests.Add(uri.AbsoluteUri);
                return reply();
            });
            var client=new GitHubReleases(transport,()=>now);
            var token=CancellationToken.None;
            var update=client.CheckUpdate(token);
            var again=client.CheckUpdate(token);
            Check(ReferenceEquals(update,again)&&requests.Count==1&&requests[0]==GitHubReleases.LatestUrl);
            now=now.AddSeconds(3); // A slow response still starts a fresh reuse window when it completes.
            pending.SetResult(Reply(HttpStatusCode.OK,Release("v99.1.2")));
            Check((await update).version=="99.1.2"&&(await again).available);
            Check(ReferenceEquals(update,client.CheckUpdate(token))&&requests.Count==1);

            now=now.AddSeconds(3);
            var reset=now.AddMinutes(5);
            var retryAt=now.AddMinutes(7);
            var limited=Reply(HttpStatusCode.Forbidden,"API rate limit exceeded");
            limited.Headers.Add("X-RateLimit-Remaining","0");
            limited.Headers.Add("X-RateLimit-Reset",reset.ToUnixTimeSeconds().ToString());
            limited.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromMinutes(7));
            reply=()=>Task.FromResult(limited);
            var error=await RateLimit(client.CheckUpdate(token));
            Check(error.RetryAt==retryAt&&error.Message.Contains("配额已用完")&&requests.Count==2);
            now=reset;
            Check((await RateLimit(client.CheckUpdate(token))).RetryAt==retryAt&&requests.Count==2);

            reply=()=>Task.FromResult(Reply(HttpStatusCode.OK,"## [0.1.2] - 2026-01-01\n- Raw notes"));
            Check(ReleaseNotesFeed.Parse(await ReleaseNotesFeed.Check(transport(),token))["0.1.2"].body=="- Raw notes");
            reply=()=>Task.FromResult(Reply(HttpStatusCode.OK,"[]"));
            Check((await Announcements.Check(transport(),"0.1.2",token)).active.Length==0&&
                requests[2]==ReleaseNotesFeed.Url&&requests[3]==Announcements.Url);
            Check((await RateLimit(client.CheckUpdate(token))).RetryAt==retryAt&&requests.Count==4);

            var last=Reply(HttpStatusCode.OK,Release("v99.1.2"));
            var lastReset=now.AddSeconds(45);
            last.Headers.Add("X-RateLimit-Remaining","0");
            last.Headers.Add("X-RateLimit-Reset",lastReset.ToUnixTimeSeconds().ToString());
            reply=()=>Task.FromResult(last);
            var restarted=new GitHubReleases(transport,()=>now);
            Check((await restarted.CheckUpdate(token)).available&&requests.Count==5);
            Check((await restarted.CheckUpdate(token)).available&&requests.Count==5);
            now=now.AddSeconds(3);
            Check((await RateLimit(restarted.CheckUpdate(token))).RetryAt==lastReset&&requests.Count==5);
            now=retryAt;
            reply=()=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v99.1.3")));
            Check((await client.CheckUpdate(token)).version=="99.1.3"&&requests.Count==6);

            var dated=Reply((HttpStatusCode)429,"secondary rate limit");
            retryAt=now.AddMinutes(5);
            dated.Headers.RetryAfter=new RetryConditionHeaderValue(retryAt);
            reply=()=>Task.FromResult(dated);
            error=await RateLimit(restarted.CheckUpdate(token));
            Check(error.RetryAt==retryAt&&error.Message.Contains("暂时限流")&&requests.Count==7);
            now=retryAt;
            reply=()=>Task.FromResult(Reply(HttpStatusCode.Forbidden,"You have exceeded a secondary rate limit"));
            Check((await RateLimit(restarted.CheckUpdate(token))).RetryAt==now.AddMinutes(1)&&requests.Count==8);
            now=now.AddMinutes(1);
            reply=()=>Task.FromResult(Reply(HttpStatusCode.Forbidden,"Resource not accessible"));
            bool forbidden=false;
            try {await restarted.CheckUpdate(token);}catch(HttpRequestException) {forbidden=true;}
            reply=()=>Task.FromResult(Reply(HttpStatusCode.OK,Release("v99.1.4")));
            Check(forbidden&&(await restarted.CheckUpdate(token)).version=="99.1.4"&&requests.Count==10);
            return 15;
        }
        static async Task<int> AnonymousPrimaryRetry() {
            var now=DateTimeOffset.FromUnixTimeSeconds(2000000000);
            var reset=now.AddMinutes(30);
            var requests=0;
            var oldEgress=true;
            var client=new GitHubReleases(()=>new FeedHandler(uri=>{
                requests++;
                if(!oldEgress)return Task.FromResult(Reply(HttpStatusCode.OK,Release("v99.1.2")));
                var response=Reply(HttpStatusCode.Forbidden,"API rate limit exceeded");
                response.Headers.Add("X-RateLimit-Remaining","0");
                response.Headers.Add("X-RateLimit-Reset",reset.ToUnixTimeSeconds().ToString());
                return Task.FromResult(response);
            }),()=>now);
            var token=CancellationToken.None;
            var firstRetry=(await RateLimit(client.CheckUpdate(token))).RetryAt;
            Check(firstRetry==now.AddMinutes(1)&&requests==1);
            now=firstRetry.AddSeconds(-1);
            Check((await RateLimit(client.CheckUpdate(token))).RetryAt==firstRetry&&requests==1);
            now=firstRetry;
            var secondRetry=(await RateLimit(client.CheckUpdate(token))).RetryAt;
            Check(secondRetry==now.AddMinutes(1)&&requests==2);
            oldEgress=false;
            now=secondRetry;
            Check(now<reset&&(await client.CheckUpdate(token)).available&&requests==3);
            Check((await client.CheckUpdate(token)).available&&requests==3);

            var secondary=new GitHubReleases(()=>new FeedHandler(uri=>{
                var response=Reply((HttpStatusCode)429,"You have exceeded a secondary rate limit");
                response.Headers.Add("X-RateLimit-Remaining","0");
                response.Headers.Add("X-RateLimit-Reset",reset.ToUnixTimeSeconds().ToString());
                return Task.FromResult(response);
            }),()=>now);
            var limited=await RateLimit(secondary.CheckUpdate(token));
            Check(limited.RetryAt==reset&&limited.Message.Contains("暂时限流"));
            return 6;
        }
        static async Task<GitHubRateLimitException> RateLimit(Task request) {
            try {await request;}
            catch(GitHubRateLimitException error) {return error;}
            throw new Exception("expected GitHub rate limit response");
        }
    }
}
