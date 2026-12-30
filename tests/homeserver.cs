// Offline merge checks, and a client session against test servers that Home
// Ledger's TestClient starts. Neither ever contacts a provider. See FORK.md.
using System;
using System.IO;

static partial class Recorder {
    static Snapshot Row(bool full,params long[] values){ // item, price, units (-1 = unknown)
        var s=new Snapshot{full=full};
        for(int i=0;i<values.Length;i+=3){
            s.Unpack()[(int)values[i]]=values[i+1];
            if(values[i+2]>=0)s.SetUnits((int)values[i],values[i+2]);
        }
        s.Compact();
        return s;
    }
    static string RecordLine(long hour,Snapshot s){return "P.umbral("+hour+","+(s.full?"1":"0")+",{"+s.Pack()+"})";}
    static string Buckets(params string[] sold){ // "item:units", as an hour of sales
        var buckets=new string[64];
        for(int i=0;i<64;i++)buckets[i]=",";
        foreach(string pair in sold)buckets[int.Parse(pair.Split(':')[0])%64]+=pair+",";
        return string.Join(";",buckets);
    }
    static void HomeServerTests(){
        Assert(ServerAddress(" 192.168.1.20 ")=="http://192.168.1.20:8471" && ServerAddress("bpt.lan/")=="http://bpt.lan:8471" &&
            ServerAddress("bpt:9000")=="http://bpt:9000" && ServerAddress("https://bpt.example")=="https://bpt.example" &&
            ServerAddress("  ")==null,"server address");
        foreach(string bad in new[]{"ftp://bpt","http://bpt/path","http://user@bpt","bad name","file:///c:/x"})
            ExpectBad(delegate{ServerAddress(bad);});
        SetMarket("eu",111);
        LoadServer();
        Assert(serverUrl==null && ServerInfo()==null && !PullPrices() && ServerLine=="","off by default");

        rows=new System.Collections.Generic.SortedDictionary<long,Snapshot>();dirty=false;
        rows[1]=Row(true,1,10,5, 2,20,-1);
        string before=RecordLine(1,rows[1]);
        MergeHour(1,Row(false,1,99,9));
        Assert(!dirty && RecordLine(1,rows[1])==before,"a known hour stays identical");
        Assert(LineHash(before)==RecordHash(1,rows[1]) && LineHash("abc")=="ba7816bf8f01cfea" &&
            LineHash(new string('x',40000))==LineHash(new string('x',16384),new string('x',23616)),"same hash whole or in pieces");
        MergeHour(1,Row(false,1,99,9, 2,88,8, 3,30,-1));
        Assert(dirty && rows[1].full && RecordLine(1,rows[1])==RecordLine(1,Row(true,1,10,5, 2,20,8, 3,30,-1)),"fill gaps in a full scan");
        rows[2]=Row(false,1,10,5, 4,40,4);
        MergeHour(2,Row(true,1,11,6));
        Assert(rows[2].full && RecordLine(2,rows[2])==RecordLine(2,Row(true,1,11,6, 4,40,4)),"a full scan replaces a recovered row");
        MergeHour(3,Row(false,64,7,0));
        ValidateBuckets(rows[3].Pack(),true);
        Assert(rows[3].HasUnits(64) && rows[3].Unpack()[64]==7 && rows[3].Units(64)==0,"new hour");

        Book mine=new Book{overview=10,polled=5},other=new Book{overview=12,polled=99,retry=3};
        mine.items[1]=new Detail{through=10};
        mine.market[10]="old";mine.market[9]="mine";other.market[10]="new";other.market[12]="x";
        MergeSales(mine,other);
        Assert(mine.overview==12 && mine.polled==5 && mine.retry==3,"sales state without the server's poll time");
        Assert(mine.market.Count==3 && mine.market[9]=="mine" && mine.market[10]=="new" && mine.market[12]=="x" &&
            mine.items[1].through==10,"market sales merged, item details kept");
        string merged=FillSales(Buckets("1:5","130:0"),Buckets("1:9","13:3","30:7","65:2","130:4"));
        ValidateBuckets(merged,false);
        Assert(merged==Buckets("1:5","65:2","13:3","30:7","130:0") && FillSales(merged,Buckets("1:9"))==merged,"past sales only fill gaps");
        rows=null;dirty=false;
        Console.WriteLine("PASS home server address, merges of hours and sales, off by default");
    }

    static void UseServer(string address){
        File.WriteAllText(ServerFile,address);LoadServer();
        FakeProviders.MarketCalls=FakeProviders.ItemCalls=0;
    }
    // Arguments: a healthy server, and one that cannot reach the providers.
    public static void TestHomeServer(string address,string failing){
        long now=Hour,cold=now-1000;
        Provider=FakeProviders.Reply;
        SetMarket("eu",111);
        SelectDestination(Directory.CreateDirectory(Path.Combine(Home,"Interface","AddOns")).FullName);
        FirstArchive(null);
        Load(now);
        rows[now-100]=Row(true,555,5,5);      // Only this PC was on.
        rows[now-1]=Row(false,777,7,7, 13463,1,1);
        dirty=true;Save();
        var older=new DailyBook{last=now/24-3};
        older.prices[555]=new long[DailyDays];older.prices[555][89]=55;older.Pack();
        StoreDaily(older);
        // Both were on in this hour of the past. The server knows 555 and 2002 of it.
        var own=new Book();own.market[now-30]=Buckets("555:5");
        StoreBook(own);

        UseServer(address);
        CheckDemand();Check();
        string data=File.ReadAllText(DataFile);
        Assert(FakeProviders.MarketCalls==0,"a healthy server replaces all whole-market requests");
        Assert(FakeProviders.ItemCalls==24+12,"this PC looks up its own priority items");
        Assert(nextDemand>Now+3500 && nextDemand<=Now+3600 && nextCheck<=Now+3600,"continue when the hourly item budget renews");
        Assert(issue==null && !demandWarning && ServerLine.Contains("checked") && report.Contains("195 priority items"),"synced status: "+issue+DemandReport+report);
        Assert(data.Contains(",13463:1000:7,") && data.Contains(",13465:1001:0,") && data.Contains(",777:7:7,") && data.Contains(",555:5:5,"),"merged prices");
        Assert(data.Contains(":2003:4,") && data.Contains(",13463:1004,") && data.Contains(":2005:2:20,"),"server summary with item details from this PC");
        Assert(data.Contains("daily={last="+(now/24-1)+",") && data.Contains("1002,") && data.Contains("55,,,"),"daily prices with older days kept");
        Assert(data.Contains(",2002:70:6,"),"past prices of the server");
        Assert(data.Contains("["+(now-30)+"]={\""+Buckets("2002:8","555:5").Replace(";","\",\"")+"\"}") &&
            data.Contains("["+(now-31)+"]={\""+Buckets("2002:9").Replace(";","\",\"")+"\"}"),"past sales fill the hours of this PC");
        Reading found=new Reading();
        ReadHours(cold,cold+1,delegate(long h,int id,Reading r){if(id==4242)found=r;});
        Assert(found.price==42 && found.units==3,"archived hour");
        Assert(!ServerNews(),"nothing new");

        // A restart compares hashes and leaves the archive alone.
        string archive=File.ReadAllText(Archive);
        var written=File.GetLastWriteTimeUtc(Archive);
        LoadServer();Check();CheckDemand();
        Assert(FakeProviders.MarketCalls==0 && FakeProviders.ItemCalls==24+12 && File.ReadAllText(Archive)==archive && File.GetLastWriteTimeUtc(Archive)==written,"idempotent sync");

        // Port 1 refuses connections. The PC carries on from the merged archive.
        UseServer("http://127.0.0.1:1");
        CheckDemand();Check();
        data=File.ReadAllText(DataFile);
        Assert(FakeProviders.MarketCalls==3 && issue==null && !demandWarning && ServerLine.Contains("unavailable"),"direct fallback");
        Assert(data.Contains(",13463:2000:7,") && data.Contains(",13463:1000:7,") && data.Contains(",13463:2004,"),"both sources");
        CheckDemand();Check();
        Assert(FakeProviders.MarketCalls==3 && FakeProviders.ItemCalls==0,"direct request budgets still apply");

        UseServer(address);
        Assert(ServerNews(),"server is back");
        Check();CheckDemand();
        Assert(FakeProviders.MarketCalls==0 && File.ReadAllText(DataFile).Contains(",13463:2000:7,"),"return to the server and keep direct data");

        SetMarket("eu",113);FirstArchive(null);
        LoadServer();
        Assert(ServerInfo()==null && ServerLine.Contains("Add EU113 to LEDGER_MARKETS"),"market missing on the server: "+ServerLine);

        SetMarket("eu",111);
        Directory.Delete(Root,true);FirstArchive(null);
        UseServer(failing);
        CheckDemand();Check();
        Assert(FakeProviders.MarketCalls==4 && FakeProviders.ItemCalls==24+12 && issue==null && File.ReadAllText(DataFile).Contains(",13463:2000:7,"),"go direct while the server cannot record");
        Console.WriteLine("PASS client sync, merge, own item lookups, restart, fallback, return and failing server");
    }
}
