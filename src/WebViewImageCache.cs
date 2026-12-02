using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Tappo {
    // Read only the official atlas PNG bodies from the pet's Chromium block-file HTTP cache.
    internal sealed class WebViewImageCache {
        const int HeaderSize=8192, EntrySize=256, KeyOffset=96;
        sealed class Entry {internal uint Address;internal int Size;internal long Created;}
        readonly string directory;
        readonly string imagePrefix;
        readonly Lazy<Dictionary<string,Entry>> entries;
        static readonly Regex Version=new Regex(@"(?:^|[?&])(v=[0-9]+)(?:&|$)");
        internal WebViewImageCache(string region,string host) {
            directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "com.kuro.wuwatappo."+region,@"EBWebView\Default\Cache\Cache_Data");
            imagePrefix="https://"+host+"/";
            entries=new Lazy<Dictionary<string,Entry>>(ReadEntries);
        }
        internal byte[] Read(Uri url,int limit) {
            try {
                Entry entry;
                if(!entries.Value.TryGetValue(Key(url),out entry)||entry.Size>limit)return null;
                var address=entry.Address;
                if((address&0x80000000)==0)return null;
                var type=(address>>28)&7;
                var blockSize=type==2?256:type==3?1024:type==4?4096:0;
                if(type!=0&&(blockSize==0||entry.Size>blockSize*(1+((address>>24)&3))))return null;
                var file=type==0?"f_"+(address&0x0FFFFFFF).ToString("x6"):"data_"+((address>>16)&255);
                using(var stream=Open(file)) {
                    stream.Position=type==0?0:HeaderSize+blockSize*(address&65535);
                    using(var reader=new BinaryReader(stream))return reader.ReadBytes(entry.Size);
                }
            } catch(IOException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
        }
        static string Key(Uri url) {
            return url.AbsolutePath+"?"+Version.Match(url.Query).Groups[1].Value;
        }
        FileStream Open(string name) {
            return File.Open(Path.Combine(directory,name),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        }
        Dictionary<string,Entry> ReadEntries() {
            var found=new Dictionary<string,Entry>(StringComparer.Ordinal);
            foreach(var path in Directory.EnumerateFiles(directory,"data_*").Where(path=>Regex.IsMatch(Path.GetFileName(path),@"^data_\d+$"))) {
                try {
                    using(var stream=Open(Path.GetFileName(path)))
                    using(var reader=new BinaryReader(stream)) {
                        if(stream.Length<HeaderSize||stream.Length>HeaderSize+EntrySize*65536||reader.ReadUInt32()!=0xC104CAC3||
                            reader.ReadUInt32()!=0x20000)continue;
                        stream.Position=12;
                        if(reader.ReadInt32()!=EntrySize)continue;
                        stream.Position=HeaderSize;
                        var blocks=reader.ReadBytes((int)(stream.Length-HeaderSize));
                        for(int offset=0;offset+EntrySize<=blocks.Length;offset+=EntrySize) {
                            var size=BitConverter.ToInt32(blocks,offset+44);
                            var keyLength=BitConverter.ToInt32(blocks,offset+32);
                            if(size<=0||BitConverter.ToInt32(blocks,offset+20)!=0||keyLength<=0||keyLength>=4*EntrySize-KeyOffset||
                                offset+KeyOffset+keyLength>=blocks.Length||blocks[offset+KeyOffset+keyLength]!=0)continue;
                            var key=Encoding.ASCII.GetString(blocks,offset+KeyOffset,keyLength);
                            var start=key.LastIndexOf(imagePrefix,StringComparison.Ordinal);
                            Uri uri;
                            if(start<0||!Uri.TryCreate(key.Substring(start),UriKind.Absolute,out uri)||
                                !Regex.IsMatch(uri.AbsolutePath,@"^/(character|accessory|emote)_atlas/[a-zA-Z0-9_.-]+\.png$"))continue;
                            var imageKey=Key(uri);
                            var created=BitConverter.ToInt64(blocks,offset+24);
                            Entry previous;
                            if(!found.TryGetValue(imageKey,out previous)||previous.Created<created)
                                found[imageKey]=new Entry {Created=created,Address=BitConverter.ToUInt32(blocks,offset+60),Size=size};
                        }
                    }
                } catch(IOException) { }
                catch(UnauthorizedAccessException) { }
            }
            return found;
        }
    }
}
