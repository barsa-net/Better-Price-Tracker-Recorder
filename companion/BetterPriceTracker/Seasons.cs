using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

// Only the two partial boundary weeks need individual hours in the game.
// Rebuild the middle weeks when a week rolls over or the recorder restarts.
// Keep all generated data separate from the source archives.
static partial class Recorder {
    static readonly CultureInfo Numbers=CultureInfo.InvariantCulture;
    static long cachedBegin,cachedEnd;
    static Dictionary<int,string> profiles;
    struct Reading {
        public int slot;
        public long price,units; // -1 means unknown
    }
    struct Cell {
        public int n,m;
        public double p,pp,q;
    }
    static DateTime RealmAt(long h) {
        DateTime utc=DateTimeOffset.FromUnixTimeSeconds(h*3600).UtcDateTime;
        // Same EU rule as Common.lua, independent of the PC time zone.
        DateTime spring=new DateTime(utc.Year,3,31,1,0,0,DateTimeKind.Utc);
        DateTime autumn=new DateTime(utc.Year,10,31,1,0,0,DateTimeKind.Utc);
        bool summer=utc>=spring.AddDays(-(int)spring.DayOfWeek) && utc<autumn.AddDays(-(int)autumn.DayOfWeek);
        return utc.AddHours(summer?2:1);
    }
    static int Slot(long h) {
        DateTime t=RealmAt(h);
        return ((int)t.DayOfWeek+6)%7*24+t.Hour;
    }
    static long Monday(long h) {
        long start=h-Slot(h);
        // The offset can have changed since Monday.
        if(Slot(start)==167)return start+1;
        if(Slot(start)==1)return start-1;
        return start;
    }
    static double Mid(List<long> a) {
        a.Sort();
        return (a[(a.Count-1)/2]+a[a.Count/2])/2.0;
    }
    static void ReadHours(long first,long until,Action<long,int,Reading> add) {
        for(long h=first;h<until;h++) {
            if(Stop.WaitOne(0))throw new OperationCanceledException();
            string path=Path.Combine(Cold,"BPT"+House+"-"+h+".csv.gz");
            if(!File.Exists(path))continue;
            Require((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Linked history file.");
            int slot=Slot(h);
            using(var gz=new GZipStream(File.OpenRead(path),CompressionMode.Decompress))
                ReadCold(gz,h,delegate(int id,long p,long q,bool full){
                    if(q!=0)add(h,id,new Reading{slot=slot,price=p,units=q});
                });
        }
    }
    // Calls back with item, price, listed units (-1 = unknown) and scan type.
    static void ReadCold(Stream text,long h,Action<int,long,long,bool> add) {
        char[] comma={','};
        string stamp=DateTimeOffset.FromUnixTimeSeconds(h*3600).ToString("yyyy-MM-ddTHH:00:00Z",Numbers);
        var ids=new HashSet<int>();
        using(var reader=new StreamReader(text,Encoding.ASCII)) {
            Require(reader.ReadLine()=="utc_hour,item_id,cheapest_15pct_copper,listed_units,full_snapshot,source,item_url","Unexpected history header.");
            string line;
            while((line=reader.ReadLine())!=null) {
                var a=line.Split(comma,6);
                int id=0;
                long p=0,q=-1;
                Require(a.Length==6 && a[0]==stamp && (a[4]=="1" || a[4]=="0") &&
                    int.TryParse(a[1],NumberStyles.None,Numbers,out id) && id>0 && id<=10000000 && ids.Add(id) &&
                    long.TryParse(a[2],NumberStyles.None,Numbers,out p) && p>0 && p<=99999999999 &&
                    (a[3]=="" || (long.TryParse(a[3],NumberStyles.None,Numbers,out q) && q<=99999999999)),
                    "Invalid history row at "+stamp);
                add(id,p,q,a[4]=="1");
            }
        }
    }
    static Dictionary<int,string> BuildProfiles(long first,long until) {
        var totals=new Dictionary<int,Cell[]>();
        for(long start=first;start<until;) {
            long end=Monday(start+180);
            var week=new Dictionary<int,List<Reading>>();
            ReadHours(start,end,delegate(long h,int id,Reading r) {
                List<Reading> list;
                if(!week.TryGetValue(id,out list))week[id]=list=new List<Reading>();
                if(list.Count>0 && list[list.Count-1].slot==r.slot)list[list.Count-1]=r;
                else list.Add(r);
            });
            foreach(var pair in week) {
                if(pair.Value.Count<24)continue;
                var prices=new List<long>();
                var units=new List<long>();
                foreach(var r in pair.Value) {
                    prices.Add(r.price);
                    if(r.units>0)units.Add(r.units);
                }
                double basePrice=Mid(prices),baseUnits=units.Count>=12?Mid(units):0;
                Cell[] cells;
                if(!totals.TryGetValue(pair.Key,out cells))totals[pair.Key]=cells=new Cell[168];
                foreach(var r in pair.Value) {
                    double p=Math.Min(.35,Math.Max(-.35,r.price/basePrice-1));
                    int i=r.slot;
                    cells[i].n++;cells[i].p+=p;cells[i].pp+=p*p;
                    if(baseUnits>0 && r.units>0) {
                        cells[i].m++;
                        cells[i].q+=Math.Min(1,r.units/baseUnits-1);
                    }
                }
            }
            start=end;
        }
        var result=new Dictionary<int,string>();
        foreach(var pair in totals) {
            var s=new StringBuilder();
            for(int i=0;i<168;i++) {
                Cell c=pair.Value[i];
                if(c.n==0)continue;
                s.AppendFormat(Numbers,"{0}:{1}:{2}:{3}:{4}:{5},",i+1,c.n,(long)Math.Round(c.p*10000),
                    (long)Math.Round(c.pp*1000000),c.m,(long)Math.Round(c.q*10000));
            }
            result[pair.Key]=s.ToString();
        }
        return result;
    }
    static void ExportSeasons(long now) {
        // Until the US realm offset and DST are known to match the client, use the
        // active 720 UTC hours only. Never mix EU time slots into a US heatmap.
        if(Region!="eu")return;
        long first=FirstHour(now),active=now-ActiveHours+1;
        long begin=Monday(first+180),end=Monday(active);
        var edge=new Dictionary<int,StringBuilder>();
        bool cold=Directory.Exists(Cold);
        if(cold) {
            CheckFolder();
            if(profiles==null || begin!=cachedBegin || end!=cachedEnd) {
                profiles=BuildProfiles(begin,end);
                cachedBegin=begin;cachedEnd=end;
            }
            Action<long,int,Reading> add=delegate(long h,int id,Reading r) {
                StringBuilder s;
                if(!edge.TryGetValue(id,out s))edge[id]=s=new StringBuilder();
                s.AppendFormat(Numbers,"{0}:{1}:",h,r.price);
                if(r.units>0)s.Append(r.units.ToString(Numbers));
                s.Append(',');
            };
            ReadHours(first,begin,add);
            ReadHours(end,active,add);
        } else profiles=null;
        var output=new StringBuilder();
        if(cold) {
            output.AppendFormat(Numbers,"{{asof={0},first={1},begin={2},last={3},items={{",now,first,begin,end-1);
            foreach(var pair in profiles)output.AppendFormat(Numbers,"\n[{0}]=\"{1}\",",pair.Key,pair.Value);
            output.Append("},edge={");
            foreach(var pair in edge)output.AppendFormat(Numbers,"\n[{0}]=\"{1}\",",pair.Key,pair.Value);
            output.Append("}}");
        }
        lock(exportGate){seasonData=cold?output.ToString():"nil";}
    }
}
