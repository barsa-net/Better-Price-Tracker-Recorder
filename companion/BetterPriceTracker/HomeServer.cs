// Optional always-on recorder on the home network. The server is Home Ledger, a
// separate program whose README describes the API. It answers at the same paths as
// Auction House and in the same format, so SyncMarket can read from either. The
// server comes first, and Auction House is asked for what the server cannot give.
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

static partial class Recorder {
    const int ServerPort=8471;
    const string ServerRefusal="Home Ledger: "; // Begins every reply that has a reason.
    // Ask Auction House when the server's newest snapshot is this old, or when it
    // still has not finished a day this long after midnight UTC.
    const int ServerStaleHours=3;
    const int ProbeSeconds=300, BadReplySeconds=1800;
    static string ServerFile {get{return Path.Combine(Home,"Server.txt");}}
    static volatile string serverUrl,serverNote="";
    static string ServerLine {get{return serverNote==""?"":serverNote+"\r\n";}}
    static long nextProbe;
    // The tag of the server's newest snapshot that a check has used, and a newer
    // snapshot that ServerNews has found for the next check.
    static string serverTag,news,newsTag;
    static Fetch Direct=Download; // The tests replace it.

    sealed class ServerProblem : Exception {
        internal readonly bool Offline; // No reply at all.
        internal ServerProblem(string message,bool offline):base(message){Offline=offline;}
    }

    // Accepts a bare name or address, or a complete http(s) address without a path.
    static string ServerAddress(string text){
        text=text.Trim().TrimEnd('/');
        if(text.Length==0)return null;
        bool bare=text.IndexOf("://",StringComparison.Ordinal)<0;
        Uri uri;
        Require(Uri.TryCreate(bare?"http://"+text:text,UriKind.Absolute,out uri) &&
            (uri.Scheme==Uri.UriSchemeHttp || uri.Scheme==Uri.UriSchemeHttps) && uri.Host.Length>0 &&
            uri.PathAndQuery=="/" && uri.Fragment=="" && uri.UserInfo=="",
            "Enter the home server's name or IP address, for example 192.168.1.20");
        if(bare && uri.IsDefaultPort && !text.EndsWith(":80",StringComparison.Ordinal))
            uri=new UriBuilder(uri){Port=ServerPort}.Uri;
        return uri.GetLeftPart(UriPartial.Authority);
    }
    static void LoadServer(){
        serverUrl=null;serverNote="";serverTag=null;nextProbe=0;
        try{
            if(!File.Exists(ServerFile))return;
            NoLink(ServerFile);
            serverUrl=ServerAddress(File.ReadAllText(ServerFile));
            if(serverUrl!=null)serverNote="Home server  /  "+serverUrl;
        }catch(Exception ex){serverNote="Home server address ignored. "+ex.Message;}
    }

    // Like Download, null means that the reply with the given tag is still current.
    static string ServerReply(string address,string path,string tag,out string nextTag){
        var request=(HttpWebRequest)WebRequest.Create(address+"/api/m/"+MarketKey+path);
        request.Proxy=null; // A Windows proxy cannot be expected to reach the home network.
        request.UserAgent="Darnast-BetterPriceTracker/"+HomeVersion;
        if(!String.IsNullOrEmpty(tag))request.Headers[HttpRequestHeader.IfNoneMatch]=tag;
        request.AutomaticDecompression=DecompressionMethods.GZip;
        request.AllowAutoRedirect=false;
        request.Timeout=path=="/latest"?5000:30000;request.ReadWriteTimeout=30000;
        nextTag=null;
        try{
            using(var response=(HttpWebResponse)request.GetResponse()){
                // Without automatic redirects, .NET Framework does not throw for a 304.
                if(response.StatusCode==HttpStatusCode.NotModified && !String.IsNullOrEmpty(tag))return null;
                Require(response.StatusCode==HttpStatusCode.OK,"Unexpected reply. Check the address.");
                nextTag=response.Headers["ETag"];
                return ReadResponse(response.GetResponseStream());
            }
        }catch(WebException ex){
            var reply=ex.Response as HttpWebResponse;
            if(reply==null)throw;
            using(reply){
                // The server explains a refusal in one short line of plain text.
                var text=new char[300];
                int length;
                using(var reader=new StreamReader(reply.GetResponseStream(),Encoding.UTF8))length=reader.ReadBlock(text,0,text.Length);
                string reason=new string(text,0,length);
                throw new InvalidDataException(reason.StartsWith(ServerRefusal,StringComparison.Ordinal)?
                    reason.Substring(ServerRefusal.Length).Trim():
                    "Unexpected reply "+(int)reply.StatusCode+". Check the address, and that Home Ledger is up to date.");
            }
        }
    }
    static string AskServer(string address,string path,string tag,out string nextTag){
        for(int attempt=0;;attempt++){
            try{return ServerReply(address,path,tag,out nextTag);}
            catch(Exception ex){
                // Forgive one lost connection, such as Wi-Fi waking up.
                bool lost=ex is WebException || ex is IOException;
                if(attempt==0 && lost && !Stop.WaitOne(1500))continue;
                throw new ServerProblem(ex.Message,lost);
            }
        }
    }
    // The address can change while a check or probe is running.
    static void Note(string address,string text){if(address==serverUrl)serverNote=text;}
    static void GoDirect(string address,Exception ex){
        Note(address,"Home server not used, downloading directly  /  "+address+"  /  "+ex.Message);
    }

    // A cheap question between the hourly checks. True when there is a new snapshot.
    static bool ServerNews(){
        string address=serverUrl;
        if(address==null)return false;
        nextProbe=Now+ProbeSeconds;
        try{
            news=AskServer(address,"/latest",serverTag,out newsTag);
            return news!=null;
        }catch(ServerProblem ex){
            serverTag=null; // The first good reply then starts a check.
            GoDirect(address,ex);
            return false;
        }
    }
    // False when this check has to go to Auction House directly.
    static bool CheckServer(){
        string address=serverUrl;
        if(address==null)return false;
        var source=new ServerFirst(address,news,newsTag);
        news=newsTag=null;
        nextProbe=Now+ProbeSeconds;
        nextCheck=Now+3600+jitter.Next(60);
        try{SyncMarket(source.Get);return true;}
        catch(ServerProblem ex){GoDirect(address,ex);return false;}
    }
    // When Auction House may be asked directly, as Check saves it. Requests of both
    // share this budget, also after a restart.
    static long DirectTime(){
        long time;
        return File.Exists(TimerPath) && long.TryParse(File.ReadAllText(TimerPath),out time)?time:0;
    }

    // The source of one check.
    sealed class ServerFirst {
        readonly string address;
        string latest,latestTag,state;
        bool offline,direct,behind;
        int dates;
        internal ServerFirst(string address,string latest,string latestTag){
            this.address=address;this.latest=latest;this.latestTag=latestTag;
        }
        internal string Get(string path,string tag,out string nextTag){
            if(path=="/latest")return Latest(tag,out nextTag);
            nextTag=null;
            return GetDay(path);
        }
        string Latest(string tag,out string nextTag){
            string json=latest;nextTag=latestTag;
            serverTag=null;
            if(json==null)json=AskServer(address,"/latest",tag,out nextTag);
            var index=ReadIndex();
            long mine=index==null?0:index.Stamp,stamp=mine; // A 304 is about what this PC has.
            string used=json==null?tag:nextTag;
            if(json!=null){
                SnapshotIndex sent;
                try{new Feed(json).Latest(Hour,out sent);}
                catch(Exception ex){
                    nextProbe=Now+BadReplySeconds;
                    throw new ServerProblem(ex.Message,false);
                }
                // After a pause the server can be behind what this PC has downloaded itself.
                stamp=sent.Stamp;
                if(stamp<mine)json=nextTag=null;
            }
            serverTag=used;
            state="Home server  /  "+address+"  /  checked "+DateTime.Now.ToString("dd MMM HH:mm");
            behind=stamp<=Hour-ServerStaleHours;
            if(behind){
                // Keep the server for what it has, and ask Auction House for the rest.
                state+="  /  Nothing newer than "+Local(stamp);
                string reply,replyTag;
                if(AskDirect("/latest",tag,out reply,out replyTag) && reply!=null){
                    try{
                        SnapshotIndex sent;
                        new Feed(reply).Latest(Hour,out sent);
                        if(sent.Stamp>=Math.Max(stamp,mine)){json=reply;nextTag=replyTag;}
                    }catch(Exception){} // Damaged. Keep what the server has.
                }
            }
            Note(address,state);
            return json;
        }
        string GetDay(string path){
            long date=ParseDate(path.Substring(5));
            string json=null,next;
            if(!offline){
                try{json=AskServer(address,path,null,out next);}
                catch(ServerProblem ex){
                    offline=ex.Offline;
                    if(offline){serverTag=null;GoDirect(address,ex);}
                }
            }
            if(json!=null){
                try{
                    // The server finishes a day soon after midnight, unless it has a problem.
                    if(new Feed(json).History(date,Hour).Complete || !behind && Hour<(date+1)*24+ServerStaleHours)return json;
                }catch(Exception){json=null;} // A damaged reply. Only checked numbers get further.
            }
            string reply;
            if(!AskDirect(path,null,out reply,out next) || reply==null)return Unfinished(json);
            if(json!=null){
                try{new Feed(reply).History(date,Hour);}catch(Exception){return json;}
            }
            if(!offline)Note(address,state+"  /  "+ ++dates+" UTC date(s) downloaded directly");
            return reply;
        }
        // False while Auction House may not be asked, or needs a pause.
        bool AskDirect(string path,string tag,out string reply,out string nextTag){
            reply=nextTag=null;
            if(Stop.WaitOne(0))return false;
            if(!direct){
                long time=DirectTime();
                if(time>Now){nextCheck=Math.Min(nextCheck,time);return false;}
                nextCheck=Math.Max(nextCheck,Now+3600);
                WriteText(TimerPath,nextCheck.ToString(CultureInfo.InvariantCulture));
                direct=true;
            }
            try{reply=Direct(path,tag,out nextTag);return true;}
            catch(InvalidDataException){return false;}
            catch(Exception ex){
                var web=ex as WebException;
                if(web==null && !(ex is IOException))throw;
                var response=web==null?null:web.Response as HttpWebResponse;
                if(response!=null && response.StatusCode==HttpStatusCode.NotFound && response.Headers["Retry-After"]==null){
                    response.Close();return false;
                }
                // Auction House needs a pause. The server can still have the older dates.
                long hourly=nextCheck;
                if(web!=null)Backoff(web);
                WriteText(TimerPath,Math.Max(nextCheck,Now+3600).ToString(CultureInfo.InvariantCulture));
                nextCheck=hourly;
                direct=false;
                return false;
            }
        }
        // SyncMarket counts a date without data as unavailable and asks again at the next check.
        static string Unfinished(string json){
            Require(json!=null,"Not on the home server.");
            return json;
        }
    }

    static string TestServer(string address){
        try{
            string tag;
            SnapshotIndex sent;
            new Feed(AskServer(address,"/latest",null,out tag)).Latest(Hour,out sent);
            return "Connected to "+address+"\r\n"+Label+"  /  latest full snapshot "+Local(sent.Stamp);
        }catch(Exception ex){return "Could not use "+address+"\r\n"+ex.Message;}
    }
    static void EditServer(){
        using(var f=new Form{Icon=BookIcon,Text=Title+" - Home server",ClientSize=new Size(480,236),
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
            StartPosition=FormStartPosition.CenterScreen,AutoScaleMode=AutoScaleMode.Font}){
            var help=new Label{Left=18,Top=16,Width=444,Height=66,
                Text="Read prices and sales from your own always-on recorder. When it cannot be reached or lacks a date, this PC downloads directly from Auction House.\r\nLeave the address blank to turn this off."};
            var label=new Label{Left=18,Top=88,Width=444,Height=18,Text="Name or IP address, for example 192.168.1.20"};
            var box=new TextBox{Left=18,Top=108,Width=338,Text=serverUrl??"",AccessibleName="Home server address"};
            var test=new Button{Left=366,Top=106,Width=96,Height=26,Text="Test"};
            var result=new Label{Left=18,Top=142,Width=444,Height=46,UseMnemonic=false};
            var save=new Button{Left=254,Top=194,Width=100,Height=30,Text="Save"};
            var cancel=new Button{Left=362,Top=194,Width=100,Height=30,Text="Cancel",DialogResult=DialogResult.Cancel};
            f.Controls.AddRange(new Control[]{help,label,box,test,result,save,cancel});
            f.AcceptButton=save;f.CancelButton=cancel;
            test.Click+=async delegate{
                test.Enabled=false;result.Text="Connecting...";
                string text=box.Text,message;
                try{
                    string address=ServerAddress(text);
                    message=address==null?"Enter an address first.":await Task.Run(()=>TestServer(address));
                }catch(Exception ex){message=ex.Message;}
                if(f.IsDisposed)return;
                result.Text=message;test.Enabled=true;
            };
            save.Click+=delegate{
                try{
                    string address=ServerAddress(box.Text);
                    if(address==null)File.Delete(ServerFile);
                    else WriteText(ServerFile,address);
                    LoadServer();
                    f.DialogResult=DialogResult.OK;
                }catch(Exception ex){MessageBox.Show(f,ex.Message,Title);}
            };
            f.ShowDialog();
        }
    }
}
