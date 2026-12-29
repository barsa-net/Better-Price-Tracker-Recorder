using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Json=System.Collections.Generic.Dictionary<string,object>;

static partial class Recorder {
    static string AddOns,Root,Region;
    static int House;
    static bool mappingChecked,changeSettings;
#if BPT_TEST
    static string Home {get{return TestRecorder.Temp;}}
#else
    static string Home {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Darnast","BetterPriceTracker");}}
#endif
    // Umbral /houses and auctionhouse.tk.gg/data/ identify the same houses.
    // Both roleplay Alliance IDs are higher than the original Horde IDs.
    // Keep an explicit allowlist. Group 3 and neutral houses are not supported.
    sealed class RealmMarket {
        public readonly string Set,Ruleset,Name;
        public readonly int Group,Alliance,Horde;
        public readonly string[] Labels;
        public RealmMarket(string set,string ruleset,string name,int group,int alliance,int horde,params string[] labels){
            Set=set;Ruleset=ruleset;Name=name;Group=group;Alliance=alliance;Horde=horde;Labels=labels;
        }
        public string Describe(string region,int house){
            return region.ToUpperInvariant()+" "+Name+" "+(house==Alliance?"Alliance":"Horde")+" ("+house+")";
        }
    }
    static readonly RealmMarket[] Markets={
        new RealmMarket("A","pvp","PvP",1,110,113),
        new RealmMarket("B","normal","Normal",2,111,114,"PvE"),
        new RealmMarket("D","rp","RP",4,119,120,"Roleplay"),
        new RealmMarket("E","rppvp","RP-PvP",5,123,124,"Roleplay PvP","RP PvP","RPPvP")
    };
    static RealmMarket selectedMarket;
    static bool KnownMarketKey(string key){
        if(key.Length!=5 || (key.Substring(0,2)!="EU" && key.Substring(0,2)!="US"))return false;
        string id=key.Substring(2);
        return Array.Exists(Markets,m=>id==m.Alliance.ToString() || id==m.Horde.ToString());
    }
    static string Key {get{return Region.ToUpperInvariant()+House;}}
    static string Faction {get{return House==selectedMarket.Alliance?"alliance":"horde";}}
    static string Set {get{return selectedMarket.Set;}}
    static string Label {get{return selectedMarket.Describe(Region,House);}}
    static bool CorrectLabel(string label){return label==selectedMarket.Name || Array.IndexOf(selectedMarket.Labels,label)>=0;}
    static bool CorrectRuleset(Json d){
        return !d.ContainsKey("ruleset") || d["ruleset"] as string==selectedMarket.Ruleset;
    }
    // The snapshot and daily endpoints include full market metadata. The
    // per-item hourly endpoint identifies a market by region and house alone.
    static bool PriceMarket(Json d,bool full){
        return (string)d["region"]==Region && Number(d["house"])==House && CorrectRuleset(d) &&
            ((!full && !d.ContainsKey("set")) || d["set"] as string==Set) &&
            ((!full && !d.ContainsKey("faction")) || d["faction"] as string==Faction) &&
            ((!full && !d.ContainsKey("label")) || CorrectLabel(d["label"] as string));
    }
    static readonly string[] Lists={"Items.txt","Alchemy.txt","Enchanting.txt"};
    static void SetMarket(string region,int house){
        var match=Array.Find(Markets,m=>m.Alliance==house || m.Horde==house);
        Require((region=="eu" || region=="us") && match!=null,"Unsupported market.");
        selectedMarket=match;Region=region;House=house;Root=Path.Combine(Home,Key);
        mappingChecked=false;
        rows=null;checkedTo=null;dirty=false;
        daily=null;DailyStatus="Daily history pending.";
        profiles=null;seasonData="nil";
        priceReady=demandReady=false;salesStamp=0;
        marketOutput.Clear();detailOutput.Clear();priceOutput.Clear();
        ForgetServer();
    }
    static void CheckMapping(string body){
        mappingChecked=false;
        var d=(Json)new JavaScriptSerializer{MaxJsonLength=1000000,RecursionLimit=16}.DeserializeObject(body);
        Require(d.ContainsKey("region") && (string)d["region"]==Region,"Wrong region in house list.");
        bool found=false;
        foreach(Json set in (object[])d["sets"]) {
            if((string)set["set"]!=Set)continue;
            var houses=set["houses"] as Json;
            Require(!found && CorrectLabel(set["label"] as string) && CorrectRuleset(set) &&
                houses!=null && houses.ContainsKey(Faction) && Number(houses[Faction])==House &&
                (!houses.ContainsKey("alliance") || Number(houses["alliance"])==selectedMarket.Alliance) &&
                (!houses.ContainsKey("horde") || Number(houses["horde"])==selectedMarket.Horde),
                "Umbral Market house mapping has changed. Check the selected market.");
            found=true;
        }
        Require(found,"No matching Umbral Market house.");
        mappingChecked=true;
    }
    static void NoLink(string path){
        Require((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Choose a local, unlinked folder and files.");
    }
    static void SelectDestination(string path){
        Require(!String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) &&
            !path.StartsWith(@"\\"),"Choose a local WoW Forever AddOns folder.");
        var d=new DirectoryInfo(path);
        Require(d.Exists && d.Name.Equals("AddOns",StringComparison.OrdinalIgnoreCase) && d.Parent!=null &&
             d.Parent.Name.Equals("Interface",StringComparison.OrdinalIgnoreCase),"Choose WoW Forever's Interface\\AddOns folder.");
        NoLink(d.FullName);
        string tree=d.FullName.TrimEnd('\\')+"\\";
        Require(Application.ExecutablePath.IndexOf(@"\Interface\AddOns\",StringComparison.OrdinalIgnoreCase)<0 &&
            !Application.ExecutablePath.StartsWith(tree,StringComparison.OrdinalIgnoreCase) &&
            !Home.StartsWith(tree,StringComparison.OrdinalIgnoreCase),"Keep the recorder outside AddOns.");
        AddOns=d.FullName;
    }
    static void CopySafe(string source,string target){
        NoLink(source);
        File.Copy(source,target,false);
        File.SetAttributes(target,FileAttributes.Normal);
    }
    static void DefaultList(string name,string target){
        using(var stream=typeof(Recorder).Assembly.GetManifestResourceStream(name)){
            if(stream==null){
                CopySafe(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name),target);
                return;
            }
            using(var f=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.CopyTo(f);
        }
    }
    static void FirstArchive(string legacy){
        if(Directory.Exists(Root)){
            NoLink(Root);
            Require(String.IsNullOrEmpty(legacy),"An archive for this market already exists. No files were overwritten.");
            return;
        }
        bool importing=!String.IsNullOrWhiteSpace(legacy);
        if(importing){
            Require(Key=="EU113","Legacy installations are EU PvP Horde only.");
            NoLink(legacy);
            string guard=Path.Combine(legacy,"Recorder.lock");
            if(File.Exists(guard)){
                try{using(var check=new FileStream(guard,FileMode.Open,FileAccess.Read,FileShare.None)){}}
                catch(IOException){throw new InvalidDataException("Close the old recorder before importing.");}
            }
            Require(File.Exists(Path.Combine(legacy,"Hourly.lua")),"Choose the old Better Price Tracker folder containing Hourly.lua.");
        }
        // Stage next to the market directory. Interrupted copies are never
        // mistaken for a completed import, and the old folder stays untouched.
        string final=Root;
        string staging=Path.Combine(Home,Key+"-staging-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try{
            Root=staging;
            foreach(string name in Lists){
                string destination=Path.Combine(Root,name);
                if(importing && File.Exists(Path.Combine(legacy,name)))CopySafe(Path.Combine(legacy,name),destination);
                else DefaultList(name,destination);
            }
            if(importing){
                foreach(string name in new[]{"Hourly.lua","Hourly.lua.bak"}){
                    var old=Path.Combine(legacy,name);
                    if(File.Exists(old))CopySafe(old,Path.Combine(Root,name));
                }
                string history=Path.Combine(legacy,"BPT-History-EU113");
                if(Directory.Exists(history)){
                    NoLink(history);
                    CheckFolder();
                    foreach(string source in Directory.EnumerateFiles(history)){
                        string name=Path.GetFileName(source);
                        if(Regex.IsMatch(name,@"\A(?:BPT113-[0-9]{6,9}|Demand113-v2)\.csv\.gz\z"))
                            CopySafe(source,Path.Combine(Cold,name));
                    }
                }
                // Read the copies only. Do not execute or copy old scripts.
                Load(Hour);rows=null;
                ReadBook(Hour);
            }
            Watch();
            Directory.Move(staging,final);
        }finally{Root=final;}
    }
    static string PickFolder(string title,string start){
        using(var d=new FolderBrowserDialog{Description=title,ShowNewFolderButton=false}){
            if(Directory.Exists(start))d.SelectedPath=start;
            return d.ShowDialog()==DialogResult.OK?d.SelectedPath:null;
        }
    }
    static bool Setup(bool quiet,bool force){
        string settings=Path.Combine(Home,"setup.txt");
        string[] saved=File.Exists(settings)?File.ReadAllLines(settings):new string[0];
        if(!force && saved.Length==3){
            try{
                SetMarket(saved[0],int.Parse(saved[1]));
                SelectDestination(saved[2]);
                Require(Directory.Exists(Root),"Local archive missing. Restore it from backup or choose a new market.");
                NoLink(Root);
                CheckOutput();
                return true;
            }catch(Exception ex){
                if(quiet)throw;
                MessageBox.Show(ex.Message,Title);
            }
        }
        if(quiet)throw new InvalidDataException("Run the recorder interactively once to set up a market.");
        var keys=new List<string>();
        using(var f=new Form{Icon=BookIcon,Text=Title+" "+Release+" - Windows recorder",ClientSize=new Size(590,325),
              FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterScreen,AutoScaleMode=AutoScaleMode.Font}){
            var prompt=new Label{Left=18,Top=15,Width=560,Height=39,Text="Select your WoW Forever folder ending in Interface\\AddOns.\r\nOnly the separate Darnast_BPTData import will be written there."};
            var folder=new TextBox{Left=18,Top=58,Width=445,Text=saved.Length==3?saved[2]:""};
            var browse=new Button{Text="Browse...",Left=468,Top=56,Width=100};
            var label=new Label{Left=18,Top=95,Width=545,Text="Which market do you play on?"};
            var market=new ComboBox{Left=18,Top=118,Width=549,DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=16};
            foreach(var region in new[]{"eu","us"})foreach(var realm in Markets)foreach(int house in new[]{realm.Alliance,realm.Horde}){
                market.Items.Add(realm.Describe(region,house));keys.Add(region.ToUpperInvariant()+house);
                if(saved.Length==3 && saved[0]==region && saved[1]==house.ToString())market.SelectedIndex=keys.Count-1;
            }
            var info=new Label{Left=18,Top=157,Width=550,Height=68,Text="Price history and sales estimates are stored in your local Windows profile.\r\nFor EU PvP Horde, you can copy a previous recorder archive during setup.\r\nChange automatic startup later from the green book in the tray."};
            var credit=new Label{Left=18,Top=229,Width=553,Height=40,Text="Data by Umbral Market   https://umbralmarket.com/forever\r\nEstimated sales   https://auctionhouse.tk.gg/data/"};
            var apply=new Button{Text="Start recording",Left=326,Top=277,Width=130,Height=30};
            var cancel=new Button{Text="Cancel",Left=467,Top=277,Width=100,Height=30,DialogResult=DialogResult.Cancel};
            f.Controls.AddRange(new Control[]{prompt,folder,browse,label,market,info,credit,apply,cancel});
            f.AcceptButton=apply;f.CancelButton=cancel;
            browse.Click+=delegate{var choice=PickFolder(prompt.Text,folder.Text);if(choice!=null)folder.Text=choice;};
            apply.Click+=delegate{
                try{
                    Require(market.SelectedIndex>=0,"Select a market first.");
                    var k=keys[market.SelectedIndex];
                    SetMarket(k.Substring(0,2).ToLowerInvariant(),int.Parse(k.Substring(2)));
                    SelectDestination(folder.Text.Trim().Trim('"'));
                    string old=null;
                    if(Key=="EU113" && !Directory.Exists(Root)){
                        var copy=MessageBox.Show("Copy an earlier EU PvP Horde recorder archive and priority lists? Close the old recorder first. Choose Yes to select the old addon folder or a backup. No starts a new archive.",Title,MessageBoxButtons.YesNoCancel);
                        if(copy==DialogResult.Cancel)return;
                        if(copy==DialogResult.Yes){
                            old=PickFolder("Select the existing folder that contains Hourly.lua",Path.Combine(AddOns,"Darnast_BetterPriceTracker"));
                            if(old==null)return;
                        }
                    }
                    apply.Enabled=false;f.UseWaitCursor=true;
                    CheckOutput();
                    ProbeOutput();
                    FirstArchive(old);
                    File.WriteAllLines(settings+".tmp",new[]{Region,House.ToString(),AddOns},Encoding.UTF8);ReplaceFile(settings);
                    f.DialogResult=DialogResult.OK;
                }catch(Exception ex){MessageBox.Show(ex.Message,Title);}
                finally{apply.Enabled=true;f.UseWaitCursor=false;}
            };
            return f.ShowDialog()==DialogResult.OK;
        }
    }
}
