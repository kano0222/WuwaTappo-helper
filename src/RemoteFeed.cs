using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal static class RemoteFeed {
        internal static async Task<string> Get(HttpMessageHandler handler,string url,string version,string mediaType,
            CancellationToken cancellation,Func<HttpResponseMessage,CancellationToken,Task> inspect=null) {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            using(var http=new HttpClient(handler))
            using(var request=new HttpRequestMessage(HttpMethod.Get,url)) {
                deadline.CancelAfter(8000);
                request.Headers.UserAgent.ParseAdd("WuwaTappoHelper/"+version);
                request.Headers.Accept.ParseAdd(mediaType);
                using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false)) {
                    if(inspect!=null)await inspect(response,deadline.Token).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    return await ReadBody(response,deadline.Token).ConfigureAwait(false);
                }
            }
        }

        internal static async Task<string> ReadBody(HttpResponseMessage response,CancellationToken token,int maximum=262144) {
            if(response.Content==null)return "";
            if(response.Content.Headers.ContentLength>maximum)throw new InvalidOperationException("版本信息过大");
            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(var output=new MemoryStream()) {
                var buffer=new byte[8192];
                int count;
                while((count=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0) {
                    if(output.Length+count>maximum)throw new InvalidOperationException("版本信息过大");
                    output.Write(buffer,0,count);
                }
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }
    }
}
