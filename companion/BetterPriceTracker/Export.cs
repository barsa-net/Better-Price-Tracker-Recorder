// Two independent providers publish one data file by atomic replacement.
// No network text, filenames, item names or executable snippets are copied.
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

static partial class Recorder {
    // Keep the schema-1 data addon compatible in both directions. Only the
    // optional daily field is new. The Windows app has its own version.
    const string Manifest="## Interface: 16001\r\n## Title: Better Price Tracker - Local Data\r\n## Author: Darnast\r\n## Version: 2.0.0\r\n## Notes: Local market data for Better Price Tracker\r\n\r\nData.lua\r\n";
    static string DataDir {get{return Path.Combine(AddOns,"Darnast_BPTData");}}
    static string DataFile {get{return Path.Combine(DataDir,"Data.lua");}}
    static string Toc {get{return Path.Combine(DataDir,"Darnast_BPTData.toc");}}
    static readonly object exportGate=new object();
    static string seasonData="nil";
    // Immutable strings share the active in-memory price archive. Do not
    // build a single multi-hundred-megabyte string for a mature market.
    static SortedDictionary<long,Tuple<bool,string>> priceOutput=new SortedDictionary<long,Tuple<bool,string>>();
    static readonly SortedDictionary<long,string> marketOutput=new SortedDictionary<long,string>();
    static readonly Dictionary<int,string> detailOutput=new Dictionary<int,string>();
    static long salesStamp;
    static bool priceReady,demandReady;

    static long Digits(string s,ref int pos,long max) {
        long n=0;int first=pos;
        while(pos<s.Length && s[pos]>='0' && s[pos]<='9'){
            n=n*10+(s[pos++]-'0');
            if(n>max || pos-first>11)throw new InvalidDataException("Invalid number in archive.");
        }
        if(first==pos || (pos>first+1 && s[first]=='0'))throw new InvalidDataException("Invalid digits in archive.");
        return n;
    }
    static void Expect(string s,ref int pos,char expected) {
        if(pos>=s.Length || s[pos++]!=expected)throw new InvalidDataException("Invalid bucket delimiter.");
    }
    // The legacy buckets are the only strings not derived here from numbers.
    // Validate every field, separator, quote, bucket index and the final end.
    static void ValidateBuckets(string s,bool price) {
        int p=0;
        for(int b=0;b<64;b++){
            if(b!=0)Expect(s,ref p,price?',':';');
            if(price)Expect(s,ref p,'"');
            Expect(s,ref p,',');
            while(p<s.Length && s[p]>='0' && s[p]<='9'){
                long id=Digits(s,ref p,10000000);
                if(id==0 || id%64!=b)throw new InvalidDataException("Invalid item bucket.");
                Expect(s,ref p,':');
                long n=Digits(s,ref p,99999999999);
                if(price && n==0)throw new InvalidDataException("Invalid archived price.");
                if(price && p<s.Length && s[p]==':'){p++;Digits(s,ref p,99999999999);}
                Expect(s,ref p,',');
            }
            if(price)Expect(s,ref p,'"');
        }
        Require(p==s.Length,"Invalid trailing bucket data.");
    }
    static void ExportPrices(){
        lock(exportGate){
            var next=new SortedDictionary<long,Tuple<bool,string>>();
            foreach(var entry in rows){
                string packed=entry.Value.Pack();
                // Loaded rows passed ValidateBuckets on input. Newly packed
                // snapshots are constructed entirely from checked numeric types.
                Require(entry.Key>=0,"Invalid price hour.");
                next.Add(entry.Key,Tuple.Create(entry.Value.full,packed));
            }
            priceOutput=next;
            priceReady=true;Publish();
        }
    }
    static void ExportDemand(Book b,long now) {
        var market=new SortedDictionary<long,string>();
        var sales=new Dictionary<int,string>();
        Require(b.overview>=0 && b.overview<=now,"Invalid sales timestamp.");
        foreach(var m in b.market)if(m.Key>now-720){
            ValidateBuckets(m.Value,false);
            market.Add(m.Key,m.Value.Replace(";","\",\""));
        }
        foreach(var e in b.items){
            var recent=new StringBuilder();var older=new StringBuilder();
            foreach(var p in e.Value.points){
                // Never let a stale detail hide a newer overview. Real gaps
                // within a covered interval remain explicit as before.
                if(p.Key>e.Value.through)continue;
                Flow v=p.Value;
                var s=p.Key>now-720?recent:older;
                s.Append(p.Key).Append(':');
                if(v.sold>=0)s.Append(v.sold);
                s.Append(':');if(v.sure>=0)s.Append(v.sure);
                s.Append(':');if(v.listed>=0)s.Append(v.listed);
                s.Append(',');
            }
            sales.Add(e.Key,recent.ToString()+"\",\""+older.ToString());
        }
        lock(exportGate){
            salesStamp=b.overview;
            marketOutput.Clear();detailOutput.Clear();
            foreach(var pair in market)marketOutput.Add(pair.Key,pair.Value);
            foreach(var pair in sales)detailOutput.Add(pair.Key,pair.Value);
            demandReady=true; Publish();
        }
    }
    static void ProbeOutput(){
        string temp=Path.Combine(DataDir,".test-"+Guid.NewGuid().ToString("N")+".tmp");
        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose))f.WriteByte(0);
        if(File.Exists(DataFile))Require((File.GetAttributes(DataFile)&FileAttributes.ReadOnly)==0,"Data.lua is read-only.");
    }
    static void CheckOutput(){
        Require(Directory.Exists(AddOns),"The selected AddOns folder is missing.");
        Directory.CreateDirectory(DataDir);
        NoLink(DataDir);
        if(File.Exists(Toc)){
            NoLink(Toc);
            Require(File.ReadAllText(Toc)==Manifest,"Unexpected Darnast_BPTData manifest. Check that folder before continuing.");
        }
        if(File.Exists(DataFile)) {
            NoLink(DataFile);
            using(var f=File.OpenText(DataFile))
                Require(f.ReadLine()=="Darnast_BPTData={schema=1,","Unexpected Data.lua in the import folder.");
        }
    }
    static void Publish(){
        // Never replace a working import after a failed archive read, or
        // expose half a file while the other provider is still loading.
        if(!priceReady || !demandReady)return;
        CheckOutput();
        string tmp=Path.Combine(DataDir,".bpt-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var w=new StreamWriter(f,Encoding.ASCII,65536)){
                w.WriteLine("Darnast_BPTData={schema=1,");
                w.WriteLine("region=\""+Region+"\",house="+House+",prices={");
                foreach(var p in priceOutput){
                    w.Write("["+p.Key+"]={full="+(p.Value.Item1?"1":"0")+",rows={");
                    w.Write(p.Value.Item2);
                    w.WriteLine("}},");
                }
                w.WriteLine("},salesMarket={");
                foreach(var m in marketOutput)w.WriteLine("["+m.Key+"]={\""+m.Value+"\"},");
                w.WriteLine("},salesItem={");
                foreach(var d in detailOutput)w.WriteLine("["+d.Key+"]={\""+d.Value+"\"},");
                w.Write("},salesAsOf="+salesStamp+",seasons="+seasonData);
                WriteDaily(w);
                w.WriteLine("}");
            }
            if(File.Exists(DataFile))File.Replace(tmp,DataFile,null);else File.Move(tmp,DataFile);
            if(!File.Exists(Toc)){
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var w=new StreamWriter(f,Encoding.ASCII))w.Write(Manifest);
                File.Move(tmp,Toc);
            }
        } finally {
            if(File.Exists(tmp))File.Delete(tmp);
        }
    }
}
