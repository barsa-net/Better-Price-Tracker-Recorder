// Synthetic Auction House replies, and a home server on this PC that sends them. The
// tests never contact a provider.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// One item in every hour from the day First to the hour Top. Its price tells the source.
sealed class FakeMarket {
    public string Key="eu-2-111";
    public long First,Top;
    public int Price;
    public readonly Dictionary<string,string> Other=new Dictionary<string,string>(); // By path, null = missing.
    public readonly List<string> Asked=new List<string>();

    public static string Date(long day){
        return DateTimeOffset.FromUnixTimeSeconds(day*86400).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    string Scan(long hour){
        return "\"t\":"+(hour*3600000+900000)+",\"dt\":3600000,\"items\":{\"13463\":[["+Price+",5000,500,3,8,7]]}";
    }
    const string Fields=",\"f\":[\"ask\",\"ask2\",\"listed\",\"depth5\",\"sold\",\"sure\"],\"tf\":[\"price\",\"units\",\"sure\"]";
    public string Day(long day,long from,long to,bool complete){
        var hours=new List<string>();
        for(long h=from;h<=to;h++)hours.Add("\n{"+Scan(h)+"}");
        return "{\"key\":\""+Key+"\",\"day\":\""+Date(day)+"\",\"complete\":"+(complete?"true":"false")+Fields+
            ",\"hours\":["+string.Join(",",hours)+"\n]}\n";
    }
    // What a request gets, null = 404.
    public string Reply(string path){
        lock(Asked)Asked.Add(path);
        string other;
        if(Other.TryGetValue(path,out other))return other;
        if(path=="/latest")
            return "{\"key\":\""+Key+"\","+Scan(Top)+Fields+",\"days\":{\"first\":\""+Date(First)+"\",\"last\":\""+Date(Top/24)+"\"},\"book\":{}}";
        for(long day=First;day<=Top/24;day++)
            if(path=="/day/"+Date(day))return Day(day,day*24,Math.Min(Top,day*24+23),day<Top/24);
        return null;
    }
    public int Count(string path){
        lock(Asked)return Asked.FindAll(x=>x.StartsWith(path,StringComparison.Ordinal)).Count;
    }
}

// Like Home Ledger: packed replies with a tag, 304 for a known tag and a reason for a refusal.
sealed class FakeServer : IDisposable {
    readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
    readonly FakeMarket market;
    public volatile string Refusal="Home Ledger: Not recorded yet.";
    public volatile bool StopAfterNext;
    public volatile int Unchanged; // Replies with 304.
    public string Url {get{return "http://127.0.0.1:"+port;}}
    readonly int port;
    public FakeServer(FakeMarket market){
        this.market=market;
        listener.Start();
        port=((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(Run){IsBackground=true}.Start();
    }
    public void Dispose(){listener.Stop();}
    void Run(){
        for(;;){
            try{
                using(var client=listener.AcceptTcpClient())
                using(var stream=client.GetStream()){
                    if(StopAfterNext)listener.Stop();
                    Answer(stream);
                }
            }catch(IOException){}
            catch(SocketException){return;}
            catch(InvalidOperationException){return;} // Stopped.
        }
    }
    void Answer(Stream stream){
        var reader=new StreamReader(stream,Encoding.ASCII);
        string path=reader.ReadLine().Split(' ')[1],tag="",line;
        while(!String.IsNullOrEmpty(line=reader.ReadLine()))
            if(line.StartsWith("If-None-Match:",StringComparison.OrdinalIgnoreCase))tag=line.Substring(14).Trim();
        string prefix="/api/m/"+market.Key;
        string text=path.StartsWith(prefix,StringComparison.Ordinal)?market.Reply(path.Substring(prefix.Length)):null;
        string head;
        byte[] body=new byte[0];
        if(text==null){
            body=Encoding.UTF8.GetBytes(Refusal);
            head="404 Not Found\r\nContent-Type: text/plain";
        }else{
            string next;
            using(var sha=SHA256.Create())next="\""+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","")+"\"";
            if(tag==next){Unchanged++;head="304 Not Modified";}
            else{
                using(var packed=new MemoryStream()){
                    using(var gzip=new GZipStream(packed,CompressionMode.Compress)){
                        var bytes=Encoding.UTF8.GetBytes(text);
                        gzip.Write(bytes,0,bytes.Length);
                    }
                    body=packed.ToArray();
                }
                head="200 OK\r\nContent-Type: application/json\r\nContent-Encoding: gzip";
            }
            head+="\r\nETag: "+next;
        }
        var start=Encoding.ASCII.GetBytes("HTTP/1.1 "+head+(head.StartsWith("304")?"":"\r\nContent-Length: "+body.Length)+"\r\nConnection: close\r\n\r\n");
        stream.Write(start,0,start.Length);
        stream.Write(body,0,body.Length);
    }
}
