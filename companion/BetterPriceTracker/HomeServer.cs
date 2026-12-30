// Optional always-on recorder on the home network. The server is Home Ledger, a
// separate program whose README describes the API. This client merges its data
// into the local archives, so it can carry on alone whenever the server is off.
// Replies pass the same numeric checks as local archives before they are used.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Json=System.Collections.Generic.Dictionary<string,object>;

static partial class Recorder {
    // These belong to the protocol. Home Ledger has them in internal/server/api.go
    // and internal/archive/daily.go.
    const int ServerPort=8471, ServerProtocol=3, ServerDailyMark=0x31444C48;
    const string ServerRefusal="Home Ledger: ";
    static string ServerHeader {get{return "Home Ledger prices of "+Key+" / Data by Umbral Market https://umbralmarket.com/forever";}}

    // Home Ledger sends an hour as one line. Both sides compare hashes of it.
    static string RecordHash(long hour,Snapshot snap){
        return LineHash("P.umbral("+hour+","+(snap.full?"1":"0")+",{",snap.Pack(),"})");
    }
    // Hash in small pieces. A month of complete lines would double the memory use.
    static string LineHash(params string[] parts){
        var buf=new byte[16384];
        using(var sha=SHA256.Create()){
            foreach(string part in parts)
                for(int i=0;i<part.Length;i+=buf.Length)
                    sha.TransformBlock(buf,0,Encoding.ASCII.GetBytes(part,i,Math.Min(buf.Length,part.Length-i),buf,0),null,0);
            sha.TransformFinalBlock(buf,0,0);
            return BitConverter.ToString(sha.Hash,0,8).Replace("-","").ToLowerInvariant();
        }
    }
    // Go direct only when the server is failing and its data is this old.
    const int ServerStaleHours=3, ProbeSeconds=300;
    static string ServerFile {get{return Path.Combine(Home,"Server.txt");}}
    static string SyncFile {get{return Path.Combine(Root,"ServerSync.txt");}}
    static volatile string serverUrl,serverNote="";
    static string ServerLine {get{return serverNote==""?"":serverNote+"\r\n";}}
    static long nextProbe;
    static bool serverPricesFailed,serverSalesFailed;
    static string pulledPrices,pulledDaily,pulledArchive,pulledSales,pulledPast;

    static void ForgetServer(){
        pulledPrices=pulledDaily=pulledArchive=pulledSales=pulledPast=null;
        nextProbe=0;
    }
    // Accepts a bare name or address, or a complete http(s) address without a path.
    static string ServerAddress(string text){
        text=text.Trim().TrimEnd('/');
        if(text.Length==0)return null;
        bool bare=text.IndexOf("://",StringComparison.Ordinal)<0;
        Uri uri;
        Require(Uri.TryCreate(bare?"http://"+text:text,UriKind.Absolute,out uri) &&
            (uri.Scheme==Uri.UriSchemeHttp || uri.Scheme==Uri.UriSchemeHttps) && uri.Host.Length>0 &&
            uri.PathAndQuery=="/" && uri.Fragment=="" && uri.UserInfo=="",
            "Enter the home server's name or IP address, for example 192.168.1.20");
        if(bare && uri.IsDefaultPort && !text.EndsWith(":80",StringComparison.Ordinal))
            uri=new UriBuilder(uri){Port=ServerPort}.Uri;
        return uri.GetLeftPart(UriPartial.Authority);
    }
    static void LoadServer(){
        serverUrl=null;serverNote="";ForgetServer();
        try{
            if(!File.Exists(ServerFile))return;
            NoLink(ServerFile);
            serverUrl=ServerAddress(File.ReadAllText(ServerFile));
            if(serverUrl!=null)serverNote="Home server  /  "+serverUrl;
        }catch(Exception ex){serverNote="Home server address ignored. "+ex.Message;}
    }
    static void ServerCall(string address,string method,string path,string body,int timeout,Action<Stream> read){
        var request=(HttpWebRequest)WebRequest.Create(address+"/v1/"+Key+path);
        request.Proxy=null; // A Windows proxy cannot be expected to reach the home network.
        request.Method=method;
        request.UserAgent="Darnast-BetterPriceTracker/"+HomeVersion;
        request.AutomaticDecompression=DecompressionMethods.GZip;
        request.AllowAutoRedirect=false;
        request.Timeout=timeout;request.ReadWriteTimeout=60000;
        try{
            if(body!=null){
                byte[] data=Encoding.ASCII.GetBytes(body);
                request.ContentType="text/plain";request.ContentLength=data.Length;
                using(var stream=request.GetRequestStream())stream.Write(data,0,data.Length);
            }
            using(var response=(HttpWebResponse)request.GetResponse()){
                Require(response.StatusCode==HttpStatusCode.OK,"Unexpected reply. Check the address.");
                using(var stream=response.GetResponseStream())read(stream);
            }
        }catch(WebException ex){
            var reply=ex.Response as HttpWebResponse;
            if(reply==null)throw;
            using(reply)using(var stream=reply.GetResponseStream()){
                // The server explains a refusal in one short line of plain text.
                string reason=Encoding.UTF8.GetString(ReadBytes(stream,1000));
                throw new InvalidDataException(reason.StartsWith(ServerRefusal,StringComparison.Ordinal)?reason.Substring(ServerRefusal.Length).Trim():
                    "Unexpected reply "+(int)reply.StatusCode+". Check the address.");
            }
        }
    }
    static byte[] ReadBytes(Stream stream,int max){
        using(var copy=new MemoryStream()){
            var buf=new byte[16384];int n;
            while((n=stream.Read(buf,0,buf.Length))>0){
                Require(copy.Length+n<=max,"Home server reply too large.");
                copy.Write(buf,0,n);
            }
            return copy.ToArray();
        }
    }
    static Json ReadInfo(string address){
        Json d=null;
        ServerCall(address,"GET","/status",null,5000,delegate(Stream s){
            d=new JavaScriptSerializer{RecursionLimit=8}.DeserializeObject(Encoding.UTF8.GetString(ReadBytes(s,65536))) as Json;
        });
        Require(d!=null && d.ContainsKey("protocol") && Number(d["protocol"])==ServerProtocol && (string)d["market"]==Key,
            "This server needs a matching recorder version.");
        foreach(string name in new[]{"prices","daily","archive","sales"})Require(d[name] is string,"Invalid home server status.");
        return d;
    }
    static void ServerProblem(Exception ex){
        serverNote="Home server unavailable, using direct downloads  /  "+serverUrl+"  /  "+ex.Message;
    }
    // Null means that this check should use the providers directly.
    static Json ServerInfo(){
        nextProbe=Now+ProbeSeconds;
        string address=serverUrl;
        if(address==null)return null;
        for(int attempt=0;;attempt++){
            try{return ReadInfo(address);}
            catch(Exception ex){
                // Forgive one lost connection, such as Wi-Fi waking up.
                if(attempt==0 && ex is WebException && !Stop.WaitOne(1500))continue;
                ServerProblem(ex);
                return null;
            }
        }
    }
    static string PriceNews(Json info){
        return (string)info["prices"]+(info["pricesFailed"] is bool && (bool)info["pricesFailed"]?" failed":"");
    }
    // A cheap question between hourly checks. True when prices need a new sync.
    static bool ServerNews(){
        var info=ServerInfo();
        if(info==null)return false;
        if((string)info["sales"]!=pulledSales)nextDemand=0;
        return PriceNews(info)!=pulledPrices || (string)info["daily"]!=pulledDaily || (string)info["archive"]!=pulledArchive;
    }
    static bool PullPrices(){
        var info=ServerInfo();
        if(info==null)return false;
        string address=serverUrl;
        try{
            string prices=PriceNews(info),day=(string)info["daily"],old=(string)info["archive"];
            serverPricesFailed=prices.EndsWith(" failed",StringComparison.Ordinal);
            // Both PCs normally share one public address and its request limits.
            long retry=Number(info["marketRetry"]);
            if(retry>Now && retry<Now+7*86400)
                File.WriteAllText(Path.Combine(Root,"MarketRetryAfter.txt"),retry.ToString(Numbers));
            if(prices!=pulledPrices && (string)info["prices"]!="")PullHours(address);
            pulledPrices=prices;
            if(old!=pulledArchive && old!="")PullArchive(address);
            pulledArchive=old;
            if(day!=pulledDaily && day!="")PullDaily(address);
            pulledDaily=day;
            serverNote="Home server  /  "+serverUrl+"  /  checked "+DateTime.Now.ToString("dd MMM HH:mm");
            return true;
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){
            nextProbe=Now+1800;
            ServerProblem(ex);
            return false;
        }
    }
    // Send the hash of each hour we hold. The server returns only the others.
    // ServerSync.txt remembers which server version went into a merged hour,
    // and applies only while the local hour is still exactly as merged.
    static void PullHours(string address){
        var saved=new Dictionary<long,string[]>();
        if(File.Exists(SyncFile)){
            NoLink(SyncFile);
            foreach(string line in File.ReadLines(SyncFile)){
                var m=Regex.Match(line,@"\A([0-9]{1,9}) ([0-9a-f]{16}) ([0-9a-f]{16})\z");
                if(m.Success)saved[long.Parse(m.Groups[1].Value)]=new[]{m.Groups[2].Value,m.Groups[3].Value};
            }
        }
        var merged=new Dictionary<long,string>();
        var ask=new StringBuilder();
        foreach(var row in rows){
            string hash=RecordHash(row.Key,row.Value);
            string[] seen;
            if(saved.TryGetValue(row.Key,out seen) && seen[1]==hash)merged[row.Key]=hash=seen[0];
            ask.Append(row.Key).Append(' ').Append(hash).Append('\n');
        }
        ServerCall(address,"POST","/prices",ask.ToString(),60000,delegate(Stream s){
            using(var reader=new StreamReader(s,Encoding.ASCII)){
                Require(reader.ReadLine()==ServerHeader,"Unexpected home server archive.");
                string line;
                while((line=reader.ReadLine())!=null && line!="END"){
                    if(Stop.WaitOne(0))throw new OperationCanceledException();
                    long now=Hour;
                    Match m=Record.Match(line);
                    Require(m.Success,"Damaged home server archive.");
                    long hour=long.Parse(m.Groups[1].Value);
                    Require(hour<=now,"The home server clock is ahead of this PC.");
                    var snap=new Snapshot{full=m.Groups[2].Value=="1",packed=m.Groups[3].Value};
                    ValidateBuckets(snap.packed,true);
                    if(hour<=now-ActiveHours)continue; // PullArchive collects older hours.
                    MergeHour(hour,snap);
                    merged[hour]=LineHash(line);
                }
                Require(line=="END","Incomplete home server reply.");
            }
        });
        Save();
        var text=new StringBuilder();
        foreach(var pair in merged)
            text.Append(pair.Key).Append(' ').Append(pair.Value).Append(' ').Append(RecordHash(pair.Key,rows[pair.Key])).Append('\n');
        File.WriteAllText(SyncFile+".tmp",text.ToString(),Encoding.ASCII);
        ReplaceFile(SyncFile);
    }
    // Keep every known price and quantity. A full scan wins over a recovered row.
    static void MergeHour(long hour,Snapshot remote){
        Snapshot local;
        if(!rows.TryGetValue(hour,out local)){rows[hour]=remote;dirty=true;return;}
        bool mine=local.full || !remote.full;
        Snapshot best=mine?local:remote,other=mine?remote:local;
        bool changed=!mine;
        var prices=best.Unpack();
        foreach(var pair in other.Unpack()){
            bool known=prices.ContainsKey(pair.Key);
            if(!known)prices.Add(pair.Key,pair.Value);
            long? units=other.Units(pair.Key);
            if(units.HasValue && !best.Units(pair.Key).HasValue)best.SetUnits(pair.Key,units);
            else if(known)continue;
            best.packed=null;changed=true;
        }
        best.Compact();other.Compact();
        if(!changed)return;
        rows[hour]=best;dirty=true;
    }
    // Hours that left the active archive while this PC was off for weeks.
    static void PullArchive(string address){
        long now=Hour,first=FirstHour(now);
        var missing=new List<long>();
        ServerCall(address,"GET","/archive",null,15000,delegate(Stream s){
            foreach(string line in Encoding.ASCII.GetString(ReadBytes(s,1000000)).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)){
                long h=long.Parse(line);
                if(h>=first && h<=now-ActiveHours && !File.Exists(ColdFile(h)))missing.Add(h);
            }
        });
        foreach(long hour in missing){
            if(Stop.WaitOne(0))throw new OperationCanceledException();
            long h=hour;
            var snap=new Snapshot();
            var prices=snap.Unpack();
            ServerCall(address,"GET","/archive/"+h,null,30000,delegate(Stream s){
                ReadCold(s,h,delegate(int id,long price,long units,bool full){
                    prices.Add(id,price);
                    if(units>=0)snap.SetUnits(id,units);
                    snap.full=full;
                });
            });
            Require(prices.Count>0,"Empty hour in the home server archive.");
            StoreCold(h,snap);
            profiles=null; // Rebuild the heatmap with the recovered weeks.
        }
    }
    static void PullDaily(string address){
        DailyBook next=null;
        ServerCall(address,"GET","/daily",null,30000,delegate(Stream s){
            next=ParseDailyBook(new MemoryStream(ReadBytes(s,16000000)),ServerDailyMark,Hour);
        });
        if(next==null || (daily!=null && daily.last>next.last))return;
        // Completed days never change. Fill the ones only this PC recorded.
        if(daily!=null){
            int shift=(int)(next.last-daily.last);
            foreach(var pair in daily.prices){
                long[] row;
                bool known=next.prices.TryGetValue(pair.Key,out row);
                if(!known)row=new long[DailyDays];
                for(int i=shift;i<DailyDays;i++)if(row[i-shift]==0)row[i-shift]=pair.Value[i];
                if(!known && next.prices.Count<DailyItemLimit && Array.Exists(row,x=>x>0))next.prices.Add(pair.Key,row);
            }
        }
        next.Pack();
        StoreDaily(next);
        lock(exportGate)daily=next;
        DailyStatus=DailySummary();
    }
    static bool PullSales(Book b){
        var info=ServerInfo();
        if(info==null)return false;
        try{
            serverSalesFailed=info["salesFailed"] is bool && (bool)info["salesFailed"];
            string stamp=(string)info["sales"];
            if(stamp!=pulledSales && stamp!=""){
                Book other=null;
                ServerCall(serverUrl,"GET","/sales",null,30000,delegate(Stream s){other=ParseBook(s,Hour);});
                MergeSales(b,other);
                StoreBook(b);
            }
            pulledSales=stamp;
            // Older servers do not have it.
            object value;
            string past=info.TryGetValue("pastSales",out value)?value as string:null;
            if(!String.IsNullOrEmpty(past) && past!=pulledPast){
                Book other=null;
                ServerCall(serverUrl,"GET","/sales/past",null,30000,delegate(Stream s){other=ParseBook(s,Hour);});
                foreach(var row in other.market){
                    string mine;
                    b.market[row.Key]=b.market.TryGetValue(row.Key,out mine)?FillSales(mine,row.Value):row.Value;
                }
                StoreBook(b);
            }
            pulledPast=past;
            return true;
        }catch(Exception ex){ServerProblem(ex);return false;}
    }
    // Hours from before the server was installed. They only have profession items,
    // so they never replace an hour that this PC recorded.
    static string FillSales(string mine,string past){
        string[] rows=mine.Split(';'),more=past.Split(';');
        for(int i=0;i<64;i++){
            var row=new StringBuilder(rows[i]);
            foreach(string pair in more[i].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))
                if(rows[i].IndexOf(","+pair.Substring(0,pair.IndexOf(':')+1),StringComparison.Ordinal)<0)row.Append(pair).Append(',');
            rows[i]=row.ToString();
        }
        return string.Join(";",rows);
    }
    // The server has whole markets only. Item details stay as this PC found them.
    // Leave b.polled alone. A failing server must not use up the direct budget.
    static void MergeSales(Book b,Book other){
        foreach(var row in other.market)b.market[row.Key]=row.Value;
        b.overview=Math.Max(b.overview,other.overview);
        b.retry=Math.Max(b.retry,other.retry);
    }

    static string TestServer(string address){
        try{
            var info=ReadInfo(address);
            long latest=Number(info["latest"]);
            return "Connected to "+address+"\r\n"+Label+"  /  "+
                (latest>0?"latest full snapshot "+Local(latest):"no snapshot yet");
        }catch(Exception ex){return "Could not use "+address+"\r\n"+ex.Message;}
    }
    static void EditServer(){
        using(var f=new Form{Icon=BookIcon,Text=Title+" - Home server",ClientSize=new Size(480,236),
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
            StartPosition=FormStartPosition.CenterScreen,AutoScaleMode=AutoScaleMode.Font}){
            var help=new Label{Left=18,Top=16,Width=444,Height=66,
                Text="Read prices and sales from your own always-on recorder. When it cannot be reached, this PC downloads directly as before.\r\nThis PC still looks up its own priority items. Leave the address blank to turn this off."};
            var label=new Label{Left=18,Top=88,Width=444,Height=18,Text="Name or IP address, for example 192.168.1.20"};
            var box=new TextBox{Left=18,Top=108,Width=338,Text=serverUrl??"",AccessibleName="Home server address"};
            var test=new Button{Left=366,Top=106,Width=96,Height=26,Text="Test"};
            var result=new Label{Left=18,Top=142,Width=444,Height=46,UseMnemonic=false};
            var save=new Button{Left=254,Top=194,Width=100,Height=30,Text="Save"};
            var cancel=new Button{Left=362,Top=194,Width=100,Height=30,Text="Cancel",DialogResult=DialogResult.Cancel};
            f.Controls.AddRange(new Control[]{help,label,box,test,result,save,cancel});
            f.AcceptButton=save;f.CancelButton=cancel;
            test.Click+=async delegate{
                test.Enabled=false;result.Text="Connecting...";
                string text=box.Text,message;
                try{
                    string address=ServerAddress(text);
                    message=address==null?"Enter an address first.":await Task.Run(()=>TestServer(address));
                }catch(Exception ex){message=ex.Message;}
                if(f.IsDisposed)return;
                result.Text=message;test.Enabled=true;
            };
            save.Click+=delegate{
                try{
                    string address=ServerAddress(box.Text);
                    if(address==null)File.Delete(ServerFile);
                    else{File.WriteAllText(ServerFile+".tmp",address);ReplaceFile(ServerFile);}
                    LoadServer();
                    f.DialogResult=DialogResult.OK;
                }catch(Exception ex){MessageBox.Show(f,ex.Message,Title);}
            };
            f.ShowDialog();
        }
    }
}
