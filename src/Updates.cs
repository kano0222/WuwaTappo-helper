using System;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Tappo {
    internal sealed class ReleaseAsset { public string name,browser_download_url,digest,state; public long size; }
    internal sealed class ReleaseInfo { public string tag_name,html_url; public bool draft,prerelease; public ReleaseAsset[] assets; }
    internal sealed class UpdateInfo { public string version,url; public bool available; public ReleaseAsset asset; }
    internal static class Updates {
        internal const string ProjectUrl="https://github.com/kano0222/WuwaTappo-helper";
        internal const string IssuesUrl=ProjectUrl+"/issues";
        internal const string ReleasesUrl=ProjectUrl+"/releases";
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
        internal static bool IsNewer(Version version,string current) {
            var beta=Regex.IsMatch(current,@"^\d+\.\d+\.\d+-beta\.[1-9]\d*$");
            var local=ParseVersion(beta?current.Split('-')[0]:current);
            return version>local||(beta&&version==local);
        }
        internal static UpdateInfo Parse(string json,string current) {
            return Parse(Json.Decode<ReleaseInfo>(json),current);
        }
        internal static UpdateInfo Parse(ReleaseInfo release,string current) {
            if(release==null||release.draft||release.prerelease)throw new InvalidOperationException("暂未找到正式版本");
            var version=ParseVersion(release.tag_name);
            var expected="https://github.com/kano0222/WuwaTappo-helper/releases/tag/"+release.tag_name;
            if(release.html_url!=expected)throw new InvalidOperationException("发布地址不匹配");
            ReleaseAsset asset=null;
            foreach(var item in release.assets??new ReleaseAsset[0]) if(item.name==UpdateInstaller.PackageName) {
                if(asset!=null)throw new InvalidOperationException("发布包含重复更新包");
                UpdateInstaller.ValidateAsset(item,release.tag_name);asset=item;
            }
            var available=IsNewer(version,current);
            if(available&&asset==null)throw new InvalidOperationException("新版安装包尚未就绪，请稍后重新检查更新。");
            return new UpdateInfo {version=version.ToString(3),url=expected,available=available,asset=asset};
        }
    }
}
