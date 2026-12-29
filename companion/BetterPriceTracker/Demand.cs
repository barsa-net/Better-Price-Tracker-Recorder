// Sales from https://auctionhouse.tk.gg/data/ are inferred, per snapshot ending hour.
// Independent of Umbral price recovery, with its own archive and retry timer.
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using System.Windows.Forms;
using Json=System.Collections.Generic.Dictionary<string,object>;

static partial class Recorder {
    static string SalesKey {get{return Region+"-2-"+House;}}
    static string SalesUrl {get{return "https://auctionhouse.tk.gg/api/m/"+SalesKey;}}
    static string DetailFile {get{return Path.Combine(Cold,"Demand"+House+"-v2.csv.gz");}}
    static string SalesStatus {get{return Path.Combine(Root,"DemandStatus.txt");}}
    static volatile string DemandReport="Sales  /  Starting auctionhouse.tk.gg\r\n";
    static volatile bool demandWarning;
    static long nextDemand;
    struct Flow {
        public long sold,sure,listed; // -1 = absent
    }
    class Detail {
        public long through;
        public SortedDictionary<long,Flow> points=new SortedDictionary<long,Flow>();
    }
    class Book {
        public long overview, polled, retry;
        public Dictionary<int,Detail> items=new Dictionary<int,Detail>();
        public SortedDictionary<long,string> market=new SortedDictionary<long,string>();
    }
    static Json SalesJson(string text) {
        var d=(Json)new JavaScriptSerializer{MaxJsonLength=16000000,RecursionLimit=20}.DeserializeObject(text);
        var house=(Json)d["house"];
        // TK reads every market under Blizzard ruleset 2. Only grp identifies
        // the actual realm type. Older responses may omit these extra fields.
        Require((string)house["key"]==SalesKey && Number(house["house"])==House &&
            (string)house["region"]==Region && (string)house["faction"]==Faction &&
            (!house.ContainsKey("ruleset") || Number(house["ruleset"])==2) &&
            (!house.ContainsKey("grp") || Number(house["grp"])==selectedMarket.Group),"Unexpected sales market.");
        return d;
    }
    static long SaleHour(long ms,long now) {
        long h=ms/3600000;
        Require(h<=now && h>=now-ActiveHours-48,"Invalid sales timestamp.");
        return h;
    }
    static string Overview(Json d,long now,out long hour) {
        hour=SaleHour(Number(d["t"]),now);
        Require(Number(d["hours"])>0,"No sales snapshot.");
        var buckets=new StringBuilder[64];
        for(int i=0;i<64;i++)buckets[i]=new StringBuilder(",");
        var ids=new HashSet<long>();
        foreach(Json item in (object[])d["items"]) {
            long id=Number(item["id"]);
            var v=(object[])item["v"];
            Require(id>0 && id<=10000000 && ids.Add(id) && v.Length>0 && v.Length<=24,"Invalid overview row.");
            // Only the final element has an explicit timestamp. Never substitute sure24.
            long? sold=Quantity(v[v.Length-1]);
            if(sold.HasValue)buckets[id%64].Append(id).Append(':').Append(sold.Value).Append(',');
        }
        Require(ids.Count>0,"No market items.");
        return string.Join<StringBuilder>(";",buckets);
    }
    static Detail ParseDetail(Json d,int id,long now,long latest,Detail previous) {
        Require(Number(((Json)d["item"])["id"])==id,"Wrong sales item.");
        var method=d["method"] as Json;
        Require(method!=null && Number(method["v"])==2,"Unsupported sales method.");
        long since=Number(method["since"]);
        long through=SaleHour(Number(((Json)d["house"])["snapshot"]),now);
        Require(through>=latest && through>=previous.through,"Sales history is behind the market.");
        var series=(Json)d["series"];
        var t=(object[])series["t"]; var s=(object[])series["sold"];
        var q=(object[])series["listed"]; var u=(object[])series["sure"];
        Require(t.Length<=720 && t.Length==s.Length && t.Length==q.Length && t.Length==u.Length,"Misaligned sales series.");
        var add=new Detail{through=through};
        long last=0;
        for(int i=0;i<t.Length;i++) {
            long ms=Number(t[i]), h=SaleHour(ms,now);
            Require(h<=through && ms>last,"Unordered sales history.");
            long? sold=Quantity(s[i]),sure=Quantity(u[i]),listed=Quantity(q[i]);
            Require(!sure.HasValue || (sold.HasValue && sure.Value<=sold.Value),"Inconsistent sales evidence.");
            // Exclude intervals crossing a gap, even if the provider supplied a multi-hour total.
            bool gap=last>0 && (h!=last/3600000+1 || ms-last>5400000 || ms-last<1800000);
            last=ms;
            if(ms<since)continue;
            if(gap || !sold.HasValue)sold=sure=null;
            // The first point of a short refresh lacks its previous timestamp.
            // Do not overwrite a known gap just because it is now at the edge.
            if(i==0 && sold.HasValue && previous.points.ContainsKey(h) && previous.points[h].sold<0)continue;
            add.points[h]=new Flow{sold=sold??-1,sure=sure??-1,listed=listed??-1};
        }
        foreach(var p in previous.points)if(!add.points.ContainsKey(p.Key))add.points.Add(p.Key,p.Value);
        return add;
    }
    static void ReplaceFile(string path) {
        if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
    }
    static void StoreBook(Book b) {
        CheckFolder();
        using(var gz=new GZipStream(File.Create(DetailFile+".tmp"),CompressionLevel.Fastest))
        using(var w=new StreamWriter(gz,Encoding.ASCII)) {
            w.WriteLine(Key+"-v2,"+b.overview+","+b.polled+","+b.retry);
            foreach(var row in b.market)w.WriteLine("M,"+row.Key+","+row.Value);
            foreach(var e in b.items) {
                w.WriteLine("I,"+e.Key+","+e.Value.through);
                foreach(var p in e.Value.points) {
                    Flow v=p.Value;
                    w.WriteLine(p.Key+","+v.sold+","+v.sure+","+v.listed);
                }
            }
            w.WriteLine("END");
        }
        ReplaceFile(DetailFile);
    }
    static Book ReadBook(long now) {
        if(!File.Exists(DetailFile))return new Book();
        CheckFolder();
        Require((File.GetAttributes(DetailFile)&FileAttributes.ReparsePoint)==0,"Linked sales history.");
        using(var gz=new GZipStream(File.OpenRead(DetailFile),CompressionMode.Decompress))
            return ParseBook(gz,now);
    }
    static Book ParseBook(Stream text,long now) {
        var b=new Book();
        long first=FirstHour(now);
        using(var r=new StreamReader(text,Encoding.ASCII)) {
            string[] meta=r.ReadLine().Split(',');
            Require(meta.Length==4 && meta[0]==Key+"-v2","Unrecognized demand archive.");
            b.overview=long.Parse(meta[1]);b.polled=long.Parse(meta[2]);b.retry=long.Parse(meta[3]);
            Require(b.overview>=0 && b.overview<=now && b.polled<(now+1)*3600,"Future sales data. Check PC time.");
            string line; Detail a=null;
            while((line=r.ReadLine())!=null && line!="END") {
                if(line.StartsWith("M,")) {
                    int end=line.IndexOf(',',2);
                    long h=long.Parse(line.Substring(2,end-2));
                    if(h<=now-720)continue;
                    string value=line.Substring(end+1);
                    Require(h<=now && Regex.IsMatch(value,@"\A[0-9,:;]+\z") && value.Split(';').Length==64,"Corrupt sales row.");
                    ValidateBuckets(value,false);b.market.Add(h,value);continue;
                }
                string[] f=line.Split(',');
                if(f[0]=="I") {
                    int id=int.Parse(f[1]);long checkedAt=long.Parse(f[2]);
                    Require(id>0 && id<=10000000 && checkedAt<=now,"Invalid sales ID or time.");
                    a=new Detail{through=checkedAt};
                    if(checkedAt>=first)b.items.Add(id,a);
                } else {
                    long h=long.Parse(f[0]);
                    if(h<first)continue;
                    long sold=long.Parse(f[1]),sure=long.Parse(f[2]),q=long.Parse(f[3]);
                    Require(a!=null && h<=a.through && h<=now && sold>=-1 && sure>=-1 && sure<=sold && q>=-1 && sold<=99999999999 && q<=99999999999,"Bad sales archive.");
                    a.points.Add(h,new Flow{sold=sold,sure=sure,listed=q});
                }
            }
            Require(line=="END","Truncated sales history.");
        }
        return b;
    }
    static List<int> SalesPriorities() {
        int skipped;
        var ids=Watch(out skipped);
        var first=new List<int>();
        foreach(int id in new[]{13512,13510,13511,13454,13444,13452,13513})
            if(ids.Remove(id))first.Add(id);
        first.AddRange(ids);
        return first;
    }
    static void SalesMessage(Book b,string msg,bool warning) {
        string date=b.overview>0?Local(b.overview):"pending";
        string line="Sales  /  "+date+"  /  "+msg+"\r\n";
        DemandReport=line;
        demandWarning=warning;
        try{File.WriteAllText(SalesStatus,Title+" "+Release+"   /   "+Label+"   /   "+DateTime.Now.ToString("dd MMM HH:mm:ss")+
            "\r\n"+line+"Inferred units by auctionhouse.tk.gg. Use /reload after sync.\r\n",Encoding.UTF8);}
        catch(IOException){DemandReport+="Could not write DemandStatus.txt\r\n";}
    }
    static string FetchSales(string path,Book b) {
        try{return Download(SalesUrl+path);}
        catch(WebException ex){
            var reply=ex.Response as HttpWebResponse;
            if(reply!=null)using(reply) {
                if(path.Length>0 && reply.StatusCode==HttpStatusCode.NotFound && String.IsNullOrEmpty(reply.Headers["Retry-After"]))return null;
                string s=reply.Headers["Retry-After"];int seconds;DateTimeOffset when;
                if(int.TryParse(s,out seconds))b.retry=Math.Max(b.retry,Now+seconds);
                else if(DateTimeOffset.TryParse(s,out when))b.retry=Math.Max(b.retry,when.ToUnixTimeSeconds());
            }
            throw;
        }
    }
    static void CheckDemand(){
        long now=Hour;
        Book b=null;
        bool changed=false;
        nextDemand=Now+3600;
        int failed=0,done=0;
        bool served=false;
        string error=null;
        try{
            b=ReadBook(now);
            served=PullSales(b);
            now=Hour;
            served=served && b.overview>0 && (b.overview>now-ServerStaleHours || !serverSalesFailed);
            ExportDemand(b,now);
            var priorities=SalesPriorities();
            if(b.retry>Now){nextDemand=b.retry;SalesMessage(b,"Provider retry after "+Local(b.retry/3600),true);return;}
            if(!served && b.polled+3600<=Now) {
                SalesMessage(b,"Checking market",false);
                b.polled=Now;changed=true;
                StoreBook(b); // Reserve the hourly poll even across a sudden restart.
                long latest;
                var overview=SalesJson(FetchSales("",b));
                now=Hour;
                var row=Overview(overview,now,out latest);
                Require(latest>=b.overview,"Stale sales overview.");
                if(latest>b.overview) {
                    if(latest==b.overview+1 || Number(overview["hours"])==24)b.market[latest]=row;
                    b.overview=latest;
                }
                StoreBook(b);ExportDemand(b,now);changed=false;
            }
            nextDemand=served?Now+3600:b.polled+3600;
            if(b.overview<=now-720){SalesMessage(b,"No recent market release",true);return;}
            var candidates=new List<int>();
            foreach(int id in priorities){
                Detail a;
                if(!b.items.TryGetValue(id,out a) || a.through<b.overview)candidates.Add(id);
            }
            var tasks=Window("Sales",priorities,candidates,12,6);
            SalesMessage(b,"Updating "+tasks.Count+" priority items",false);
            foreach(int id in tasks) {
                if(Pause(10) || Now>=nextDemand)break;
                Detail prev;
                if(!b.items.TryGetValue(id,out prev))prev=new Detail();
                long range=prev.through==0?720:Math.Min(720,Math.Max(4,b.overview-prev.through+3));
                string payload=FetchSales("/item/"+id+"?hours="+range,b);
                if(payload==null){failed++;continue;}
                try {
                    now=Hour;
                    b.items[id]=ParseDetail(SalesJson(payload),id,now,b.overview,prev);
                    changed=true;done++;
                }catch(Exception ex) {
                    failed++;
                    if(failed>=3 && done==0)throw;
                    if(error==null)error="Item "+id+"  "+ex.Message;
                    continue;
                }
                if(done==6){
                    StoreBook(b);ExportDemand(b,now);changed=false;
                }
                if(done%10==0 || done==6)SalesMessage(b,"Updated "+done+" / "+tasks.Count+" priority items",false);
            }
            if(changed){StoreBook(b);ExportDemand(b,now);changed=false;}
            int remaining=candidates.Count-done;
            if(served && remaining>0)nextDemand=Math.Max(Now+60,Math.Min(nextDemand,WindowEnd("Sales")));
            bool stale=b.overview<Hour-1;
            SalesMessage(b,(stale?"Delayed snapshot. ":"")+(priorities.Count-remaining)+" / "+priorities.Count+
                " details current"+(remaining==0?"":"  /  "+remaining+" rotate over later hours")+
                (error==null?"":"  /  "+error),stale || failed>0);
        }catch(Exception ex){
            string msg=ex.Message;
            if(b!=null){
                nextDemand=Math.Max(nextDemand,b.retry);
                if(changed || b.retry>Now)try{StoreBook(b);ExportDemand(b,now);}catch(Exception save){msg+=" / "+save.Message;}
            }
            SalesMessage(b??new Book(),"Check sales feed. "+msg,true);
        }
    }
    static async void SyncDemand(){
        if(demandBusy || Now<nextDemand || Stop.WaitOne(0))return;
        demandBusy=true;
        try{await Task.Run((Action)CheckDemand);}
        catch(Exception ex){DemandReport="Demand update failed. "+ex.Message+"\r\n";demandWarning=true;}
        demandBusy=false;
        if(Stop.WaitOne(0)){if(!busy)Application.Exit();return;}
        if(!busy){
            bool ok=!demandWarning && issue==null && omitted==0;
            tray.Text=Title+(ok?" - recording":" - check status");
        }
    }
}
