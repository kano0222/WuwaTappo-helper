using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class AnnouncementText {
        public string title {get;set;}
        public string body {get;set;}
        internal bool Complete {get{return !string.IsNullOrWhiteSpace(title)&&!string.IsNullOrWhiteSpace(body);}}
    }

    internal sealed class Announcement {
        public string id,minVersion,maxVersion;
        public string latestVersion {get;set;}
        // Decode the optional package separately so bad metadata cannot hide ordinary notices.
        public object package {get;set;}
        public AnnouncementText zh,en;
        internal AnnouncementText Text(string language) {
            var preferred=language=="en"?en:zh;
            return preferred!=null&&preferred.Complete?preferred:language=="en"?zh:en;
        }
    }

    internal class AnnouncementFeed {
        public Announcement[] active;
        public string latestVersion;
        internal bool hintWithdrawn;
        internal UpdateInfo update;
    }

    internal sealed class AnnouncementState : AnnouncementFeed {
        public string[] read,notified;
        public string rejectedVersion;
        public long rejectedUntil;
    }

    internal static class Announcements {
        internal const string StateFile="announcements.json";
        internal const string Url="https://raw.githubusercontent.com/kano0222/WuwaTappo-helper/main/announcement.json";

        internal static string NewerRelease(string value,string current) {
            if(value==null)return null;
            try {
                var version=Updates.ParseVersion(value);
                return version.ToString(3)==value&&Updates.IsNewer(version,current)?value:null;
            } catch(InvalidOperationException) {return null;}
        }

        static UpdateInfo PackageUpdate(Announcement item,string current) {
            var fields=item.package as IDictionary<string,object>;
            object url,size,digest;
            if(fields==null||!fields.TryGetValue("url",out url)||!fields.TryGetValue("size",out size)||
               !(size is int)||!fields.TryGetValue("digest",out digest))return null;
            try {
                var version=Updates.ParseVersion(item.latestVersion);
                if(version.ToString(3)!=item.latestVersion)return null;
                var tag="v"+item.latestVersion;
                var asset=new ReleaseAsset {name=UpdateInstaller.PackageName,state="uploaded",
                    browser_download_url=url as string,size=(int)size,digest=digest as string};
                UpdateInstaller.ValidateAsset(asset,tag);
                return new UpdateInfo {version=item.latestVersion,url=Updates.ReleasesUrl+"/tag/"+tag,
                    available=Updates.IsNewer(version,current),asset=asset};
            } catch(InvalidOperationException) {return null;}
        }

        internal static AnnouncementFeed Parse(string json,string current) {
            var items=Json.Decode<Announcement[]>(json);
            if(items==null)throw new InvalidOperationException();
            // Older clients filter the metadata row by maxVersion before displaying notices.
            var metadata=Array.FindAll(items,item=>item!=null&&item.id=="helper.latest");
            var notices=Array.FindAll(items,item=>item==null||item.id!="helper.latest");
            return new AnnouncementFeed {
                active=ForVersion(notices,current.Split('-')[0]),
                hintWithdrawn=metadata.Length==0,
                latestVersion=metadata.Length==1?NewerRelease(metadata[0].latestVersion,current):null,
                update=metadata.Length==1?PackageUpdate(metadata[0],current):null
            };
        }

        internal static Announcement[] ForVersion(Announcement[] items,string current) {
            var version=Updates.ParseVersion(current);
            if(items==null)throw new InvalidOperationException();
            var active=new List<Announcement>();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in items) {
                if(item==null||string.IsNullOrWhiteSpace(item.id)||item.id.Length>100||!ids.Add(item.id)||
                    (item.zh==null||!item.zh.Complete)&&(item.en==null||!item.en.Complete))
                    throw new InvalidOperationException();
                var min=item.minVersion==null?null:Updates.ParseVersion(item.minVersion);
                var max=item.maxVersion==null?null:Updates.ParseVersion(item.maxVersion);
                if(min!=null&&max!=null&&min>max)throw new InvalidOperationException();
                if((min==null||min<=version)&&(max==null||max>=version))active.Add(item);
            }
            return active.ToArray();
        }

        internal static async Task<AnnouncementFeed> Check(CancellationToken cancellation) {
            return await Check(new HttpClientHandler(),Updates.DisplayVersion,cancellation).ConfigureAwait(false);
        }

        internal static async Task<AnnouncementFeed> Check(HttpMessageHandler handler,string current,CancellationToken cancellation) {
            var json=await RemoteFeed.Get(handler,Url,current,"application/json",cancellation).ConfigureAwait(false);
            return Parse(json,current);
        }
    }
}
