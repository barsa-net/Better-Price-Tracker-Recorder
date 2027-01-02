// Checks against a synthetic home server, and a client session against the test servers
// that Home Ledger's TestClient starts. Neither ever contacts a provider. See FORK.md.
using System;
using System.IO;
using System.Net;

static partial class Recorder {
    const int FromServer=1000, FromProvider=2000; // Prices, which tell the source.
    static FakeMarket provider;
    static string gone,goneUrl; // A path that the provider answers with a real 404.
    static string AskProvider(string path,string tag,out string nextTag){
        nextTag="\"provider "+provider.Top+"\"";
        string reply=provider.Reply(path);
        if(path==gone)WebRequest.Create(goneUrl).GetResponse();
        if(reply!=null)return reply;
        throw new WebException("Throttle",null,WebExceptionStatus.ProtocolError,new Throttle());
    }
    static void UseServer(string address){
        File.WriteAllText(ServerFile,address);LoadServer();
    }
    // An empty archive, which may ask the provider directly.
    static void NewArchive(int house){
        SetMarket("eu",house);
        if(Directory.Exists(Root))Directory.Delete(Root,true);
        SetUp("eu",house);
        provider.Asked.Clear();
        issue=null;nextCheck=0;
    }
    static void AllowDirect(){File.Delete(TimerPath);}
    static void BlockDirect(){WriteText(TimerPath,(Now+1000).ToString());}
    static string DayPath(long day){return "/day/"+DateName(day);}
    static long PriceAt(long hour){return ReadDay(hour/24,true).Hours[hour][0].Ask;}
    static void HomeServerTests(){
        Assert(ServerAddress(" 192.168.1.20 ")=="http://192.168.1.20:8471" && ServerAddress("bpt.lan/")=="http://bpt.lan:8471" &&
            ServerAddress("bpt:9000")=="http://bpt:9000" && ServerAddress("https://bpt.example")=="https://bpt.example" &&
            ServerAddress("  ")==null,"server address");
        foreach(string bad in new[]{"ftp://bpt","http://bpt/path","http://user@bpt","bad name","file:///c:/x"})
            Reject(delegate{ServerAddress(bad);});

        long now=Hour,today=now/24,old=today-2;
        provider=new FakeMarket{First=old,Top=now,Price=FromProvider};
        Direct=AskProvider;
        NewArchive(111);LoadServer();
        Assert(serverUrl==null && !CheckServer() && !ServerNews() && ServerLine=="","off by default");
        Check();
        Assert(issue==null && provider.Count("/latest")==1 && PriceAt(now)==FromProvider,"direct without a server");

        // A healthy server replaces every direct request.
        var market=new FakeMarket{First=old,Top=now-1,Price=FromServer};
        using(var server=new FakeServer(market)){
            NewArchive(111);UseServer(server.Url);
            Check();
            Assert(issue==null && provider.Asked.Count==0 && !File.Exists(TimerPath),"only the server was asked: "+report);
            Assert(ReadIndex().Stamp==now-1 && PriceAt(now-1)==FromServer && ReadDay(old,false).Complete &&
                ReadDay(old,true).Hours.Count==24 && File.ReadAllText(DataFile).Contains("stamp="+(now-1)+","),"everything from the server");
            Assert(nextCheck>Now+3500 && nextCheck<=Now+3660 && nextProbe>Now && nextProbe<=Now+ProbeSeconds,"next checks");
            Assert(ServerLine.Contains("checked") && File.ReadAllText(Health).Contains(ServerLine.Trim()) &&
                File.ReadAllText(Health).StartsWith(Title+" "+Release),"status: "+ServerLine);
            Assert(!ServerNews() && server.Unchanged==1 && ServerLine.Contains("checked"),"nothing new: "+ServerLine);
            nextProbe=0;
            Assert(!ServerNews() && nextProbe>Now+ProbeSeconds-60,"pause between probes");
            market.Top=now;
            Assert(ServerNews(),"news");
            int asked=market.Count("/latest");
            Check();
            Assert(market.Count("/latest")==asked && ReadIndex().Stamp==now && PriceAt(now)==FromServer && !ServerNews(),"each snapshot is sent once");
            market.Other["/latest"]=null;
            Assert(!ServerNews() && ServerLine.Contains("Not recorded yet."),"an outage between two checks");
            market.Other.Clear();
            Assert(ServerNews(),"the same snapshot after an outage");
            Check();
            string line=ServerLine;
            GoDirect("http://old",new Exception("late"));
            Assert(ServerLine==line,"a late note about an earlier address");
            // A restart asks again, but needs nothing.
            int days=market.Count("/day/"),unchanged=server.Unchanged;
            LoadServer();Check();
            Assert(issue==null && server.Unchanged==unchanged+1 && market.Count("/day/")==days && provider.Asked.Count==0 && ServerLine.Contains("checked"),"restart: "+ServerLine+report);

            // A date that the server lacks comes from the provider, once an hour at most.
            File.Delete(FileFor(old));market.Other[DayPath(old)]=null;
            Check();
            Assert(issue==null && provider.Asked.Count==1 && provider.Asked[0]==DayPath(old) && PriceAt(old*24)==FromProvider &&
                DirectTime()>Now+3500 && ServerLine.Contains("1 UTC date(s) downloaded directly"),"a missing date: "+report);
            File.Delete(FileFor(today-1));market.Other[DayPath(today-1)]=null;
            BlockDirect();Check();
            Assert(provider.Asked.Count==1 && issue.Contains("1 UTC date(s) unavailable") && nextCheck<=Now+1000 && ReadIndex().Stamp==now,
                "no second direct request within the hour");
            market.Other.Clear();Check();
            Assert(issue==null && provider.Asked.Count==1 && PriceAt(today*24-1)==FromServer,"the server has it now");

            // So does one that is damaged, or still not finished after a day.
            foreach(string reply in new[]{"{\"bad\":1}",market.Day(old,old*24,old*24+23,true).Replace("[["+FromServer,"[[-5"),market.Day(old,old*24,old*24+9,false)}){
                File.Delete(FileFor(old));market.Other[DayPath(old)]=reply;
                provider.Asked.Clear();AllowDirect();Check();
                Assert(issue==null && provider.Asked.Count==1 && PriceAt(old*24)==FromProvider && ReadDay(old,false).Complete,"not good enough: "+report);
            }
            File.Delete(FileFor(old));BlockDirect();Check();
            Assert(provider.Asked.Count==1 && !ReadDay(old,false).Complete && ReadDay(old,true).Hours.Count==10 && PriceAt(old*24)==FromServer,
                "some hours are better than none");
            File.Delete(FileFor(old));provider.Other[DayPath(old)]="{}";AllowDirect();Check();
            Assert(provider.Asked.Count==2 && ReadDay(old,true).Hours.Count==10 && PriceAt(old*24)==FromServer,"also better than a damaged reply");
            market.Other.Clear();provider.Other.Clear();

            // A provider that needs a pause does not keep the older dates of the server away.
            File.Delete(FileFor(old));File.Delete(FileFor(today-1));
            market.Other[DayPath(today-1)]=null;provider.Other[DayPath(today-1)]=null;
            provider.Asked.Clear();AllowDirect();Check();
            Assert(provider.Asked.Count==1 && PriceAt(old*24)==FromServer && issue.Contains("1 UTC date(s) unavailable") &&
                DirectTime()>Now+7100 && nextCheck<=Now+3660,"pause of the provider: "+report);
            Check();
            Assert(provider.Asked.Count==1,"the pause counts for the next check");
            // A local problem is no reason to forget that pause, or to start one.
            long pause=DirectTime();
            using(File.Open(DataFile,FileMode.Open,FileAccess.Read,FileShare.None)){
                Check();
                Assert(issue!=null && DirectTime()==pause,"locked import: "+report);
                market.Other.Clear();AllowDirect();Check();
                Assert(issue!=null && !File.Exists(TimerPath) && provider.Asked.Count==1,"locked import without a direct request: "+report);
            }
            market.Other[DayPath(today-1)]=null;market.Other[DayPath(old)]=null;
            File.Delete(FileFor(today-1));File.Delete(FileFor(old));
            provider.Asked.Clear();Check();
            Assert(provider.Asked.Count==1 && issue.Contains("2 UTC date(s) unavailable"),"no more requests after a pause");
            provider.Other.Clear();gone=DayPath(today-1);goneUrl=server.Url+"/";
            provider.Asked.Clear();AllowDirect();Check();
            Assert(provider.Asked.Count==2 && PriceAt(old*24)==FromProvider && issue.Contains("1 UTC date(s) unavailable"),"a date that nobody has: "+report);
            gone=null;market.Other.Clear();

            // A server that no longer gets anything new.
            market.Top=now-ServerStaleHours;
            NewArchive(111);LoadServer();Check();
            Assert(issue==null && provider.Count("/latest")==1 && ReadIndex().Stamp==now && PriceAt(now)==FromProvider &&
                PriceAt(old*24)==FromServer && provider.Count("/day/")<=2 && ServerLine.Contains("Nothing newer"),"old data: "+ServerLine);
            Assert(!ServerNews() && ServerLine.Contains("Nothing newer"),"old data is no news: "+ServerLine);
            Check();
            Assert(issue==null && provider.Count("/latest")==1 && ReadIndex().Stamp==now && ServerLine.Contains("checked"),"keep what is newer");
            Assert(!ServerNews(),"an older snapshot is no news");
            NewArchive(111);BlockDirect();LoadServer();Check();
            Assert(provider.Asked.Count==0 && ReadIndex().Stamp==market.Top && issue.Contains("No recent snapshot") && nextCheck<=Now+1000,"old data is better than none");
            provider.Other["/latest"]=null;
            NewArchive(111);LoadServer();Check();
            Assert(provider.Asked.Count==1 && ReadIndex().Stamp==market.Top && PriceAt(old*24)==FromServer && DirectTime()>Now+7100,
                "old data while the provider fails too: "+report);
            provider.Other.Clear();
            provider.Top=now-1;
            NewArchive(111);LoadServer();Check();
            provider.Top=now;AllowDirect();Check();
            Assert(issue==null && provider.Count("/latest")==2 && ReadIndex().Stamp==now,"ask directly every hour while the server is stuck: "+ServerLine);
            market.Top=now;

            // Replies to the newest snapshot that cannot be used.
            market.Other["/latest"]="{}";
            NewArchive(111);LoadServer();Check();
            Assert(issue==null && PriceAt(now)==FromProvider && ServerLine.Contains("not used") && nextProbe>Now+ProbeSeconds,"bad reply");
            market.Other["/latest"]=null;
            NewArchive(111);LoadServer();Check();
            Assert(issue==null && PriceAt(now)==FromProvider && ServerLine.Contains("Not recorded yet."),"refusal: "+ServerLine);
            Assert(!ServerNews() && TestServer(server.Url).Contains("Not recorded yet."),"still refused");
            market.Other.Clear();
            Assert(TestServer(server.Url).Contains("latest full snapshot "+Local(now)),"test: "+TestServer(server.Url));
            NewArchive(113);provider.Key=MarketKey;server.Refusal="Home Ledger: Add EU113 to LEDGER_MARKETS.";
            Check();
            Assert(issue==null && PriceAt(now)==FromProvider && ServerLine.Contains("Add EU113 to LEDGER_MARKETS."),"another market: "+ServerLine);
            provider.Key=market.Key;

            // It stops in the middle of a check.
            NewArchive(111);LoadServer();
            server.StopAfterNext=true;
            Check();
            Assert(issue==null && ReadIndex().Stamp==now && PriceAt(old*24)==FromProvider && provider.Count("/latest")==0 && ServerLine.Contains("not used"),
                "the rest comes from the provider: "+ServerLine+report);
        }
        // It is off.
        NewArchive(111);LoadServer();
        Stop.Set();Check();Stop.Reset();
        Assert(provider.Asked.Count==0 && !File.Exists(TimerPath),"no direct request while the recorder closes");
        Check();
        Assert(issue==null && provider.Count("/latest")==1 && PriceAt(now)==FromProvider && DirectTime()>Now+3500,"direct while the server is off");
        int requests=provider.Asked.Count;
        nextCheck=0;Check();
        Assert(provider.Asked.Count==requests && report.Contains("Using cached prices") && nextCheck==DirectTime(),"once an hour, also after a restart");
        using(var server=new FakeServer(market)){
            UseServer(server.Url);
            Assert(ServerNews(),"back again");
            Check();
            Assert(issue==null && provider.Asked.Count==requests && PriceAt(now)==FromServer && ServerLine.Contains("checked"),"return to the server");
            File.WriteAllLines(Path.Combine(Home,"setup.txt"),new[]{Region,House.ToString(),AddOns});
            serverUrl=null;nextCheck=0;
            Assert(Main(new[]{"/once"})==0 && serverUrl==server.Url && provider.Asked.Count==requests,"the program reads the address");
            File.Delete(Path.Combine(Home,"setup.txt"));
        }
        File.Delete(ServerFile);LoadServer();
        Direct=Download;nextCheck=0;
        Console.WriteLine("PASS home server first, missing dates, old data, refusals, outages, direct request budget, off by default");
    }

    // Arguments: a healthy server, and one that cannot reach the providers.
    public static void TestHomeServer(string address,string failing){
        long now=Hour;
        provider=new FakeMarket{First=now/24-2,Top=now,Price=FromProvider};
        Direct=AskProvider;
        NewArchive(111);UseServer(address);
        BlockDirect();Check();
        var index=ReadIndex();
        string data=File.ReadAllText(DataFile);
        Assert(issue.Contains("unavailable") && index.Stamp>=now-1 && provider.Asked.Count==0 && ServerLine.Contains("checked"),"newest snapshot: "+ServerLine+report);
        Assert(ReadDay(index.Stamp/24,true).Hours[index.Stamp].Length==2 && data.Contains("[2002]=\"") && data.Contains("[13463]=\""),"its items");
        AllowDirect();Check();
        Assert(issue==null && provider.Count("/latest")==0 && PriceAt((now/24-1)*24)==FromProvider,"dates that the server does not have yet");
        Assert(!ServerNews() && ServerLine.Contains("checked"),"nothing new: "+ServerLine);
        int requests=provider.Asked.Count;
        LoadServer();Check();
        Assert(issue==null && provider.Asked.Count==requests,"restart");

        // Port 1 refuses connections. The PC carries on alone.
        UseServer("http://127.0.0.1:1");AllowDirect();
        Check();
        Assert(issue==null && provider.Count("/latest")==1 && ReadIndex().Stamp==now && ServerLine.Contains("not used"),"direct fallback");
        requests=provider.Asked.Count;
        UseServer(address);
        Assert(ServerNews(),"server is back");
        Check();
        Assert(issue==null && provider.Asked.Count==requests && ReadIndex().Stamp==now && ServerLine.Contains("checked"),"return to the server and keep newer data");

        NewArchive(113);provider.Key=MarketKey;
        Check();
        Assert(issue==null && ServerLine.Contains("Add EU113 to LEDGER_MARKETS"),"market missing on the server: "+ServerLine);
        NewArchive(111);provider.Key=MarketKey;
        UseServer(failing);Check();
        Assert(issue==null && provider.Count("/latest")==1 && PriceAt(now)==FromProvider && ServerLine.Contains("Not recorded yet."),"go direct while the server has nothing");
        Console.WriteLine("PASS client sync, missing dates, restart, fallback, return, other market and failing server");
    }
}
