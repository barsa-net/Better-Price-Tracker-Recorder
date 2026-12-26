// Synthetic whole-house data only. This runs in the recorder's isolated
// offline test process, never in the distributed Windows program.
using System;
using System.IO;
using System.Linq;
using System.Text;

static partial class Recorder {
    static string DailyExample(long day){
        return "{\"region\":\"eu\",\"house\":113,\"set\":\"A\",\"label\":\"PvP\",\"faction\":\"horde\","+
            "\"res\":\"1d\",\"ts\":"+(day*86400)+",\"days\":["+
            ((day-3)*86400)+","+((day-2)*86400)+","+((day-1)*86400)+","+(day*86400)+"],"+
            "\"fields\":[\"minp\",\"mkt\",\"med\",\"qty\"],\"items\":{"+
            "\"14047\":[[31,50,80,15],null,[21,77,99,123],[30,98,100,456]],"+
            "\"13463\":[null,null,[10,24.5,26,17],null],"+
            "\"2589\":[null,null,null,[21,999,999,1]]}}";
    }
    public static void TestDaily(){
        string root=Root,region=Region,summary=DailyStatus;
        string destination=AddOns;
        bool originalPrices=priceReady,originalDemand=demandReady;
        int house=House;
        var old=daily;
        long checkpoint=nextCheck;
        try{
            Root=Directory.CreateDirectory(Path.Combine(TestRecorder.Temp,"daily")).FullName;
            Region="eu";House=113;
            daily=null;
            long day=UtcHour(2026,12,16)/24,hour=day*24+13;
            string source=DailyExample(day);
            var first=ParseDaily(source,hour,null);
            Assert(first.last==day-1 && first.prices.Count==2 &&
                first.output.Contains("[14047]=\""+new string(',',87)+"50,,77,\"") &&
                first.output.Contains("[13463]=\""+new string(',',89)+"25,\"") &&
                !first.output.Contains("[2589]"),"daily UTC completion, sparse prices and decimal rounding");
            var reordered=ParseDaily(source.Replace("\"minp\",\"mkt\"","\"mkt\",\"minp\""),hour,null);
            Assert(reordered.prices[14047][89]==21,"daily fields follow API column names");
            string skipped=source.Replace(","+((day-2)*86400)+",",",")
                .Replace("15],null,[21","15],[21")
                .Replace("null,null,[10","null,[10").Replace("null,null,null,[21","null,null,[21");
            Assert(ParseDaily(skipped,hour,null).output==first.output,"skipped calendar date stays empty");
            first.prices[14047][1]=33; // becomes the 90th day on the next run
            first.prices[14047][0]=44; // expires
            first.Pack();
            var second=ParseDaily(DailyExample(day+1),hour+24,first);
            Assert(second.prices[14047][0]==33 && !second.prices[14047].Contains(44) &&
                second.prices[14047][86]==50 && first.prices[14047][0]==44,"daily retention and immutable refresh");
            StoreDaily(first);
            LoadDaily(hour);
            var text=new StringWriter();
            WriteDaily(text);
            Assert(text.ToString()==first.output && !DailyDue(hour),"daily cache restart and matching output");
            AddOns=Directory.CreateDirectory(Path.Combine(Root,"Interface","AddOns")).FullName;
            priceReady=demandReady=true;
            Publish();
            string code=File.ReadAllText(DataFile).TrimEnd();
            Assert(code.EndsWith(first.output+"}",StringComparison.Ordinal) &&
                code.Contains("region=\"eu\",house=113,prices={") && code.Contains("},salesMarket={"),
                "daily export follows normal hourly and sales sections in the same data file");
            priceReady=originalPrices;demandReady=originalDemand;AddOns=destination;
            var bytes=File.ReadAllBytes(DailyFile);
            foreach(string bad in new[]{
                source.Replace("\"eu\"","\"us\""),source.Replace("113","114"),
                source.Replace("horde","alliance"),source.Replace("PvP","PvE"),
                source.Replace("\"A\"","\"B\""),source.Replace("1d","1h"),
                source.Replace("mkt","minp"),source.Replace("14047","014047"),
                source.Replace("14047","123abc"),source.Replace("14047","10000001"),
                source.Replace(",77,",",100000000000,"),source.Replace(",77,",",-1,"),
                source.Replace(",77,",",\"9;bad()\","),
                source.Replace(",99,123]",",99]"),
                source.Replace(((day-1)*86400).ToString(),((day-2)*86400).ToString()),
                source.Replace(((day-1)*86400).ToString(),((day-1)*86400+1).ToString()),
                source.Replace((day*86400).ToString(),((day+1)*86400).ToString())
            })ExpectBad(delegate{ParseDaily(bad,hour,daily);});
            Assert(bytes.SequenceEqual(File.ReadAllBytes(DailyFile)) && daily.output==first.output,
                "bad response leaves cached and published prices intact");
            Region="us";
            var wrong=new StringWriter();
            WriteDaily(wrong);
            Assert(wrong.ToString()==String.Empty,"daily export is market scoped");
            ExpectBad(delegate{ReadDaily(hour);});
            Region="eu";
            Assert(ReadDaily(hour+90*24)==null,"daily cache expiry");
            foreach(int index in new[]{0,12,20,24,28}){
                var corrupt=(byte[])bytes.Clone();
                for(int k=0;k<(index==28?8:4);k++)corrupt[index+k]=0xff;
                File.WriteAllBytes(DailyFile,corrupt);
                ExpectBad(delegate{ReadDaily(hour);});
            }
            File.WriteAllText(DailyFile,"return os.execute('never')");
            daily=null;
            LoadDaily(hour);
            Assert(daily==null && DailyStatus.Contains("Could not load"),"corrupt daily file does not block hourly export");
            StoreDaily(first);
            LoadDaily(hour);
            nextCheck=Now+3600;
            Assert(DailyDue(hour+24) && RefreshDaily(hour+24) && !DailyDue(hour+24) &&
                daily.output==first.output,"offline request preserves last good cache and persistent throttle");
            var many=new StringBuilder();
            for(int id=20000;id<26200;id++)
                many.Append("\"").Append(id).Append("\":[null,null,[1,2,3,4],null],");
            var bulk=ParseDaily(source.Replace("\"14047\":",many+"\"14047\":"),hour,null);
            Assert(bulk.prices.Count==6202,"bulk market with over six thousand items");
            Console.WriteLine("PASS whole-market daily prices, UTC gaps, rollover, malformed data, isolation, offline restart and throttle");
        }finally{
            priceReady=originalPrices;demandReady=originalDemand;AddOns=destination;
            Root=root;Region=region;House=house;DailyStatus=summary;daily=old;nextCheck=checkpoint;
        }
    }
}
