// Compile alongside Recorder.cs, Seasons.cs and Demand.cs with /main:TestRecorder. Use a new temporary
// folder for test data. Never start the desktop app or access a real archive.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

class TestRecorder {
    // The Windows backup fixture includes a timestamped staging folder and
    // nested cold history. Keep it under dist to avoid long host TEMP paths.
    public static readonly string Temp=Path.GetFullPath(Path.Combine("dist","BPT-"+Guid.NewGuid().ToString("N").Substring(0,16)));
    public static void Main(string[] args) {
        string dir=Temp;
        Directory.CreateDirectory(dir);
        try{
            if(args.Length==3 && args[0]=="/homeserver")Recorder.TestHomeServer(args[1],args[2]);
            else Recorder.Test(dir);
        }
        finally{Directory.Delete(dir,true);}
    }
}

static partial class Recorder {
    static void Assert(bool ok,string message) {
        if(!ok)throw new Exception(message);
    }
    static long UtcHour(int year,int month,int day) {
        return new DateTimeOffset(year,month,day,13,0,0,TimeSpan.Zero).ToUnixTimeSeconds()/3600;
    }
    static void DemandTests(long now,long first){
        string house="{\"house\":{\"key\":\"eu-2-113\",\"region\":\"eu\",\"house\":113,\"faction\":\"horde\",\"snapshot\":"+now*3600000+"},";
        string json=house+"\"method\":{\"v\":2,\"since\":0},\"item\":{\"id\":13510},"+
            "\"series\":{\"t\":["+((now-5)*3600000)+","+((now-4)*3600000)+","+((now-2)*3600000)+","+((now-1)*3600000)+","+now*3600000+"],"+
            "\"sold\":[100,0,40,null,105],\"listed\":[315,410,360,450,438],\"sure\":[100,0,2,null,0]}}";
        var detail=ParseDetail(SalesJson(json),13510,now,now,new Detail());
        Assert(detail.points.Count==5 && detail.points[now-5].sure==100 && detail.points[now-5].listed==315,"sales input");
        Assert(detail.points[now-4].sold==0 && detail.points[now-2].sold==-1 && detail.points[now-1].sold==-1,"gap and measured zero");
        Assert(detail.points[now].sure==0 && detail.points[now].sold==105,"zero stronger evidence");
        var prev=detail.points[now];
        foreach(string bad in new[]{json.Replace("eu-2-113","eu-2-110"),json.Replace("13510","13511"),json.Replace("100,0,2","101,0,2"),json.Replace("105]","105,1]"),json.Replace("\"v\":2","\"v\":9")}) {
            bool failed=false;
            try{ParseDetail(SalesJson(bad),13510,now,now,detail);}catch(InvalidDataException){failed=true;}
            Assert(failed && detail.points[now].sold==prev.sold,"invalid update must preserve data");
        }
        long stamp;
        string over=Overview(SalesJson(house+"\"t\":"+now*3600000+",\"hours\":24,\"items\":[{\"id\":13510,\"v\":[6,105]},{\"id\":13511,\"v\":[0]},{\"id\":13512,\"v\":[null]}]}"),now,out stamp);
        Assert(stamp==now && over.Split(';')[13510%64]==",13510:105," && over.Contains(",13511:0,") && !over.Contains("13512:"),"overview timestamp and last sales");
        var book=new Book{overview=now};
        book.market[now]=over;
        book.market[now-720]=over;
        book.items[13510]=detail;
        detail.points[first-1]=prev;detail.points[first]=prev;
        StoreBook(book);var b=ReadBook(now);ExportDemand(b,now);
        Assert(b.market.Count==1 && b.items[13510].points.Count==6,"30 days market and 12 months detail");
        string code=File.ReadAllText(DataFile);
        Assert(code.Contains(now+":105:0:438,") && code.Contains((now-1)+":::450,") && code.Contains("\",\""+first+":105:0:438,"),"exact numeric export");
        Assert(SalesPriorities().First()==13512 && SalesPriorities().Count==195,"Alchemy first");
        StoreBook(b); ExportDemand(ReadBook(now),now);
        Assert(code==File.ReadAllText(DataFile),"idempotent reload");
        Console.WriteLine("PASS sales market, evidence, holes, invalid input, archive, priority and Lua export");
    }
    static void ExpectBad(Action work){
        bool threw=false;
        try{work();}catch(InvalidDataException){threw=true;}
        Assert(threw,"invalid data must be rejected");
    }
    // These are provider-side identifiers, independent of the recorder's lookup.
    // In particular an Alliance house can be numerically above Horde PvP (113).
    static void MarketTests(long now,string legacy){
        var sets=new[]{
            new{code="A",group=1,rules="pvp",label="PvP",name="PvP",alliance=110,horde=113},
            new{code="B",group=2,rules="normal",label="PvE",name="Normal",alliance=111,horde=114},
            new{code="D",group=4,rules="rp",label="Roleplay",name="RP",alliance=119,horde=120},
            new{code="E",group=5,rules="rppvp",label="Roleplay PvP",name="RP-PvP",alliance=123,horde=124}
        };
        foreach(int unsupported in new[]{112,115,116,117,118,121,122,125})
            ExpectBad(delegate{SetMarket("us",unsupported);});
        foreach(string unsupported in new[]{"kr","tw","cn","zz"})
            ExpectBad(delegate{SetMarket(unsupported,119);});
        foreach(string region in new[]{"eu","us"})foreach(var s in sets)foreach(string faction in new[]{"alliance","horde"}){
            int house=faction=="alliance"?s.alliance:s.horde;
            int opposite=faction=="alliance"?s.horde:s.alliance;
            string other=region=="eu"?"us":"eu",key=region.ToUpperInvariant()+house;
            SetMarket(region,house);
            Assert(Key==key && Root==Path.Combine(Home,key) && Set==s.code && Faction==faction &&
                Label.Contains(s.name+" "+(faction=="horde"?"Horde":"Alliance")) && CorrectLabel(s.name),"market identity "+key);
            Assert(!mappingChecked && !priceReady && !demandReady,"reset state on switch "+key);
            string metadata="\"set\":\""+s.code+"\",\"label\":\""+s.label+"\",\"ruleset\":\""+s.rules+"\"";
            string mapping="{\"region\":\""+region+"\",\"sets\":[{"+metadata+",\"houses\":{\"alliance\":"+s.alliance+",\"horde\":"+s.horde+"}}]}";
            ExpectBad(delegate{CheckMapping(mapping.Replace(":"+house,":"+opposite));});
            ExpectBad(delegate{CheckMapping(mapping.Replace("\""+region+"\"","\""+other+"\""));});
            ExpectBad(delegate{CheckMapping(mapping.Replace("\""+s.rules+"\"","\"hardcore\""));});
            ExpectBad(delegate{CheckMapping(mapping.Replace("\""+s.label+"\"","\"Hardcore\""));});
            Assert(!mappingChecked,"bad metadata must not verify "+key);
            CheckMapping(mapping);
            string salesKey=region+"-2-"+house;
            Assert(mappingChecked && SalesKey==salesKey,"verified mapping "+key);
            string tk="{\"house\":{\"key\":\""+salesKey+"\",\"region\":\""+region+"\",\"house\":"+house+
                ",\"grp\":"+s.group+",\"ruleset\":2,\"faction\":\""+faction+"\",\"snapshot\":"+now*3600000+"},";
            string sales=tk+"\"t\":"+now*3600000+",\"hours\":24,\"items\":[{\"id\":13463,\"v\":[6,"+house+"]}]}";
            foreach(string bad in new[]{sales.Replace(salesKey,other+"-2-"+house),sales.Replace("\"house\":"+house,"\"house\":"+opposite),
                sales.Replace("\"grp\":"+s.group,"\"grp\":3"),sales.Replace("\"ruleset\":2","\"ruleset\":4"),
                sales.Replace("\""+faction+"\"","\"neutral\""),sales.Replace("\""+region+"\"","\""+other+"\"")})
                ExpectBad(delegate{SalesJson(bad);});
            long stamp;
            string overview=Overview(SalesJson(sales),now,out stamp);
            Assert(stamp==now && overview.Contains(",13463:"+house+","),"sales overview "+key);
            if(key=="EU113")continue;  // Keep the original migration fixture intact.
            ExpectBad(delegate{FirstArchive(legacy);});
            FirstArchive(null);
            Load(now);LoadDaily(now);
            Assert(rows.Count==0 && ReadBook(now).market.Count==0 && daily==null && !File.Exists(PriorityPath),"empty market "+key);
            int id=(region=="eu"?8000000:9000000)+house;
            var selection=LoadPriorities();
            selection.Enabled.Clear();selection.Personal=id.ToString();
            SavePriorities(selection,PriorityGroups(PriorityNames));
            string market="\"region\":\""+region+"\",\"house\":"+house+",\"faction\":\""+faction+"\","+metadata;
            string live="{"+market+",\"ts\":"+now*3600+",\"fields\":[\"id\",\"mkt\",\"bkey\",\"qty\"],\"rows\":[[13463,120,\"\",7]]}";
            string day="{"+market+",\"res\":\"1d\",\"ts\":"+now*3600+",\"days\":["+((now/24-1)*86400)+
                "],\"fields\":[\"mkt\"],\"items\":{\"13463\":[["+id+"]]}}";
            foreach(string bad in new[]{market.Replace(":"+house,":"+opposite),market.Replace("\""+region+"\"","\""+other+"\""),
                market.Replace("\""+s.code+"\"","\"C\""),market.Replace("\""+s.label+"\"","\"Hardcore\""),
                market.Replace("\""+s.rules+"\"","\"hardcore\""),market.Replace("\""+faction+"\"","\"neutral\"")}){
                ExpectBad(delegate{Full(Parse(live.Replace(market,bad)),now);});
                ExpectBad(delegate{ParseDaily(day.Replace(market,bad),now,null);});
            }
            Assert(rows.Count==0 && Full(Parse(live),now)==now && rows[now].Units(13463)==7,"full market price "+key);
            string item="{\"region\":\""+region+"\",\"house\":"+house+",\"item\":"+id+",\"bkey\":\"\",\"period\":\"7d\","+
                "\"res\":\"1h\",\"fields\":[\"ts\",\"mkt\",\"qty\"],\"points\":[["+((now-1)*3600)+",97,4]]}";
            ExpectBad(delegate{History(Parse(item.Replace(":"+house,":"+opposite)),id,now,now);});
            History(Parse(item),id,now,now);
            Save();Load(now);
            StoreDaily(ParseDaily(day,now,null));LoadDaily(now);
            var book=new Book{overview=stamp};
            book.market[stamp]=overview;StoreBook(book);
            ExportSeasons(now);ExportPrices();ExportDemand(ReadBook(now),now);
            string output=File.ReadAllText(DataFile);
            Assert(output.Contains("region=\""+region+"\",house="+house+",") && output.Contains(",13463:120:7,") &&
                output.Contains(","+id+":97:4,") && output.Contains(",13463:"+house+",") && output.Contains(daily.output) &&
                !output.Contains("105:0:438"),"clean exported market "+key);
            if(region=="us")Assert(output.Contains("seasons=nil"),"US must exclude EU time slots");
        }
        // Verify a saved setup can reopen each distinct folder, even for the same house in another region.
        Directory.CreateDirectory(Path.Combine(Home,"US121"));
        Directory.CreateDirectory(Path.Combine(Home,"EU119-staging"));
        Assert(MarketFolders().Length==16,"recognise all and only supported market folders");
        string backup=BackupProfile();
        Assert(Directory.GetDirectories(backup).Length==16,"backup market count");
        foreach(string region in new[]{"us","eu"})foreach(var s in sets)foreach(int house in new[]{s.alliance,s.horde}){
            string key=region.ToUpperInvariant()+house;
            File.WriteAllLines(Path.Combine(Home,"setup.txt"),new[]{region,house.ToString(),AddOns});
            Assert(Setup(true,false) && Key==key,"restore saved market "+key);
            if(key=="EU113")continue;
            int id=(region=="eu"?8000000:9000000)+house;
            Load(now);LoadDaily(now);
            Assert(rows.Count==2 && rows[now-1].Unpack()[id]==97 && rows[now-1].Units(id)==4 && daily.prices[13463][89]==id &&
                ReadBook(now).market[now].Contains(",13463:"+house+","),"independent archives "+key);
            Assert(Watch().SequenceEqual(new[]{id}) && SalesPriorities().SequenceEqual(new[]{id}),"independent priorities "+key);
            foreach(string file in new[]{Archive,PriorityPath,DailyFile,DetailFile}){
                string copy=Path.Combine(backup,file.Substring(Home.Length+1));
                Assert(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(copy)),"backup "+key);
            }
            Status(Watch(),now,now,0,"Testing");
            Assert(SavedVersion()==Release,"detect saved recorder version "+key);
        }
        Console.WriteLine("PASS all 16 markets, regional and faction checks, hourly recovery, daily data, sales, priority isolation and backups");
    }
    static void CompanionTests(long now){
        string original=Root,initial=File.ReadAllText(DataFile);
        Assert(File.ReadAllText(Toc)==Manifest && Directory.GetFiles(DataDir).Length==2,"isolated data directory");
        Assert(initial.StartsWith("Darnast_BPTData={schema=1,") && initial.Contains("region=\"eu\",house=113,prices={") &&
           initial.Contains("salesMarket={") && initial.Contains("salesItem={") && initial.Contains("seasons={") &&
           !initial.Contains("P.") && !initial.Contains("("),"literal-only numeric table");
        var packed=rows[now-1].Pack();
        ValidateBuckets(packed,true);
        ExpectBad(delegate{ValidateBuckets(packed+";error()",true);});
        ExpectBad(delegate{ValidateBuckets(packed.Replace(":25:",":0:"),true);});
        ExpectBad(delegate{ValidateBuckets(packed.Replace(":25:",":100000000000:"),true);});
        ExpectBad(delegate{ValidateBuckets(packed.Replace(":25:",":2::"),true);});
        var bad=new Book();
        bad.market[now]=",1:0,;malformed";
        ExpectBad(delegate{ExportDemand(bad,now);});
        Assert(initial==File.ReadAllText(DataFile),"bad input must not replace last good import");
        ExpectBad(delegate{SetMarket("us",116);});
        ExpectBad(delegate{SetMarket("zz",113);});
        ExpectBad(delegate{FirstArchive(original);});
        string copy=Path.Combine(Home,"backup");
        Directory.Move(original,copy);
        string old=Path.Combine(copy,"Hourly.lua");
        string previous=File.ReadAllText(old);
        FirstArchive(copy);
        Assert(previous==File.ReadAllText(old) && File.Exists(Archive) && File.Exists(DetailFile),"preserve old archive and import sales");
        foreach(string file in Lists)Assert(File.ReadAllText(Path.Combine(copy,file))==File.ReadAllText(Path.Combine(Root,file)),"import lists");
        Assert(!File.Exists(Path.Combine(Cold,"keep.csv.gz")),"ignore unrelated backup files");
        MarketTests(now,copy);
        SetMarket("eu",113);Load(now);
        Assert(rows.Count>0 && !rows.ContainsKey(now),"restore original market");
        var list=SalesPriorities();
        var first=Window("Sales",list,list,12,6);
        Assert(first.SequenceEqual(list.Take(12)) && Window("Sales",list,list,12,6).Count==0,"sales cap across restarts");
        File.WriteAllLines(Path.Combine(Root,"SalesWindow.txt"),new[]{(Now-3601).ToString(),"12"});
        var second=Window("Sales",list,list,12,6);
        Assert(second.SequenceEqual(list.Take(6).Concat(list.Skip(12).Take(6))),"rotate lower priorities fairly");
        Assert(Window("Prices",list,list,24,0).Count==24 && Window("Prices",list,list,24,0).Count==0,"price load cap");
        var denied=Path.Combine(AddOns,"Darnast_BPTData");
        string previousData=File.ReadAllText(DataFile);
        ProbeOutput();
        File.SetAttributes(DataFile,FileAttributes.ReadOnly);
        ExpectBad(ProbeOutput);
        bool rejected=false;
        try{ExportPrices();ExportDemand(ReadBook(now),now);}catch(IOException){rejected=true;}catch(UnauthorizedAccessException){rejected=true;}
        finally{File.SetAttributes(DataFile,FileAttributes.Normal);}
        Assert(rejected && File.ReadAllText(DataFile)==previousData && Directory.GetFiles(denied).Length==2,"denied write preserves last data and cleans temporary output");
        // Network calls in this test build always throw before making any request.
        CheckDemand();
        Check();
        Assert(File.ReadAllText(DataFile).Contains("region=\"eu\",house=113") && File.Exists(Archive) && File.Exists(DetailFile),"offline republishes archived data");
        Assert(issue!=null && demandWarning,"offline warnings");
        File.WriteAllText(Path.Combine(Root,"MarketRetryAfter.txt"),(Now+4000).ToString());
        Check();Assert(issue.Contains("retry after") && nextCheck>Now+3600,"persisted provider backoff");
        Console.WriteLine("PASS rate limits, staggered recovery, denied writes, offline export and warnings");
        Console.WriteLine("PASS data-only import, legacy migration, rejection, retention and switching");
    }
    public static void Test(string dir) {
        Assert(Path.GetFullPath(Home)==Path.GetFullPath(dir),"Isolated test directory required");
        Assert(BookIcon.Width>0 && BookIcon.Height>0,"book icon");
        using(var firstLock=OpenArchiveLock()){
            Assert(firstLock!=null,"lock available");
            using(var secondLock=OpenArchiveLock())Assert(secondLock==null,"duplicate launch");
        }
        using(var reopened=OpenArchiveLock())Assert(reopened!=null,"restart after exit");
        Console.WriteLine("PASS portable book icon, second launch and restart");
        SetMarket("eu",113);
        SelectDestination(Directory.CreateDirectory(Path.Combine(dir,"Interface","AddOns")).FullName);
        FirstArchive(null);
        TestPriorities();
        TestDaily();
        dir=Root;
        var watch=Watch();
        Assert(watch.Count==195 && watch.Distinct().Count()==195 && watch.First()==13463,"priority union");
        int[] materials={10940,11083,11137,11176,16204,10938,10939,10998,11082,11134,11135,
            11174,11175,16202,16203,10978,11084,11138,11139,11177,11178,14343,14344,20725,274030,247884};
        Assert(materials.All(watch.Contains),"missing material");
        long now=UtcHour(2026,12,16),first=UtcHour(2025,12,16);
        Assert(FirstHour(now)==first && FirstHour(UtcHour(2024,2,29))==UtcHour(2023,2,28),"12 UTC months");
        Load(now);
        foreach(int id in materials){
            Assert(Needs(id,now),"initial recovery");
            var d=Parse("{\"region\":\"eu\",\"item\":"+id+",\"house\":113,\"bkey\":\"\",\"period\":\"7d\",\"res\":\"1h\","+
                "\"fields\":[\"ts\",\"mkt\",\"qty\"],\"points\":[["+((now-168)*3600)+",11,10],["+
                ((now-167)*3600)+",23,42],["+((now-1)*3600)+",25,41]]}");
            History(d,id,now,now);
        }
        Save();Load(now);
        Assert(rows.Count==2 && !rows.ContainsKey(now-168),"seven days with gaps");
        foreach(int id in materials){
            Assert(!Needs(id,now) && rows[now-1].HasUnits(id),"quantity and recovery marker");
            Assert(rows[now-167].Unpack()[id]==23 && rows[now-167].Units(id)==42,"price and quantity");
        }
        foreach(long h in new[]{first-1,first,now-720,now-719}){
            var s=new Snapshot();
            s.Unpack()[16204]=123;
            s.SetUnits(16204,77);
            rows[h]=s;
        }
        dirty=true;Save();Load(now);
        Assert(rows.ContainsKey(now-719) && !rows.ContainsKey(now-720),"30 active days");
        string oldest=Path.Combine(Cold,"BPT113-"+first+".csv.gz");
        Assert(File.Exists(oldest) && Directory.GetFiles(Cold).Length==2,"cold storage boundary");
        using(var reader=new StreamReader(new GZipStream(File.OpenRead(oldest),CompressionMode.Decompress)))
            Assert(reader.ReadToEnd().Contains(",16204,123,77,"),"cold export price and quantity");
        File.WriteAllText(Path.Combine(Cold,"keep.csv.gz"),"keep");
        Load(now+1);
        Assert(!File.Exists(oldest) && File.Exists(Path.Combine(Cold,"keep.csv.gz")),"safe expiration");
        Assert(Monday(UtcHour(2026,3,30))-Monday(UtcHour(2026,3,29))==167,"spring forward");
        Assert(Monday(UtcHour(2026,10,26))-Monday(UtcHour(2026,10,25))==169,"fall back");
        long boundary=Monday(now-719),start=Monday(boundary-24);
        Assert(Slot(start)==0 && boundary-start==168,"realm week");
        for(long h=start;h<start+25;h++){
            var s=new Snapshot();
            s.Unpack()[13463]=h==start?120:100;
            s.SetUnits(13463,h==start?50:100);
            s.Unpack()[13454]=100;
            s.Unpack()[999]=12;s.SetUnits(999,0);
            StoreCold(h,s);
        }
        ExportSeasons(now);ExportPrices();ExportDemand(new Book(),now);
        string exported=File.ReadAllText(DataFile);
        Assert(exported.Contains("[13463]=\"1:1:2000:40000:1:-5000,2:1:0:0:1:0,"),"older price and supply profile");
        Assert(exported.Contains("[13454]=\"1:1:0:0:0:0,") && !exported.Contains("[999]"),"distinguish unknown supply and empty stock");
        Assert(exported.Contains("[16204]=\""+(now-720)+":123:77,") && !exported.Contains((now-719)+":123:77,"),"partial week and active boundary");
        var cached=profiles;
        ExportSeasons(now+1);ExportPrices();
        Assert(cached==profiles,"reuse completed weeks");
        string prev=File.ReadAllText(DataFile);
        string damaged=Path.Combine(Cold,"BPT113-"+(now-720)+".csv.gz");
        byte[] original=File.ReadAllBytes(damaged);
        File.WriteAllText(damaged,"bad");
        bool rejected=false;
        try {ExportSeasons(now+1);}catch(InvalidDataException){rejected=true;}
        catch(IOException){rejected=true;} // Mono reports malformed gzip as IOException.
        Assert(rejected && File.ReadAllText(DataFile)==prev,"reject bad archives and preserve cache");
        File.WriteAllBytes(damaged,original);
        Console.WriteLine("PASS heatmap export, EU clock changes, older weeks, edge hours, cache reuse and bad input");
        ExportSeasons(now);
        DemandTests(now,first);
        File.Copy(DataFile,"dist/BPTFixture.lua",true);
        CompanionTests(now);
        File.AppendAllText(Path.Combine(dir,"Items.txt"),"\n1\n2\n3\n4\n5\n6\n");
        var custom=Watch();
        Assert(custom.Count==200 && omitted==1 && custom.Contains(6),"preserve custom priorities");
        Status(custom,now,now,0,"Testing");
        Assert(File.ReadAllText(Health).Contains("Skipped 1 beyond"),"overflow warning");
        HomeServerTests();
        Console.WriteLine("PASS recorder priorities, hourly recovery, listed units, retention and overflow");
    }
}
