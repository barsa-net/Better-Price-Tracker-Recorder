// One whole-house daily response. Nothing here creates hourly observations.
// Data by Umbral Market https://umbralmarket.com/forever
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using Json=System.Collections.Generic.Dictionary<string,object>;

static partial class Recorder {
    const int DailyDays=90, DailyItemLimit=20000;
    const long MaxDailyPrice=99999999999;
    const int DailyMark=0x31545042;
    static string DailyFile {get{return Path.Combine(Root,"DailyPrices-v1.bin");}}
    static string DailyStatus="Daily history pending.";
    static DailyBook daily;

    // Index 89 represents the last completed UTC day. A zero in the private
    // cache means "no price" and always becomes an empty field in Lua.
    sealed class DailyBook {
        public readonly string market=Key;
        public long last;
        public readonly Dictionary<int,long[]> prices=new Dictionary<int,long[]>();
        public string output;

        public void Pack(){
            var text=new StringBuilder();
            text.Append(",daily={last=").Append(last).Append(",items={");
            foreach(var pair in prices){
                text.Append("\n[").Append(pair.Key).Append("]=\"");
                foreach(long price in pair.Value){
                    if(price!=0)text.Append(price.ToString(Numbers));
                    text.Append(',');
                }
                text.Append("\",");
            }
            output=text.Append("}}").ToString();
        }
    }
    // Publish holds exportGate. The other feed never sees a partial book.
    static void WriteDaily(TextWriter w){
        if(daily!=null && daily.market==Key)w.Write(daily.output);
    }
    static string DailySummary(){
        if(daily==null || daily.market!=Key)return "Daily prices unavailable.";
        string day=DateTimeOffset.FromUnixTimeSeconds(daily.last*86400).ToString("dd MMM yyyy",Numbers);
        return "Daily prices through "+day+" UTC   /   "+daily.prices.Count+" items.";
    }
    static long DailyPrice(object cell){
        if(cell==null)return 0;
        Require(cell is int || cell is long || cell is decimal || cell is double,"Invalid daily price.");
        decimal value=Convert.ToDecimal(cell,Numbers);
        Require(value>=0 && value<=MaxDailyPrice,"Invalid daily copper value.");
        return (long)Math.Round(value,MidpointRounding.AwayFromZero);
    }
    static DailyBook ParseDaily(string text,long hour,DailyBook previous){
        var json=new JavaScriptSerializer{MaxJsonLength=32000000,RecursionLimit=12};
        var d=(Json)json.DeserializeObject(text);
        Require(PriceMarket(d,true) && (string)d["res"]=="1d","Wrong daily market or resolution.");
        var days=(object[])d["days"];
        var items=(Json)d["items"];
        var fields=(object[])d["fields"];
        int col=Column(d,"mkt");
        long today=hour/24,stamp=Number(d["ts"]);
        Require(stamp/86400==today && stamp/3600<=hour,"Daily market snapshot is stale or in the future.");
        Require(days.Length>0 && days.Length<=DailyDays && items.Count>0 && items.Count<=DailyItemLimit &&
            fields.Length<=16 && Array.LastIndexOf(fields,"mkt")==col,"Invalid daily history dimensions.");
        var slots=new int[days.Length];
        long first=today-DailyDays;
        for(int i=0;i<days.Length;i++){
            long ts=Number(days[i]);
            Require(ts%86400==0 && ts/86400>=first && ts/86400<=today &&
                (i==0 || ts>Number(days[i-1])),"Invalid daily history dates.");
            slots[i]=(int)(ts/86400-first);
        }
        Require(slots[slots.Length-1]>=DailyDays-1,"Old daily history.");
        var next=new DailyBook{last=today-1};
        // Today's partial value must never be cached. Retain completed dates
        // outside the new response, including the oldest day of a rolling 90.
        if(previous!=null && previous.market==Key && previous.last>=first){
            Require(previous.last<=next.last,"Daily history clock moved backwards.");
            int shift=(int)(next.last-previous.last);
            foreach(var pair in previous.prices){
                var row=new long[DailyDays];
                Array.Copy(pair.Value,shift,row,0,DailyDays-shift);
                if(Array.Exists(row,x=>x>0))next.prices.Add(pair.Key,row);
            }
        }
        bool found=false;
        foreach(var pair in items){
            if(Stop.WaitOne(0))throw new OperationCanceledException();
            int id;
            var points=pair.Value as object[];
            Require(int.TryParse(pair.Key,NumberStyles.None,Numbers,out id) && id>0 && id<=10000000 &&
                id.ToString(Numbers)==pair.Key && points!=null && points.Length==days.Length,"Invalid daily item.");
            long[] row;
            if(!next.prices.TryGetValue(id,out row))row=new long[DailyDays];
            for(int i=0;i<points.Length;i++){
                if(slots[i]==DailyDays)continue;
                var point=points[i] as object[];
                Require(points[i]==null || (point!=null && point.Length==fields.Length),"Invalid daily row.");
                long value=point==null?0:DailyPrice(point[col]);
                row[slots[i]]=value;
                if(value>0)found=true;
            }
            if(Array.Exists(row,x=>x>0))next.prices[id]=row;
            else next.prices.Remove(id);
        }
        Require(found && next.prices.Count<=DailyItemLimit,"No usable daily history or too many items.");
        next.Pack();
        return next;
    }

    // Only fixed-size integers are cached. Rebuild the Lua strings from
    // checked numbers after a restart. Never read executable text from disk.
    static DailyBook ReadDaily(long hour){
        if(!File.Exists(DailyFile))return null;
        NoLink(DailyFile);
        using(var f=File.OpenRead(DailyFile))return ParseDailyBook(f,DailyMark,hour);
    }
    static DailyBook ParseDailyBook(Stream f,int mark,long hour){
        using(var r=new BinaryReader(f)){
            Require(r.ReadInt32()==mark && r.ReadInt32()==(Region=="eu"?1:2) &&
                r.ReadInt32()==House,"Unexpected daily cache.");
            var book=new DailyBook{last=r.ReadInt64()};
            int count=r.ReadInt32();
            Require(book.last>0 && book.last<hour/24 && count>0 && count<=DailyItemLimit &&
                f.Length-f.Position==(4+8*DailyDays)*count,"Invalid daily cache size or date.");
            if(book.last<hour/24-DailyDays)return null;
            for(int j=0;j<count;j++){
                int id=r.ReadInt32();
                Require(id>0 && id<=10000000 && !book.prices.ContainsKey(id),"Invalid daily cache ID.");
                var row=new long[DailyDays];
                for(int i=0;i<row.Length;i++){
                    row[i]=r.ReadInt64();
                    Require(row[i]>=0 && row[i]<=MaxDailyPrice,"Invalid cached daily price.");
                }
                Require(Array.Exists(row,x=>x>0),"Empty daily cache item.");
                book.prices.Add(id,row);
            }
            book.Pack();
            return book;
        }
    }
    static void WriteDailyFile(string path,Action<BinaryWriter> write){
        NoLink(Root);
        if(File.Exists(path))NoLink(path);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var w=new BinaryWriter(f))write(w);
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        } finally {
            if(File.Exists(temp))File.Delete(temp);
        }
    }
    static void StoreDaily(DailyBook book){
        WriteDailyFile(DailyFile,delegate(BinaryWriter w){
            w.Write(DailyMark);
            w.Write(Region=="eu"?1:2);
            w.Write(House);
            w.Write(book.last);
            w.Write(book.prices.Count);
            foreach(var pair in book.prices){
                w.Write(pair.Key);
                foreach(long price in pair.Value)w.Write(price);
            }
        });
    }
    static void LoadDaily(long hour){
        if(daily!=null && daily.market==Key && daily.last<hour/24 && daily.last>=hour/24-DailyDays)return;
        lock(exportGate)daily=null;
        try{
            var cached=ReadDaily(hour);
            lock(exportGate)daily=cached;
            DailyStatus=DailySummary();
        }catch(Exception){DailyStatus="Could not load daily prices. Hourly prices are unaffected.";}
    }
    static bool DailyDue(long hour){
        if(daily!=null && daily.market==Key && daily.last>=hour/24-1)return false;
        string path=Path.Combine(Root,"DailyPoll-v1.bin");
        if(File.Exists(path)){
            NoLink(path);
            using(var r=new BinaryReader(File.OpenRead(path))){
                long stamp=r.ReadInt64();
                Require(r.BaseStream.Length==8 && stamp>=0 && stamp<=Now,"Check the daily request clock.");
                if(Now-stamp<86400)return false;
            }
        }
        return true;
    }
    static bool RefreshDaily(long hour){
        try{
            if(!DailyDue(hour))return true;
            if(Now>=nextCheck || Pause(PauseSeconds) || Now>=nextCheck)return false;
            // Persist before connecting so failures and restarts cannot burst.
            WriteDailyFile(Path.Combine(Root,"DailyPoll-v1.bin"),delegate(BinaryWriter w){w.Write(Now);});
            string result=Fetch("history?region="+Region+"&house="+House);
            var next=ParseDaily(result,Hour,daily);
            StoreDaily(next);
            lock(exportGate){daily=next;Publish();}
            DailyStatus=DailySummary();
        }catch(WebException ex){
            DailyStatus=DailySummary()+" Daily update failed. Will try again tomorrow.";
            var reply=ex.Response as HttpWebResponse;
            if(reply!=null){
                bool backoff=(int)reply.StatusCode==429 || !String.IsNullOrEmpty(reply.Headers["Retry-After"]);
                if(backoff){
                    Backoff(ex);
                    try{File.WriteAllText(Path.Combine(Root,"MarketRetryAfter.txt"),nextCheck.ToString(Numbers));}
                    catch(IOException){issue="Could not save provider backoff.";}
                    return false;
                }
                reply.Close();
            }
        }catch(OperationCanceledException){return false;}
        catch(Exception){DailyStatus=DailySummary()+" Could not update daily prices. Check your market and local files.";}
        return true;
    }
}
