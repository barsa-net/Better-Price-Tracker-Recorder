// Better Price Tracker 2.6.0 - standalone .NET Framework 4.8 companion.
// Data by Umbral Market https://umbralmarket.com/forever
using System;
using System.IO;
using System.Text;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;
using System.Globalization;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

[assembly:System.Reflection.AssemblyVersion("2.6.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("2.6.0.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("2.6.0")]
[assembly:System.Reflection.AssemblyProduct("Better Price Tracker")]
[assembly:System.Reflection.AssemblyCompany("Darnast")]
[assembly:System.Reflection.AssemblyDescription("Windows recorder for Better Price Tracker")]

static partial class Recorder {
    const string Title="Better Price Tracker", Api="https://umbralmarket.com/api/forever/v1/";
    static string Archive { get{return Path.Combine(Root,"Hourly.lua");} }
    static string Health { get{return Path.Combine(Root,"RecorderStatus.txt");} }
    static string Cold { get{return Path.Combine(Root,"BPT-History-"+Key);} }
    const int ActiveHours=720, RecoveryHours=168, PauseSeconds=15;
    const int ArchiveMonths=12, PriorityLimit=200;
    static int omitted;
    static readonly System.Threading.ManualResetEvent Stop=new System.Threading.ManualResetEvent(false);
    static volatile string report="Checking Umbral Market...",issue;
    static NotifyIcon tray;
    // The app owns one copy for the lifetime of the tray and its dialogs.
    static Icon bookIcon;
    static Icon BookIcon {
        get {
            if(bookIcon==null){
                using(var data=typeof(Recorder).Assembly.GetManifestResourceStream("BetterPriceTracker.ico"))
                using(var icon=new Icon(data,SystemInformation.SmallIconSize))
                    bookIcon=(Icon)icon.Clone();
            }
            return bookIcon;
        }
    }
    static FileStream OpenArchiveLock(){
        try{
            return new FileStream(Path.Combine(Home,"Recorder.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }catch(IOException ex){
            int code=ex.HResult&65535;
            if(code!=32 && code!=33)throw;
            return null;
        }
    }
    static bool busy, demandBusy;
    static long Now { get {return DateTimeOffset.UtcNow.ToUnixTimeSeconds();} }
    static long Hour { get {return Now/3600;} }
    static string Local(long h){return DateTimeOffset.FromUnixTimeSeconds(h*3600).ToLocalTime().ToString("dd MMM HH:mm");}
    static void Require(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
    static long Number(object n) {
        Require(n is int || n is long,"Expected an integer in the market response.");
        return Convert.ToInt64(n);
    }
    static int Column(Json data,string key){
        int index=Array.IndexOf((object[])data["fields"],key);
        Require(index>=0,"Missing field "+key);return index;
    }
    static string Fetch(string path){
        return Download(Api+path);
    }
    static void VerifyMapping(){
        if(mappingChecked)return;
        try{CheckMapping(Fetch("houses?region="+Region));}
        catch(WebException e){
            // Only an explicitly absent metadata endpoint may be skipped.
            // Do not ignore throttling, server failures or mismatched IDs.
            var reply=e.Response as HttpWebResponse;
            if(reply==null || (reply.StatusCode!=HttpStatusCode.NotFound && reply.StatusCode!=HttpStatusCode.Gone) ||
               !String.IsNullOrEmpty(reply.Headers["Retry-After"]))throw;
            reply.Close();
        }
    }
#if BPT_TEST
    static Func<string,string> Provider;
#endif
    static string Download(string url){
#if BPT_TEST
        // Never contact either service in a test build.
        if(Provider!=null)return Provider(url);
        throw new WebException("Offline test");
#else
        var request=(HttpWebRequest)WebRequest.Create(url);
        // .NET Framework defaults to Windows proxy settings. Also honor an explicit HTTPS proxy.
        Uri proxy;
        if(Uri.TryCreate(Environment.GetEnvironmentVariable("HTTPS_PROXY"),UriKind.Absolute,out proxy) &&
            proxy.Scheme==Uri.UriSchemeHttp) request.Proxy=new WebProxy(proxy);
        request.UserAgent="Darnast-BetterPriceTracker/"+Release+" (WoW Forever)";
        request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        request.AllowAutoRedirect=false;
        request.Timeout=25000;request.ReadWriteTimeout=25000;
        using(var response=(HttpWebResponse)request.GetResponse()){
            Require(response.StatusCode==HttpStatusCode.OK,"Unexpected market response.");
            using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
                int maxSize=url.StartsWith(Api+"history?",StringComparison.Ordinal)?32000000:16000000;
                var buf=new char[16384];var s=new StringBuilder();int n;
                while((n=reader.Read(buf,0,buf.Length))>0){
                    Require(s.Length+n<=maxSize,"Market response too large.");
                    s.Append(buf,0,n);
                }
                return s.ToString();
            }
        }
#endif
    }
    static Json Parse(string text){
        var json=new JavaScriptSerializer{MaxJsonLength=16000000,RecursionLimit=16};
        var d=(Json)json.DeserializeObject(text);
        Require(PriceMarket(d,false),"Unexpected market. Expected "+Key+".");
        return d;
    }
    // Only numeric, validated ids, timestamps and copper values enter Lua.
    // Missing units are distinct from zero units. Legacy rows stay readable.
    class Snapshot {
        public Dictionary<int,long> units;
        public void SetUnits(int id,long? q){
            if(!q.HasValue)return;
            if(units==null)units=new Dictionary<int,long>();
            units[id]=q.Value;
            packed=null; offsets=null;
        }
        public long? Units(int id){
            long q;
            return units!=null && units.TryGetValue(id,out q)?(long?)q:null;
        }
        public bool HasUnits(int id){
            if(prices!=null)return Units(id).HasValue;
            if(!Contains(id))return false;
            int pos=packed.IndexOf(","+id+":",offsets[id&63],StringComparison.Ordinal)+2+id.ToString().Length;
            return packed.IndexOf(':',pos,packed.IndexOf(',',pos)-pos)>=0;
        }
        public bool full;
        public string packed;
        int[] offsets;
        public bool Contains(int id){
            if(prices!=null)return prices.ContainsKey(id);
            if(packed==null)return false;
            if(offsets==null){
                offsets=new int[65];offsets[0]=1;
                for(int i=1;i<=64;i++)offsets[i]=packed.IndexOf('"',offsets[i-1])+3;
            }
            int b=id&63;
            return packed.IndexOf(","+id+":",offsets[b],offsets[b+1]-offsets[b]-3,StringComparison.Ordinal)>=0;
        }
        public Dictionary<int,long> prices;
        public Dictionary<int,long> Unpack(){
            if(prices==null){
                prices=new Dictionary<int,long>();
                if(packed!=null)foreach(string pair in packed.Split(',')){
                    if(pair.Length<3) continue;
                    string[] parts=pair.Split(':');
                    int id=int.Parse(parts[0]);
                    prices.Add(id,long.Parse(parts[1]));
                    if(parts.Length==3){
                        if(units==null)units=new Dictionary<int,long>();
                        units.Add(id,long.Parse(parts[2]));
                    }
                }
            }
            return prices;
        }
        public string Pack(){
            if(packed!=null)return packed;
            var parts=new StringBuilder[64];
            for(int i=0;i<64;i++)parts[i]=new StringBuilder(",");
            foreach(var pair in prices){
                var bucket=parts[pair.Key&63];
                bucket.Append(pair.Key).Append(':').Append(pair.Value);
                var q=Units(pair.Key);
                if(q.HasValue)bucket.Append(':').Append(q.Value);
                bucket.Append(',');
            }
            return packed="\""+string.Join<StringBuilder>("\",\"",parts)+"\"";
        }
        public void Compact(){Pack();prices=null;units=null;offsets=null;}
    }
    static SortedDictionary<long,Snapshot> rows;
    static Dictionary<int,long> checkedTo;
    static long nextCheck;
    static bool dirty;
    const string Legacy="-- BPT 1.1 EU 113 mkt / Data by Umbral Market https://umbralmarket.com/forever";
    // Keep the 1.2 wire format so upgrades retain price, quantity and recovery markers.
    static string Header { get{return "-- BPT 1.2 "+Region.ToUpperInvariant()+" "+House+" mkt qty / Data by Umbral Market https://umbralmarket.com/forever";} }
    static readonly Regex Record=new Regex(@"^P\.umbral\(([0-9]+),([01]),\{((?:""[0-9,:]+"",){63}""[0-9,:]+"")\}\)$");
    static long FirstHour(long now){
        return DateTimeOffset.FromUnixTimeSeconds(now*3600).AddMonths(-ArchiveMonths).ToUnixTimeSeconds()/3600;
    }
    static void CheckFolder(){
        Directory.CreateDirectory(Cold);
        Require((File.GetAttributes(Cold)&FileAttributes.ReparsePoint)==0,"Archive directory is a link. Check the folder.");
    }
    static void Expire(long first){
        if(!Directory.Exists(Cold))return;
        CheckFolder();
        foreach(string path in Directory.EnumerateFiles(Cold,"BPT"+House+"-*.csv.gz",SearchOption.TopDirectoryOnly)){
            var match=Regex.Match(Path.GetFileName(path),@"^BPT"+House+@"-([0-9]{6,9})\.csv\.gz\z");
            if(!match.Success || long.Parse(match.Groups[1].Value)>=first)continue;
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)File.Delete(path);
        }
    }
    static string ColdFile(long hour){return Path.Combine(Cold,"BPT"+House+"-"+hour+".csv.gz");}
    static void StoreCold(long hour,Snapshot snap){
        CheckFolder();
        string dest=ColdFile(hour);
        string tmp=dest+".tmp";
        using(var file=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None))
        using(var gz=new GZipStream(file,CompressionLevel.Fastest))
        using(var w=new StreamWriter(gz,Encoding.ASCII)){
            w.WriteLine("utc_hour,item_id,cheapest_15pct_copper,listed_units,full_snapshot,source,item_url");
            string stamp=DateTimeOffset.FromUnixTimeSeconds(hour*3600).ToString("yyyy-MM-ddTHH:00:00Z",CultureInfo.InvariantCulture);
            foreach(var pair in snap.Unpack()){
                w.WriteLine(stamp+","+pair.Key+","+pair.Value+","+snap.Units(pair.Key)+","+(snap.full?"1":"0")+
                    ",Data by Umbral Market https://umbralmarket.com/forever,https://umbralmarket.com/forever/item/"+pair.Key);
            }
        }
        if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);
    }
    static void Load(long now){
        rows=new SortedDictionary<long,Snapshot>();checkedTo=new Dictionary<int,long>();dirty=false;
        long first=FirstHour(now);
        if(!File.Exists(Archive)){
            Require(!File.Exists(Archive+".bak"),"Missing Hourly.lua. Restore the backup first.");
            Expire(first);return;
        }
        NoLink(Archive);
        if(File.Exists(Archive+".bak"))NoLink(Archive+".bak");
        var retiring=new List<KeyValuePair<long,Snapshot>>();
        using(var file=File.OpenText(Archive)){
            string version=file.ReadLine();
            Require(((Key=="EU113" && version==Legacy) || version==Header) && file.ReadLine()=="local _,P=...","Expected a Better Price Tracker 1.1 or 1.2 format Hourly.lua.");
            string line;
            while((line=file.ReadLine())!=null){
                if(line.StartsWith("-- checked ")){
                    var parts=line.Split(' ');
                    int id=int.Parse(parts[2]);long h=long.Parse(parts[3]);
                    if(version==Header && id>0 && id<=10000000 && h>=first && h<=now)checkedTo[id]=h;else dirty=true;
                    continue;
                }
                if(line.Length==0)continue;
                Match m=Record.Match(line);
                Require(m.Success,"Damaged Hourly.lua. Check the backup.");
                long hour=long.Parse(m.Groups[1].Value);
                Require(hour<=now,"Future data detected. Check your PC clock.");
                if(hour<first){dirty=true;continue;}
                var snap=new Snapshot{full=m.Groups[2].Value=="1",packed=m.Groups[3].Value};
                ValidateBuckets(snap.packed,true);
                if(hour>now-ActiveHours)rows.Add(hour,snap);
                else {retiring.Add(new KeyValuePair<long,Snapshot>(hour,snap));dirty=true;}
            }
        }
        Expire(first);
        foreach(var e in retiring){
            StoreCold(e.Key,e.Value);
            e.Value.prices=null;e.Value.units=null;e.Value.packed=null;
        }
        if(dirty)Save();
        string backup=Archive+".bak";
        if(File.Exists(backup)){
            bool stale=false;
            using(var f=File.OpenText(backup)){
                var old=f.ReadLine();
                if((old==Header || old==Legacy) && f.ReadLine()=="local _,P=..."){
                    string line;
                    while((line=f.ReadLine())!=null){
                        var m=Regex.Match(line,@"^P\.umbral\((\d+),");
                        if(m.Success){stale=long.Parse(m.Groups[1].Value)<first;break;}
                    }
                }
            }
            if(stale){dirty=true;Save();}
        }
    }
    static void Save(){
        if(!dirty)return;
        string tmp=Archive+".tmp";
        using(var w=new StreamWriter(tmp,false,Encoding.ASCII)){
            w.WriteLine(Header);w.WriteLine("local _,P=...");
            foreach(var pair in checkedTo)w.WriteLine("-- checked "+pair.Key+" "+pair.Value);
            foreach(var entry in rows)w.WriteLine("P.umbral("+entry.Key+","+(entry.Value.full?"1":"0")+",{"+entry.Value.Pack()+"})");
        }
        if(File.Exists(Archive))File.Replace(tmp,Archive,Archive+".bak");
        else File.Move(tmp,Archive);
        dirty=false;
    }
    static long? Quantity(object v){
        if(v==null)return null;
        long q=Number(v);
        Require(q>=0 && q<=99999999999,"Invalid listed quantity.");
        return q;
    }
    static long Full(Json d,long now){
        Require(PriceMarket(d,true),"Unexpected house mapping.");
        long h=Number(d["ts"])/3600;
        Require(h<=now && h>=now-719,"Invalid snapshot time.");
        int id=Column(d,"id"),value=Column(d,"mkt"),variant=Column(d,"bkey"),qty=Column(d,"qty");
        var snap=new Snapshot{full=true};var prices=snap.Unpack();
        foreach(object[] row in (object[])d["rows"]){
            if((string)row[variant]!="" || row[value]==null)continue;
            long k=Number(row[id]),v=Number(row[value]);
            if(k>0 && k<=10000000 && v>0 && v<=99999999999){
                prices.Add((int)k,v);
                snap.SetUnits((int)k,Quantity(row[qty]));
            }
        }
        Require(prices.Count>0,"No market values received.");
        Snapshot prior;
        if(rows.TryGetValue(h,out prior)){
            foreach(var p in prior.Unpack()){
                if(!prices.ContainsKey(p.Key) || prior.full)prices[p.Key]=p.Value;
                if(!snap.Units(p.Key).HasValue)snap.SetUnits(p.Key,prior.Units(p.Key));
            }
        }
        rows[h]=snap;dirty=true;return h;
    }
    static void History(Json d,int id,long now,long latest){
        Require(Number(d["item"])==id && (string)d["res"]=="1h" && (string)d["bkey"]=="" && (string)d["period"]=="7d","Unexpected item or daily history.");
        int ts=Column(d,"ts"),value=Column(d,"mkt"),qty=Column(d,"qty");
        var additions=new Dictionary<long,Tuple<long,long?>>();
        foreach(object[] point in (object[])d["points"]){
            if(point[value]==null)continue;
            long h=Number(point[ts])/3600,v=Number(point[value]);
            if(v>0 && v<=99999999999 && h<=now && h>now-RecoveryHours)additions[h]=Tuple.Create(v,Quantity(point[qty]));
        }
        foreach(var pair in additions){
            Snapshot snap;
            if(!rows.TryGetValue(pair.Key,out snap))rows[pair.Key]=snap=new Snapshot();
            if(snap.HasUnits(id))continue;
            var values=snap.Unpack();
            if(!values.ContainsKey(id)){values.Add(id,pair.Value.Item1);snap.packed=null;}
            snap.SetUnits(id,pair.Value.Item2);
        }
        checkedTo[id]=latest;dirty=true;
    }
    static List<int> Watch(){return Watch(out omitted);}
    static List<int> Watch(out int skipped){return ReadPriorities(out skipped);}
    static bool Has(long h,int id){
        Snapshot s;
        if(rows==null || !rows.TryGetValue(h,out s))return false;
        return s.Contains(id);
    }
    static bool Needs(int id,long latest){
        long last;
        checkedTo.TryGetValue(id,out last);
        // Revisit the old price-only week once per priority item, including full scans.
        for(long h=Math.Max(latest-RecoveryHours+1,last+1);h<=latest;h++){
            Snapshot s;
            if(!rows.TryGetValue(h,out s))return true;
            if(s.Contains(id)? !s.HasUnits(id) : !s.full)return true;
        }
        return false;
    }
    static void Status(List<int> watch,long latest,long now,int todo,string progress){
        var text=new StringBuilder(Title+" "+Release+"   /   "+Label+"   /   "+DateTime.Now.ToString("dd MMM HH:mm:ss")+"\r\n");
        text.AppendLine("Demand coverage and warnings in DemandStatus.txt  /  auctionhouse.tk.gg");
        text.AppendLine("Latest full snapshot  "+(latest>0?Local(latest):"none"));
        text.AppendLine(DailyStatus);
        text.AppendLine(progress+"   /   "+watch.Count+" priority items   /   "+todo+" pending");
        text.AppendLine((Region=="eu"?"EU price heatmaps include archived weeks.":"US price heatmaps use up to 30 days.")+
            " Prices and supply on disk for "+ArchiveMonths+" calendar months.");
        if(omitted>0)text.AppendLine("Warning  Skipped "+omitted+" beyond the "+PriorityLimit+" item limit. Put favourites in Items.txt.");
        if(issue!=null)text.AppendLine("Warning  "+issue);
        text.AppendLine("Next market check around "+DateTimeOffset.FromUnixTimeSeconds(nextCheck).ToLocalTime().ToString("dd MMM HH:mm")+". Use /reload after sync.");
        text.AppendLine("Data by Umbral Market https://umbralmarket.com/forever");
        foreach(var id in watch){
            int day=0,week=0,vol=0;
            for(long h=now-RecoveryHours+1;h<=now;h++)if(Has(h,id)){if(rows[h].HasUnits(id))vol++;week++;if(h>now-24)day++;}
            text.AppendLine("Item "+id+"    "+day+"/24 hours    "+week+"/168 prices    "+vol+"/168 listed quantities");
        }
        report=text.ToString();
        try{File.WriteAllText(Health,report+ServerLine,Encoding.UTF8);}
        catch(Exception ex){issue=ex.Message;report+="\r\nCannot write status. "+issue;}
    }
    static void Backoff(WebException error){
        var reply=error.Response as HttpWebResponse;
        if(reply==null)return;
        using(reply){
            int seconds;
            DateTimeOffset date;
            string header=reply.Headers["Retry-After"];
            if(int.TryParse(header,out seconds))nextCheck=Math.Max(nextCheck,Now+seconds);
            else if(DateTimeOffset.TryParse(header,out date))nextCheck=Math.Max(nextCheck,date.ToUnixTimeSeconds());
        }
    }
    // Per-installation jitter spreads provider traffic across the hour.
    static readonly Random jitter=new Random(Guid.NewGuid().GetHashCode());
    static bool Pause(int seconds){
#if BPT_TEST
        return false;
#else
        int ms;
        lock(jitter)ms=jitter.Next(5000);
        return Stop.WaitOne(seconds*1000+ms);
#endif
    }
    // A persisted rolling-hour budget survives restarts. Rotate even after a
    // 404 so one missing ID cannot starve the rest. A delayed history request
    // retrieves multiple hours at once; the latest overview remains hourly.
    static List<int> Window(string feed,List<int> all,List<int> candidates,int limit,int pinned){
        var result=new List<int>();
        if(candidates.Count==0 || all.Count==0)return result;
        var wanted=new HashSet<int>(candidates);
        string path=Path.Combine(Root,feed+"Window.txt");
        int start=0;
        if(File.Exists(path)){
            string[] saved=File.ReadAllLines(path);
            Require(saved.Length==2,"Damaged rate-limit file.");
            if(long.Parse(saved[0])+3600>Now)return result;
            start=Math.Max(pinned,Math.Min(all.Count,int.Parse(saved[1])));
        }
        pinned=Math.Min(pinned,all.Count);
        start=start>=all.Count || start<pinned?pinned:start;
        for(int i=0;i<pinned;i++)if(wanted.Contains(all[i]))result.Add(all[i]);
        for(int scanned=0;scanned<all.Count-pinned && result.Count<limit;scanned++){
            if(wanted.Contains(all[start]))result.Add(all[start]);
            if(++start>=all.Count)start=pinned;
        }
        File.WriteAllLines(path+".tmp",new[]{Now.ToString(Numbers),start.ToString(Numbers)});
        ReplaceFile(path);
        return result;
    }
    // Server news arrives at any time. Come back when the hourly budget renews.
    static long WindowEnd(string feed){
        string path=Path.Combine(Root,feed+"Window.txt");
        return File.Exists(path)?long.Parse(File.ReadAllLines(path)[0])+3600:0;
    }
    static void Check(){
        long now=Hour,latest=0;
        var watch=new List<int>();
        var queue=new List<int>();
        int done=0,skipped=0;
        omitted=0;issue=null;nextCheck=(now+1)*3600+22*60;
        lock(jitter)nextCheck+=jitter.Next(0,300);
        bool loaded=false,served=false;
        try{
            Load(now);
            loaded=true;
            LoadDaily(now);
            served=PullPrices();
            try{ExportSeasons(now);}
            catch(OperationCanceledException){return;}
            catch(Exception ex){issue="Heatmap history: "+ex.Message;}
            ExportPrices();
            foreach(var row in rows)if(row.Value.full)latest=row.Key;
            // A healthy home server has already fetched the whole market. Only
            // the priority items of this PC still need requests of their own.
            served=served && latest>0 && (latest>now-ServerStaleHours || !serverPricesFailed);
            // The house usually updates some minutes after the hour. A startup
            // before the release should not poll the same house twice.
            long prior=0;
            string lastPoll=Path.Combine(Root,"LastMarketPoll.txt");
            if(File.Exists(lastPoll))long.TryParse(File.ReadAllText(lastPoll),out prior);
            Require(prior<=Now+3600,"Check your PC clock and LastMarketPoll.txt.");
            long retry=0;
            string retryFile=Path.Combine(Root,"MarketRetryAfter.txt");
            if(File.Exists(retryFile))long.TryParse(File.ReadAllText(retryFile),out retry);
            if(retry>Now && !served){
                nextCheck=retry;
                throw new InvalidDataException("Umbral Market retry after "+Local(retry/3600));
            }
            bool refresh=!served && (latest<now || latest>0 && !Regex.IsMatch(rows[latest].Pack(),@":\d+:"));
            if(refresh && prior+3600<=Now){
                File.WriteAllText(lastPoll,Now.ToString(Numbers));
                VerifyMapping();
                var payload=Parse(Fetch("items?region="+Region+"&set="+Set+"&faction="+Faction));
                now=Hour;
                long updated=Full(payload,now);
                mappingChecked=true; // Parse + Full verified region, ID, faction, set and label.
                latest=Math.Max(latest,updated);
                Save();ExportPrices();
                lock(jitter)nextCheck=Now+3600+jitter.Next(0,30);
            }else if(refresh)nextCheck=Math.Max(Now+1,prior+3600);
            if(latest==0)throw new InvalidDataException("Waiting for the next hourly market release.");
            if(latest<now-(served?1:0))issue=(issue==null?"":issue+" / ")+"Latest market scan has not arrived yet. Keeping archived hours.";
            watch=Watch();
            foreach(int id in watch){
                if(Needs(id,latest))queue.Add(id);
                else if(!checkedTo.ContainsKey(id) || checkedTo[id]<latest){checkedTo[id]=latest;dirty=true;}
            }
            if(queue.Count>0)Status(watch,latest,now,queue.Count,"Restoring gaps in hourly batches");
            // Wait for the first market release of a new UTC day before fetching
            // completed days. Obey provider backoff without spending hourly slots.
            bool proceed=served?retry<=Now:latest/24!=now/24 || RefreshDaily(now);
            var batch=proceed?Window("Prices",watch,queue,24,0):new List<int>();
            foreach(int id in batch){
                if(Now>=nextCheck || Pause(PauseSeconds) || Now>=nextCheck)break;
                try{
                    History(Parse(Fetch("history/"+id+"?region="+Region+"&house="+House+"&period=7d")),id,now,latest);
                    done++;
                }catch(WebException e){
                    var reply=e.Response as HttpWebResponse;
                    if(reply==null || reply.StatusCode!=HttpStatusCode.NotFound || !String.IsNullOrEmpty(reply.Headers["Retry-After"]))throw;
                    reply.Close();skipped++;
                }
                if((done+skipped)%12==0){
                    Save();
                    if(done==12)ExportPrices();
                    Status(watch,latest,now,queue.Count-done,"Restoring gaps");
                }
            }
            if(served && queue.Count>done)nextCheck=Math.Max(Now+60,Math.Min(nextCheck,WindowEnd("Prices")));
            if(skipped>0)issue=skipped+" histories unavailable. Will check again later.";
        }catch(Exception ex){
            issue=ex.Message;
            if(ex is WebException){
                Backoff((WebException)ex);
                try{File.WriteAllText(Path.Combine(Root,"MarketRetryAfter.txt"),nextCheck.ToString(Numbers));}
                catch(IOException){issue+=" / Could not save provider backoff.";}
            }
        }
        if(loaded){
            try{Save();if(done>0)ExportPrices();}
            catch(Exception ex){issue="Save failed. "+ex.Message;}
        }
        Status(watch,latest,now,queue.Count-done,issue!=null?"Check status":queue.Count>done?"Catch-up paused":"Up to date");
        rows=null;
    }
    static async void Sync(){
        bool due=Now>=nextCheck;
        if(busy || Stop.WaitOne(0) || (!due && (serverUrl==null || Now<nextProbe)))return;
        busy=true;if(due)tray.Text=Title+" - updating";
        // Between hourly checks, only ask the home server whether it has news.
        try{await Task.Run((Action)delegate{if(due || ServerNews())Check();});}
        catch(Exception ex){issue=ex.Message;report="Update failed. "+issue;}
        busy=false;
        if(Stop.WaitOne(0)){if(!demandBusy)Application.Exit();return;}
        tray.Text=Title+(issue==null && omitted==0 && !demandWarning?" - recording":" - check status");
    }
    static void ShowStatus(){
        using(var window=new Form{Icon=BookIcon,Text=Title+" "+HomeVersion+" - Recorder status",Width=680,Height=410,StartPosition=FormStartPosition.CenterScreen}){
            string signIn="Windows sign-in shortcut: "+StartupLabel()+"\r\n";
            var box=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=signIn+ServerLine+DemandReport+report,Font=SystemFonts.MessageBoxFont};
            box.Select(0,0);
            window.Controls.Add(box);
            using(var pulse=new Timer{Interval=2000}){
                pulse.Tick+=delegate{string s=signIn+ServerLine+DemandReport+report;if(box.Text!=s){box.Text=s;box.Select(0,0);}};
                pulse.Start();window.ShowDialog();
            }
        }
    }
    [STAThread] static int Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        bool once=args.Length>0 && args[0]=="/once";
        bool silent=args.Length>0 && args[0]=="/background";
        try{
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Directory.CreateDirectory(Home);
            using(var guard=AcquireProfile(!once && !silent)){
                if(guard==null)return once?2:0;
                bool guide=!once && !silent && (NeedsWelcome() || (args.Length>0 && args[0]=="/welcome"));
                string backup=null;
                SignIn previous=null;
                bool enabled=false;
                if(guide){
                    previous=ReadSignIn();
                    if(!Welcome(previous,ExistingProfile(),out enabled))return 0;
                    try{backup=BackupProfile();}
                    catch(Exception ex){throw new IOException("Backup failed. Your original profile and startup are unchanged. Free up space or check permissions and reopen from Start.\r\n"+ex.Message,ex);}
                }
                LoadServer();
                if(!Setup(once || silent,args.Length>0 && args[0]=="/setup"))return once || silent ? 1 : 0;
                int hours=0;
                if(guide){
                    hours=ActiveHourCount();
                    ApplySignIn(previous,enabled);
                    File.WriteAllText(WelcomeFile,Release);
                }
                if(once){
                    var task=Task.Run((Action)CheckDemand);
                    Check();task.Wait();
                    return issue==null && !demandWarning?0:1;
                }
                using(tray=new NotifyIcon()){
                    var menu=new ContextMenuStrip();
                    menu.Items.Add("Status and coverage",null,delegate{ShowStatus();});
                    menu.Items.Add("Priority items...",null,delegate{EditPriorities();});
                    menu.Items.Add("Home server...",null,delegate{EditServer();});
                    menu.Items.Add("Open archive and priorities",null,delegate{System.Diagnostics.Process.Start(Root);});
                    menu.Items.Add("Change market or AddOns folder...",null,delegate{
                        if(MessageBox.Show("Stop this session and reopen setup? Your existing market archive will be kept.",Title,MessageBoxButtons.OKCancel)==DialogResult.OK){
                            changeSettings=true;Stop.Set();if(!busy && !demandBusy)Application.Exit();else tray.Text=Title+" - saving";
                        }
                    });
                    menu.Items.Add("Data by Umbral Market",null,delegate{System.Diagnostics.Process.Start("https://umbralmarket.com/forever");});
                    var startup=menu.Items.Add("Start at Windows sign-in",null,delegate{ToggleStartup();}) as ToolStripMenuItem;
                    menu.Opening+=delegate{
                        startup.Text="Start at Windows sign-in";
                        try{
                            var state=ReadSignIn();
                            startup.Checked=state.Current;
                            if(!state.Current && state.FileName!=null)startup.Text="Review previous sign-in shortcut...";
                        }catch{startup.Checked=false;startup.Text="Check sign-in problem...";}
                    };
                    menu.Items.Add("Exit recorder",null,delegate{Stop.Set();if(!busy && !demandBusy)Application.Exit();else tray.Text=Title+" - saving";});
                    tray.Icon=BookIcon;tray.Text=Title+" - checking";
                    tray.ContextMenuStrip=menu;
                    tray.DoubleClick+=delegate{ShowStatus();};

                    tray.Visible=true;
                    using(var timer=new Timer{Interval=silent?jitter.Next(15000,120000):1000}){
                        timer.Tick+=delegate{timer.Interval=30000;Sync();SyncDemand();};
                        timer.Start();
                        if(guide)ShowStarted(hours,backup);
                        else if(!silent)tray.ShowBalloonTip(5000,Title,issue??(Release+" is running. Double-click the green book for status."),ToolTipIcon.Info);
                        if(!Stop.WaitOne(0) || busy || demandBusy)Application.Run();
                    }
                    tray.Visible=false;
                    try{File.WriteAllText(Health,"Stopped "+DateTime.Now+"\r\nLast check\r\n"+report);}catch(IOException){}
                }
            }
            if(changeSettings)System.Diagnostics.Process.Start(Application.ExecutablePath,"/setup");
            return 0;
        }catch(Exception ex){
            if(!once && !silent)MessageBox.Show("Recorder setup could not finish. Reopen Better Price Tracker Recorder from Start to retry.\r\n"+ex.Message,Title);
            return 2;
        }finally{if(bookIcon!=null)bookIcon.Dispose();}
    }
}



