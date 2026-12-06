using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class ReleaseAsset { public string name,browser_download_url,digest,state; public long size; }
    internal sealed class ReleaseInfo { public string tag_name,html_url; public bool draft,prerelease; public ReleaseAsset[] assets; }
    internal sealed class UpdateInfo { public string version,url; public bool available; public ReleaseAsset asset; }
    internal static class Updates {
        internal const string ProjectUrl="https://github.com/kano0222/WuwaTappo-helper";
        internal const string IssuesUrl=ProjectUrl+"/issues";
        internal const string ReleasesUrl=ProjectUrl+"/releases";
        internal const string LatestUrl="https://api.github.com/repos/kano0222/WuwaTappo-helper/releases/latest";
        internal static string CurrentVersion {get{return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);}}
        internal static string BuildVersion {
            get {var value=(AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(Assembly.GetExecutingAssembly(),typeof(AssemblyInformationalVersionAttribute));return value==null?CurrentVersion:value.InformationalVersion;}
        }
        internal static string DisplayVersion {get{return Regex.IsMatch(BuildVersion,@"^\d+\.\d+\.\d+-beta\.[1-9]\d*$")?BuildVersion:CurrentVersion;}}
        internal static Version ParseVersion(string value) {
            Version version;
            if(value==null||!Regex.IsMatch(value,@"^v?\d+\.\d+\.\d+$")||!Version.TryParse(value.TrimStart('v'),out version))
                throw new InvalidOperationException("版本信息格式异常");
            return version;
        }
        internal static UpdateInfo Parse(string json,string current) {
            return Parse(Json.Decode<ReleaseInfo>(json),current);
        }
        internal static UpdateInfo Parse(ReleaseInfo release,string current) {
            if(release==null||release.draft||release.prerelease)throw new InvalidOperationException("暂未找到正式版本");
            var beta=Regex.IsMatch(current,@"^\d+\.\d+\.\d+-beta\.[1-9]\d*$");
            var version=ParseVersion(release.tag_name);var local=ParseVersion(beta?current.Split('-')[0]:current);
            var expected="https://github.com/kano0222/WuwaTappo-helper/releases/tag/"+release.tag_name;
            if(release.html_url!=expected)throw new InvalidOperationException("发布地址不匹配");
            ReleaseAsset asset=null;
            foreach(var item in release.assets??new ReleaseAsset[0]) if(item.name==UpdateInstaller.PackageName) {
                if(asset!=null)throw new InvalidOperationException("发布包含重复更新包");
                UpdateInstaller.ValidateAsset(item,release.tag_name);asset=item;
            }
            return new UpdateInfo {version=version.ToString(3),url=expected,available=version>local||(beta&&version==local),asset=asset};
        }
        internal static async Task<UpdateInfo> Check(HttpMessageHandler handler,string current,CancellationToken cancellation) {
            var json=await GetFeed(handler,LatestUrl,current,"application/vnd.github+json",cancellation,state=>{}).ConfigureAwait(false);
            return Parse(json,current);
        }
        internal static Task<string> GetFeed(HttpMessageHandler handler,string url,string current,string mediaType,CancellationToken cancellation,Action<GitHubLimitState> observeLimit) {
            return RemoteFeed.Get(handler,url,current,mediaType,cancellation,async (response,token)=>{
                var limit=await GitHubLimitState.Read(response,token).ConfigureAwait(false);
                if(limit!=null) {
                    observeLimit(limit);
                    if(!response.IsSuccessStatusCode)throw new GitHubRateLimitException(limit);
                }
                if(response.StatusCode==HttpStatusCode.NotFound)throw new InvalidOperationException("暂未找到正式版本");
            });
        }
        internal static Task<UpdateInfo> Check(CancellationToken cancellation) {return Check(new HttpClientHandler(),DisplayVersion,cancellation);}
    }
}
