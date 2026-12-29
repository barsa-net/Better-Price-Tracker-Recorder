// Synthetic replies for EU Normal Alliance (111). The tests never contact a provider.
using System;
using System.Text.RegularExpressions;

static class FakeProviders {
    public static int MarketCalls,ItemCalls;
    const int Price=2000; // The servers of TestClient have 1000.

    public static string Reply(string url){
        bool item=Regex.IsMatch(url,"/history/[0-9]|/item/[0-9]");
        if(item)ItemCalls++;else MarketCalls++;
        long hour=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/3600;
        if(url=="https://umbralmarket.com/api/forever/v1/houses?region=eu")
            return "{\"region\":\"eu\",\"sets\":[{\"set\":\"B\",\"label\":\"PvE\",\"houses\":{\"alliance\":111,\"horde\":114,\"neutral\":117}}]}";
        if(url=="https://umbralmarket.com/api/forever/v1/items?region=eu&set=B&faction=alliance")
            return Market+",\"ts\":"+hour*3600+",\"fields\":[\"id\",\"mkt\",\"bkey\",\"qty\"],\"rows\":["+
                "[13463,"+Price+",\"\",7],[13465,"+(Price+1)+",\"\",0]]}";
        if(url=="https://umbralmarket.com/api/forever/v1/history?region=eu&house=111")
            return Market+",\"res\":\"1d\",\"ts\":"+hour*3600+",\"days\":["+(hour/24-1)*86400+"],\"fields\":[\"mkt\"],\"items\":{\"13463\":[["+(Price+2)+"]]}}";
        Match m=Regex.Match(url,@"\Ahttps://umbralmarket\.com/api/forever/v1/history/([0-9]+)\?region=eu&house=111&period=7d\z");
        if(m.Success)
            return "{\"region\":\"eu\",\"house\":111,\"item\":"+m.Groups[1].Value+",\"bkey\":\"\",\"period\":\"7d\",\"res\":\"1h\",\"fields\":[\"ts\",\"mkt\",\"qty\"],"+
                "\"points\":[["+(hour-5)*3600+","+(Price+3)+",4]]}";
        m=Regex.Match(url,@"\Ahttps://auctionhouse\.tk\.gg/api/m/eu-2-111(?:/item/([0-9]+)\?hours=[0-9]+)?\z");
        if(!m.Success)throw new InvalidOperationException("Unexpected request "+url);
        string house="{\"house\":{\"key\":\"eu-2-111\",\"region\":\"eu\",\"house\":111,\"grp\":2,\"faction\":\"alliance\",\"snapshot\":"+hour*3600000+"},";
        if(!item)return house+"\"t\":"+hour*3600000+",\"hours\":24,\"items\":[{\"id\":13463,\"v\":[6,"+(Price+4)+"]}]}";
        return house+"\"method\":{\"v\":2,\"since\":0},\"item\":{\"id\":"+m.Groups[1].Value+"},\"series\":{\"t\":["+(hour-1)*3600000+","+hour*3600000+
            "],\"sold\":[5,"+(Price+5)+"],\"listed\":[10,20],\"sure\":[1,2]}}";
    }
    const string Market="{\"region\":\"eu\",\"house\":111,\"faction\":\"alliance\",\"set\":\"B\",\"label\":\"PvE\",\"ruleset\":\"normal\"";
}
