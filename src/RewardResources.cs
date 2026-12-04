using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Tappo {
    // Presentation only. The ledger keeps the identifiers and rarity supplied by the claim.
    internal sealed class RewardResources {
        internal sealed class Presentation {
            internal Task<string> Name;
            internal Lazy<Task<BitmapSource>> Thumbnail;
        }
        sealed class AtlasResponse { public int code; public AtlasItem[] data; }
        sealed class AtlasItem { public long asset_id; public string asset_name,asset_type; }
        sealed class Asset { public string url; }
        sealed class DictionaryIndex {public Dictionary<string,string> url;}
        sealed class NameDictionary {
            public Dictionary<string,string> character,series,emote,accessory;
        }
        sealed class Catalog {
            internal Dictionary<string,Dictionary<string,Asset>> Assets;
            internal Dictionary<string,AtlasItem> Atlas;
            internal Dictionary<long,AtlasItem> ById;
        }
        static readonly HttpClient Http=new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }) {Timeout=TimeSpan.FromSeconds(8)};
        static readonly SemaphoreSlim ImageSlots=new SemaphoreSlim(3);
        const int MaxJson=2*1024*1024, MaxPng=1024*1024;
        readonly ConcurrentDictionary<string,Lazy<Presentation>> resolved=new ConcurrentDictionary<string,Lazy<Presentation>>();
        readonly ConcurrentDictionary<Uri,Lazy<Task<BitmapSource>>> cachedThumbnails=new ConcurrentDictionary<Uri,Lazy<Task<BitmapSource>>>();
        readonly ConcurrentDictionary<Uri,Lazy<Task<BitmapSource>>> thumbnails=new ConcurrentDictionary<Uri,Lazy<Task<BitmapSource>>>();
        readonly Func<Uri,int,Task<byte[]>> downloadResource;
        readonly string locale;
        readonly Lazy<Task<bool>> package;
        readonly Lazy<Task<Dictionary<string,Dictionary<string,string>>>> names;
        readonly Lazy<Task<Catalog>> catalog;
        string directory;
        Uri host;
        WebViewImageCache webViewCache;
        internal RewardResources(string appPath,string cacheRoot,Func<Uri,int,Task<byte[]>> downloadResource=null,string locale=null) {
            this.downloadResource=downloadResource??Download;this.locale=NormalizeLocale(locale);
            package=new Lazy<Task<bool>>(()=>Task.Run(()=>LoadPackage(appPath,cacheRoot)));
            names=new Lazy<Task<Dictionary<string,Dictionary<string,string>>>>(()=>Task.Run(()=>LoadNames()));
            catalog=new Lazy<Task<Catalog>>(()=>Task.Run(()=>LoadCatalog()));
        }
        internal Task PreloadMetadata() {return Task.WhenAll(names.Value,catalog.Value);}
        internal Presentation Resolve(RewardDetails reward) {
            var key=reward.assetId.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/"+Key(reward.assetType,reward.assetName);
            return resolved.GetOrAdd(key,_=>new Lazy<Presentation>(()=>new Presentation {
                Name=ResolveName(reward),
                Thumbnail=new Lazy<Task<BitmapSource>>(()=>Task.Run(()=>ResolveThumbnail(reward)))})).Value;
        }
        static string Key(string type,string name) {return (type??"").ToLowerInvariant()+"/"+StripPng(name??"").ToLowerInvariant();}
        static string StripPng(string name) {return name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-4):name;}
        internal static string NormalizeLocale(string value) {
            if(value=="pt")return "pt_br";
            return Array.IndexOf(new[]{"zh","en","tw","jp","kr","fr","de","es","pt_br","th"},value)>=0?value:null;
        }
        static AtlasItem FindItem(Catalog data,RewardDetails reward) {
            if(data==null)return null;
            AtlasItem item;
            // Receipt and display-atlas IDs can refer to different ID spaces.
            // A typed resource key must match the unique catalog entry when supplied.
            if(!string.IsNullOrEmpty(reward.assetType)&&!string.IsNullOrEmpty(reward.assetName)) {
                if(data.Atlas.TryGetValue(Key(reward.assetType,reward.assetName),out item))return item;
                if(Regex.IsMatch(StripPng(reward.assetName),@"^(role_|emote_|accessory_)[a-z0-9_]+$",RegexOptions.IgnoreCase))
                    return null;
            }
            if(reward.assetId>0) {
                if(!data.ById.TryGetValue(reward.assetId,out item))return null;
                return string.IsNullOrEmpty(reward.assetType)||
                    string.Equals(item.asset_type,reward.assetType+"_atlas",StringComparison.OrdinalIgnoreCase)?item:null;
            }
            return null;
        }
        async Task<string> ResolveName(RewardDetails reward) {
            var words=await names.Value.ConfigureAwait(false);
            var item=reward.assetId>0?FindItem(await catalog.Value.ConfigureAwait(false),reward):null;
            var type=item==null?reward.assetType:item.asset_type.Substring(0,item.asset_type.Length-6);
            var original=item==null?reward.assetName:item.asset_name;
            if(string.IsNullOrEmpty(original))return null;
            var localized=DisplayName(words,(type??"").ToLowerInvariant(),original);
            return localized==original&&!string.IsNullOrEmpty(reward.assetName)?reward.assetName:localized;
        }
        async Task<BitmapSource> ResolveThumbnail(RewardDetails reward) {
            try {
                var data=await catalog.Value.ConfigureAwait(false);
                var item=FindItem(data,reward);
                if(item==null)return null;
                Dictionary<string,Asset> assets;
                Asset asset;
                Uri image;
                if(data.Assets!=null&&
                    data.Assets.TryGetValue(item.asset_type,out assets)&&assets!=null&&assets.TryGetValue(item.asset_id.ToString(System.Globalization.CultureInfo.InvariantCulture),out asset)&&
                    asset!=null&&Uri.TryCreate(host,asset.url,out image)&&image.Scheme=="https"&&image.Authority==host.Authority&&
                    Regex.IsMatch(image.AbsolutePath,@"^/(character|accessory|emote)_atlas/[a-zA-Z0-9_.-]+\.png$")) {
                    Lazy<Task<BitmapSource>> downloaded;
                    if(thumbnails.TryGetValue(image,out downloaded)&&downloaded.IsValueCreated)
                        return await downloaded.Value.ConfigureAwait(false);
                    var local=await cachedThumbnails.GetOrAdd(image,url=>new Lazy<Task<BitmapSource>>(()=>LoadThumbnail(url,download:false)))
                        .Value.ConfigureAwait(false);
                    if(local!=null)return local;
                    return await thumbnails.GetOrAdd(image,url=>new Lazy<Task<BitmapSource>>(()=>LoadThumbnail(url,download:true)))
                        .Value.ConfigureAwait(false);
                }
            } catch(Exception) {
                // An unavailable image leaves the resolved name usable.
            }
            return null;
        }
        async Task<BitmapSource> LoadThumbnail(Uri image,bool download) {
            await ImageSlots.WaitAsync().ConfigureAwait(false);
            try {return await Thumbnail(image,download).ConfigureAwait(false);}
            finally {ImageSlots.Release();}
        }
        static string DisplayName(Dictionary<string,Dictionary<string,string>> names,string type,string original) {
            var file=StripPng(original);
            var group=type=="character_skin"?"character":type;
            var direct=Lookup(names,group,original)??Lookup(names,group,file+".png")??Lookup(names,group,file);
            if(direct!=null)return direct;
            var pattern=type=="character_skin"?@"^role_(\d+)_(\d+)$":type=="emote"?@"^emote_(\d+)_([a-z0-9]+)$":
                type=="accessory"?@"^accessory_(\d+)$":null;
            if(pattern==null)return original;
            var match=Regex.Match(file,pattern,RegexOptions.IgnoreCase);
            if(!match.Success)return original;
            if(type=="accessory")return Lookup(names,group,match.Groups[1].Value)??original;
            var role=Lookup(names,"character",match.Groups[1].Value);
            var variant=Lookup(names,type=="emote"?"emote":"series",match.Groups[2].Value);
            return role!=null&&variant!=null?role+"・"+variant:original;
        }
        static string Lookup(Dictionary<string,Dictionary<string,string>> names,string group,string key) {
            Dictionary<string,string> values;
            string name;
            if(names==null||!names.TryGetValue(group,out values)||values==null||!values.TryGetValue(key,out name)||string.IsNullOrWhiteSpace(name))
                return null;
            name=Regex.Replace(name,@"\{Cus:Ipt,[^}]*PC=([^ }]+)[^}]*\}","$1");
            name=Regex.Replace(name,@"\{Cus:Ipt,[^}]+\}","").Trim();
            return name.Length==0||name.Equals("null",StringComparison.OrdinalIgnoreCase)||name.Equals("undefined",StringComparison.OrdinalIgnoreCase)?null:name;
        }
        bool LoadPackage(string appPath,string cacheRoot) {
            string region;
            try {region=PackageRegion(appPath);}
            catch(IOException) {return false;}
            catch(UnauthorizedAccessException) {return false;}
            catch(ArgumentException) {return false;}
            catch(NotSupportedException) {return false;}
            if(region==null)return false;
            directory=Path.Combine(cacheRoot,region);
            host=new Uri("https://"+(region=="cn"?"mc-wuwatappo":"wutheringwaves-wuwatappo")+".kurogames-global.com");
            webViewCache=new WebViewImageCache(region,host.Host);
            return true;
        }
        async Task<Dictionary<string,Dictionary<string,string>>> LoadNames() {
            if(!await package.Value.ConfigureAwait(false))return null;
            var language=host.Host.StartsWith("mc-",StringComparison.Ordinal)?"zh":locale;
            if(language==null)return null;
            var index=await LoadJson<DictionaryIndex>("dict-index.json",new Uri(host,"/app/json-host/dict_host.json"),
                json=>json!=null&&json.url!=null&&json.url.Count>0).ConfigureAwait(false);
            string address;
            Uri dictionary=null;
            if(index!=null&&index.url.TryGetValue(language,out address)&&Uri.TryCreate(host,address,out dictionary)&&
                (dictionary.Scheme!="https"||dictionary.Authority!=host.Authority||dictionary.UserInfo!=""||
                 dictionary.AbsolutePath!="/app/dict/"+language+".json"))dictionary=null;
            var words=await LoadJson<NameDictionary>("names-"+language+".json",dictionary,
                json=>json!=null&&(json.character!=null||json.emote!=null||json.accessory!=null)).ConfigureAwait(false);
            return words==null?null:new Dictionary<string,Dictionary<string,string>> {
                {"character",words.character},{"series",words.series},{"emote",words.emote},{"accessory",words.accessory}};
        }
        async Task<Catalog> LoadCatalog() {
            if(!await package.Value.ConfigureAwait(false))return null;
            var atlas=new Uri("https://api-"+host.Host+"/api/common/atlas");
            var assets=LoadJson<Dictionary<string,Dictionary<string,Asset>>>("appearance.json",new Uri(host,"/app/asset-json/appearance_asset.json"),
                json=>json!=null&&json.ContainsKey("character_skin_atlas"));
            var atlasData=LoadJson<AtlasResponse>("atlas.json",atlas,json=>json!=null&&json.code==0&&json.data!=null&&json.data.Length>0);
            await Task.WhenAll(assets,atlasData).ConfigureAwait(false);
            var items=atlasData.Result==null?new AtlasItem[0]:atlasData.Result.data;
            var entries=items.Where(item=>item!=null&&item.asset_id>0&&!string.IsNullOrEmpty(item.asset_name)&&
                new[]{"character_skin_atlas","accessory_atlas","emote_atlas"}.Contains(item.asset_type)).ToArray();
            return new Catalog {Assets=assets.Result,Atlas=entries
                .GroupBy(item=>Key(item.asset_type.Substring(0,item.asset_type.Length-6),item.asset_name))
                .Where(group=>group.Select(item=>item.asset_id).Distinct().Count()==1).ToDictionary(group=>group.Key,group=>group.First()),
                ById=entries.GroupBy(item=>item.asset_id)
                    .Where(group=>group.Select(item=>Key(item.asset_type,item.asset_name)).Distinct().Count()==1)
                    .ToDictionary(group=>group.Key,group=>group.First())};
        }
        static string PackageRegion(string path) {
            using(var file=File.OpenRead(path)) {
                var buffer=new byte[65536];
                int count;
                string tail="";
                while((count=file.Read(buffer,0,buffer.Length))>0) {
                    var text=tail+Encoding.ASCII.GetString(buffer,0,count);
                    if(text.Contains("com.kuro.wuwatappo.cn"))return "cn";
                    if(text.Contains("com.kuro.wuwatappo.global"))return "global";
                    tail=text.Substring(Math.Max(0,text.Length-24));
                }
            }
            return null;
        }
        async Task<T> LoadJson<T>(string name,Uri url,Func<T,bool> valid) where T:class {
            var path=Path.Combine(directory,name);
            T cached=null;
            try {
                var bytes=ReadFile(path,MaxJson);
                if(bytes!=null) {
                    var value=Json.Decode<T>(Encoding.UTF8.GetString(bytes));
                    if(valid(value))cached=value;
                }
                if(cached!=null&&File.GetLastWriteTimeUtc(path)>DateTime.UtcNow.AddDays(-1))return cached;
            } catch(Exception) { }
            if(url==null)return cached;
            try {
                var bytes=await downloadResource(url,MaxJson).ConfigureAwait(false);
                var value=Json.Decode<T>(Encoding.UTF8.GetString(bytes));
                if(valid(value)) {Save(path,bytes);return value;}
            } catch(Exception) { }
            return cached;
        }
        async Task<BitmapSource> Thumbnail(Uri url,bool download) {
            string key;
            using(var sha=SHA256.Create())key=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url.AbsoluteUri))).Replace("-","");
            var path=Path.Combine(directory,key+".png");
            if(!download) {
                var local=Decode(ReadFile(path,MaxPng));
                if(local!=null)return local;
            }
            var bytes=download?await downloadResource(url,MaxPng).ConfigureAwait(false):webViewCache.Read(url,MaxPng);
            var image=Decode(bytes);
            if(image!=null)Save(path,bytes);
            return image;
        }
        static BitmapSource Decode(byte[] bytes) {
            if(bytes==null||bytes.Length<24||BitConverter.ToUInt64(bytes,0)!=0x0A1A0A0D474E5089UL)return null;
            try {
                int width=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,16));
                int height=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,20));
                if(width<1||height<1||width>4096||height>4096)return null;
                using(var stream=new MemoryStream(bytes)) {
                    var image=new BitmapImage();
                    image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
                    if(width>=height)image.DecodePixelWidth=96;else image.DecodePixelHeight=96;
                    image.EndInit();image.Freeze();
                    return image;
                }
            } catch(Exception) {return null;}
        }
        static async Task<byte[]> Download(Uri url,int limit) {
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using(var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength>limit)throw new IOException("资源超出大小限制。");
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var output=new MemoryStream()) {
                    var buffer=new byte[8192];
                    int read;
                    while((read=await stream.ReadAsync(buffer,0,buffer.Length,timeout.Token).ConfigureAwait(false))>0) {
                        if(output.Length+read>limit)throw new IOException("资源超出大小限制。");
                        output.Write(buffer,0,read);
                    }
                    return output.ToArray();
                }
            }
        }
        static byte[] ReadFile(string path,int limit) {
            try {
                using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    if(file.Length<=0||file.Length>limit)return null;
                    using(var reader=new BinaryReader(file))return reader.ReadBytes((int)file.Length);
                }
            } catch(IOException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
        }
        static void Save(string path,byte[] bytes) {
            // Publish a complete cache file or keep the previous file if another viewer is writing.
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(temp,bytes);
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            } catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            finally {
                try {File.Delete(temp);}catch(IOException) { }catch(UnauthorizedAccessException) { }
            }
        }
    }
}
