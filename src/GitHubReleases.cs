using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class GitHubLimitState {
        internal static readonly long MaximumRetryAt=DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
        public long retryAt;
        public bool primary;

        static string Header(HttpResponseMessage response,string name) {
            IEnumerable<string> values;
            return response.Headers.TryGetValues(name,out values)?values.FirstOrDefault():null;
        }
        static long EpochMilliseconds(string value) {
            long seconds;
            return long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out seconds)&&
                seconds>0&&seconds<=253402300799?seconds*1000:0;
        }
        internal static async Task<GitHubLimitState> Read(HttpResponseMessage response,CancellationToken token) {
            bool rejected=response.StatusCode==HttpStatusCode.Forbidden||(int)response.StatusCode==429;
            if(!rejected&&!response.IsSuccessStatusCode)return null;
            var now=DateTimeOffset.UtcNow;
            long time=now.ToUnixTimeMilliseconds();
            bool exhausted=Header(response,"X-RateLimit-Remaining")=="0";
            long reset=EpochMilliseconds(Header(response,"X-RateLimit-Reset"));
            if(!rejected)return exhausted&&reset>time?new GitHubLimitState {retryAt=reset,primary=true}:null;

            var retry=response.Headers.RetryAfter;
            bool primary=exhausted;
            if(!primary&&retry==null&&(int)response.StatusCode!=429) {
                string body;
                try {body=await Updates.ReadBody(response,token,8192).ConfigureAwait(false);}
                catch(InvalidOperationException) {return null;}
                if(body.IndexOf("secondary rate limit",StringComparison.OrdinalIgnoreCase)<0) {
                    if(body.IndexOf("API rate limit exceeded",StringComparison.OrdinalIgnoreCase)<0)return null;
                    primary=true;
                }
            }
            long after=0;
            if(retry!=null) {
                if(retry.Date.HasValue)after=retry.Date.Value.ToUnixTimeMilliseconds();
                else if(retry.Delta.HasValue)after=time+(long)retry.Delta.Value.TotalMilliseconds;
            }
            long deadline=Math.Max(primary?reset:0,after);
            return new GitHubLimitState {retryAt=deadline>time?Math.Min(deadline,MaximumRetryAt):time+60000,primary=primary};
        }
    }

    internal sealed class GitHubRateLimitException : InvalidOperationException {
        internal GitHubRateLimitException(GitHubLimitState state) : base(string.Format(CultureInfo.InvariantCulture,
            state.primary?"GitHub 配额已用完，{0} 后重试":"GitHub 暂时限流，{0} 后重试",
            DateTimeOffset.FromUnixTimeMilliseconds(state.retryAt).ToLocalTime().ToString("MM-dd HH:mm:ss",CultureInfo.InvariantCulture))) {}
    }

    internal sealed class GitHubReleases {
        internal const string ByTag="https://api.github.com/repos/kano0222/WuwaTappo-helper/releases/tags/v";
        internal const string LimitFile="github-release-limit.json";
        const string MediaType="application/vnd.github+json";
        static readonly TimeSpan Reuse=TimeSpan.FromSeconds(2);
        readonly object sync=new object();
        readonly SemaphoreSlim requests=new SemaphoreSlim(1,1);
        readonly RuntimeStore store;
        readonly Func<HttpMessageHandler> transport;
        readonly Func<DateTimeOffset> clock;
        Task<ReleaseInfo> latest;
        DateTimeOffset latestCompleted;
        GitHubLimitState limit;

        internal GitHubReleases(RuntimeStore store,Func<HttpMessageHandler> transport=null,Func<DateTimeOffset> clock=null) {
            this.store=store;this.transport=transport??(()=>new HttpClientHandler());this.clock=clock??(()=>DateTimeOffset.UtcNow);
            try {
                limit=store.Read<GitHubLimitState>(LimitFile);
                if(limit!=null&&limit.retryAt>GitHubLimitState.MaximumRetryAt)limit=null;
            } catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
        }
        void SaveLimit(GitHubLimitState next) {
            lock(sync) {
                if(limit!=null&&limit.retryAt>=next.retryAt)return;
                limit=next;
                try {store.Write(LimitFile,next);}
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
            }
        }
        async Task<ReleaseInfo> Fetch(string url,CancellationToken token) {
            await requests.WaitAsync(token).ConfigureAwait(false);
            try {
                lock(sync) {
                    if(limit!=null&&limit.retryAt>clock().ToUnixTimeMilliseconds())throw new GitHubRateLimitException(limit);
                }
                var json=await Updates.GetFeed(transport(),url,Updates.DisplayVersion,MediaType,token,SaveLimit).ConfigureAwait(false);
                return Json.Decode<ReleaseInfo>(json);
            } finally {requests.Release();}
        }
        Task<ReleaseInfo> RecentLatest(DateTimeOffset now) {
            return latest!=null&&(!latest.IsCompleted||latest.Status==TaskStatus.RanToCompletion&&
                now>=latestCompleted&&now-latestCompleted<Reuse)?latest:null;
        }
        async Task<ReleaseInfo> FetchLatest(CancellationToken token) {
            var release=await Fetch(Updates.LatestUrl,token).ConfigureAwait(false);
            lock(sync) latestCompleted=clock();
            return release;
        }
        internal async Task<UpdateInfo> CheckUpdate(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            Task<ReleaseInfo> request;
            lock(sync) request=RecentLatest(clock())??(latest=FetchLatest(token));
            return Updates.Parse(await request.ConfigureAwait(false),Updates.DisplayVersion);
        }
        internal async Task<ReleaseNote> CheckNotes(string version,CancellationToken token) {
            if(!ReleaseNotes.Valid(version))throw new ArgumentException("Invalid release version.");
            token.ThrowIfCancellationRequested();
            Task<ReleaseInfo> duringUpdate;
            lock(sync) duringUpdate=RecentLatest(clock());
            if(duringUpdate!=null) {
                try {
                    var release=await duringUpdate.ConfigureAwait(false);
                    if(release!=null&&!release.prerelease&&release.tag_name=="v"+version)
                        return ReleaseNotesFeed.Parse(release,version);
                } catch(GitHubRateLimitException) {throw;}
                catch(HttpRequestException) { }
                catch(InvalidOperationException) { }
                catch(ArgumentException) { }
            }
            return ReleaseNotesFeed.Parse(await Fetch(ByTag+version,token).ConfigureAwait(false),version);
        }
    }
}
