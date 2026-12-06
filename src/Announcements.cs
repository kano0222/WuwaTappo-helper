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
        public AnnouncementText zh,en;
        internal AnnouncementText Text(string language) {
            var preferred=language=="en"?en:zh;
            return preferred!=null&&preferred.Complete?preferred:language=="en"?zh:en;
        }
    }

    internal sealed class AnnouncementState {
        public string[] read,notified;
        public Announcement[] active;
    }

    internal static class Announcements {
        internal const string StateFile="announcements.json";
        internal const string Url="https://raw.githubusercontent.com/kano0222/WuwaTappo-helper/main/announcement.json";

        internal static Announcement[] Parse(string json,string current) {
            return ForVersion(Json.Decode<Announcement[]>(json),current);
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

        internal static async Task<Announcement[]> Check(CancellationToken cancellation) {
            return await Check(new HttpClientHandler(),Updates.CurrentVersion,cancellation).ConfigureAwait(false);
        }

        internal static async Task<Announcement[]> Check(HttpMessageHandler handler,string current,CancellationToken cancellation) {
            var json=await Updates.GetFeed(handler,Url,current,"application/json",cancellation).ConfigureAwait(false);
            return Parse(json,current);
        }
    }
}
