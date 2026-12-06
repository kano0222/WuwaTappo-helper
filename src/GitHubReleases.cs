using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class GitHubRateLimitException : InvalidOperationException {
        internal readonly DateTimeOffset RetryAt;

        internal GitHubRateLimitException(bool primary,DateTimeOffset retryAt) : base(string.Format(CultureInfo.InvariantCulture,
            primary?"GitHub 配额已用完，{0} 后重试":"GitHub 暂时限流，{0} 后重试",
            retryAt.ToLocalTime().ToString("MM-dd HH:mm:ss",CultureInfo.InvariantCulture))) {
            RetryAt=retryAt;
        }
    }

    internal sealed class GitHubReleases {
        internal const string LatestUrl="https://api.github.com/repos/kano0222/WuwaTappo-helper/releases/latest";
        static readonly TimeSpan Reuse=TimeSpan.FromSeconds(2);
        static readonly TimeSpan RetryInterval=TimeSpan.FromMinutes(1);
        readonly object sync=new object();
        readonly Func<HttpMessageHandler> transport;
        readonly Func<DateTimeOffset> clock;
        Task<UpdateInfo> latest;
        DateTimeOffset latestCompleted;
        GitHubRateLimitException limit;

        internal GitHubReleases(Func<HttpMessageHandler> transport=null,Func<DateTimeOffset> clock=null) {
            this.transport=transport??(()=>new HttpClientHandler());
            this.clock=clock??(()=>DateTimeOffset.UtcNow);
        }

        internal Task<UpdateInfo> CheckUpdate(CancellationToken token) {
            if(token.IsCancellationRequested)return Task.FromCanceled<UpdateInfo>(token);
            lock(sync) {
                var now=clock();
                if(latest!=null&&(!latest.IsCompleted||latest.Status==TaskStatus.RanToCompletion&&
                    now>=latestCompleted&&now-latestCompleted<Reuse))return latest;
                if(limit!=null&&now<limit.RetryAt)return Task.FromException<UpdateInfo>(limit);
                limit=null;
                return latest=FetchLatest(token);
            }
        }

        async Task<UpdateInfo> FetchLatest(CancellationToken token) {
            var json=await RemoteFeed.Get(transport(),LatestUrl,Updates.DisplayVersion,
                "application/vnd.github+json",token,InspectResponse).ConfigureAwait(false);
            var update=Updates.Parse(json,Updates.DisplayVersion);
            lock(sync) latestCompleted=clock();
            return update;
        }

        async Task InspectResponse(HttpResponseMessage response,CancellationToken token) {
            if(response.StatusCode==HttpStatusCode.NotFound)throw new InvalidOperationException("暂未找到正式版本");
            var next=await ReadLimit(response,clock(),token).ConfigureAwait(false);
            if(next==null)return;
            lock(sync) limit=next;
            if(!response.IsSuccessStatusCode)throw next;
        }

        static string Header(HttpResponseMessage response,string name) {
            IEnumerable<string> values;
            return response.Headers.TryGetValues(name,out values)?values.FirstOrDefault():null;
        }

        static async Task<GitHubRateLimitException> ReadLimit(HttpResponseMessage response,DateTimeOffset now,CancellationToken token) {
            bool rejected=response.StatusCode==HttpStatusCode.Forbidden||(int)response.StatusCode==429;
            if(!rejected&&!response.IsSuccessStatusCode)return null;

            bool exhausted=Header(response,"X-RateLimit-Remaining")=="0";
            bool primary=exhausted;
            var retry=response.Headers.RetryAfter;
            if(rejected&&retry==null) {
                string body;
                try {body=await RemoteFeed.ReadBody(response,token,8192).ConfigureAwait(false);}
                catch(InvalidOperationException) {body="";}
                bool secondary=body.IndexOf("secondary rate limit",StringComparison.OrdinalIgnoreCase)>=0;
                primary=!secondary&&(exhausted||body.IndexOf("API rate limit exceeded",StringComparison.OrdinalIgnoreCase)>=0);
                if(!primary&&!secondary&&(int)response.StatusCode!=429)return null;
            }
            if(!rejected&&!primary)return null;

            long seconds;
            var deadline=DateTimeOffset.MinValue;
            if((primary||exhausted)&&long.TryParse(Header(response,"X-RateLimit-Reset"),NumberStyles.None,CultureInfo.InvariantCulture,out seconds)&&
                seconds>0&&seconds<=253402300799)
                deadline=DateTimeOffset.FromUnixTimeSeconds(seconds);
            if(rejected&&retry!=null) {
                var after=retry.Date??now.Add(retry.Delta.GetValueOrDefault());
                if(after>deadline)deadline=after;
            }
            var nextManualRetry=now.Add(RetryInterval);
            if(deadline<=now) {
                if(!rejected)return null;
                deadline=nextManualRetry;
            } else if(primary&&retry==null&&deadline>nextManualRetry) {
                // Anonymous quota belongs to the egress IP, which can change before its reset.
                deadline=nextManualRetry;
            }
            return new GitHubRateLimitException(primary,deadline);
        }
    }
}
