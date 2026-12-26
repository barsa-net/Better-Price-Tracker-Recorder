// Per-market opt-ins. The three original files remain usable, including
// custom edits. One atomic sidecar stores both switches and extra personal IDs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

static partial class Recorder {
    static readonly object priorityGate=new object();
    static string PriorityPath {get{return Path.Combine(Root,"PriorityGroups.txt");}}
    const string PriorityHeader="BPT priorities 1";
    const int PriorityTextLimit=65535;

    // Small base-item presets. No assumptions about output recipes or rates.
    // The Herbalism subset lets gatherers replace the much larger Alchemy list.
    static readonly Dictionary<string,string> Presets=new Dictionary<string,string>{
        {"Herbalism","13463 # Dreamfoil;13465 # Mountain Silversage;3356 # Kingsblood;13466 # Plaguebloom;13467 # Icecap;13464 # Golden Sansam;13468 # Black Lotus;8846 # Gromsblood;8838 # Sungrass;8839 # Blindweed;8845 # Ghost Mushroom;248821 # Demonsage;248822 # Death Lotus;248823 # Marefoil;2452 # Swiftthistle;3818 # Fadeleaf;3819 # Wintersbite;3821 # Goldthorn;4625 # Firebloom;3358 # Khadgar's Whisker;3369 # Grave Moss;8831 # Purple Lotus;8836 # Arthas' Tears;3357 # Liferoot;8153 # Wildvine;3820 # Stranglekelp;3355 # Wild Steelbloom;2453 # Bruiseweed;2450 # Briarthorn;785 # Mageroyal;2447 # Peacebloom;765 # Silverleaf;2449 # Earthroot;249399 # Frilled Lichen;249424 # Rosecap;249274 # Stranglevine"},
        {"Mining","2770 # Copper Ore;2771 # Tin Ore;2772 # Iron Ore;2775 # Silver Ore;2776 # Gold Ore;3858 # Mithril Ore;7911 # Truesilver Ore;10620 # Thorium Ore;11370 # Dark Iron Ore;12363 # Arcane Crystal"},
        {"Tailoring","2589 # Linen Cloth;2592 # Wool Cloth;4306 # Silk Cloth;4338 # Mageweave Cloth;14047 # Runecloth;14256 # Felcloth;14342 # Mooncloth;2996 # Bolt of Linen Cloth;2997 # Bolt of Woolen Cloth;4305 # Bolt of Silk Cloth;4339 # Bolt of Mageweave;14048 # Bolt of Runecloth"},
        {"Leatherworking","2318 # Light Leather;2319 # Medium Leather;4234 # Heavy Leather;4304 # Thick Leather;8170 # Rugged Leather;15407 # Cured Rugged Hide;15417 # Devilsaur Leather;15416 # Black Dragonscale;8171 # Rugged Hide;8169 # Thick Hide;4235 # Heavy Hide;4232 # Medium Hide;783 # Light Hide"},
        {"Engineering","2835 # Rough Stone;2836 # Coarse Stone;2838 # Heavy Stone;7912 # Solid Stone;12365 # Dense Stone;4357 # Rough Blasting Powder;4364 # Coarse Blasting Powder;4377 # Heavy Blasting Powder;10505 # Solid Blasting Powder;15992 # Dense Blasting Powder;4371 # Bronze Tube;10559 # Mithril Tube;16000 # Thorium Tube;12359 # Thorium Bar;10561 # Mithril Casing"},
        {"Cooking","13755 # Winter Squid;13758 # Raw Redgill;13759 # Raw Nightfin Snapper;13760 # Raw Sunscale Salmon;13888 # Darkclaw Lobster;13889 # Raw Whitescale Salmon;13893 # Large Raw Mightfish;6361 # Raw Rainbow Fin Albacore;6289 # Raw Longjaw Mud Snapper;6291 # Raw Brilliant Smallfish;12208 # Tender Wolf Meat;12207 # Giant Egg;12037 # Mystery Meat;7974 # Zesty Clam Meat"},
        {"Blacksmithing","2840 # Copper Bar;2841 # Bronze Bar;2842 # Silver Bar;3575 # Iron Bar;3576 # Tin Bar;3577 # Gold Bar;3859 # Steel Bar;3860 # Mithril Bar;6037 # Truesilver Bar;11371 # Dark Iron Bar;12359 # Thorium Bar;12360 # Arcanite Bar"}
    };
    static IEnumerable<string> PriorityNames {get{return Lists.Concat(Presets.Keys);}}

    static IEnumerable<int> PriorityIds(string text,string name){
        using(var reader=new StringReader(text)){
            string line;
            int n=0;
            while((line=reader.ReadLine())!=null){
                n++;
                string s=line.Split('#')[0].Trim();
                if(s.Length==0)continue;
                int id;
                Require(int.TryParse(s,out id) && id>0 && id<=10000000,
                    "Check "+name+" line "+n+". Enter one item ID from 1 to 10000000.");
                yield return id;
            }
        }
    }
    sealed class PrioritySelection {
        public string Original,Personal="";
        public HashSet<string> Enabled=new HashSet<string>(Lists);

        public List<int> Collect(Dictionary<string,string> groups,out int skipped){
            Require(Personal.Length<=PriorityTextLimit,"Personal list too long.");
            var selected=new List<int>();
            var seen=new HashSet<int>();
            IEnumerable<int> ids=PriorityIds(Personal,"personal IDs");
            foreach(string name in PriorityNames.Where(Enabled.Contains))
                ids=ids.Concat(PriorityIds(groups[name],name));
            foreach(int id in ids)
                if(seen.Add(id) && selected.Count<PriorityLimit)selected.Add(id);
            skipped=seen.Count-selected.Count;
            return selected;
        }
    }
    static string PriorityFile(string path){
        if(!File.Exists(path))return null;
        NoLink(path);
        return File.ReadAllText(path);
    }
    static PrioritySelection LoadPriorities(){
        NoLink(Root);
        var s=new PrioritySelection{Original=PriorityFile(PriorityPath)};
        if(s.Original==null)return s;
        using(var reader=new StringReader(s.Original)){
            string header=reader.ReadLine(),names=reader.ReadLine();
            Require(header==PriorityHeader && names!=null,"Check PriorityGroups.txt in your archive.");
            s.Enabled=new HashSet<string>(names.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries));
            Require(s.Enabled.IsSubsetOf(PriorityNames),"Unknown group in PriorityGroups.txt. Check your recorder version.");
            s.Personal=reader.ReadToEnd();
        }
        return s;
    }
    static Dictionary<string,string> PriorityGroups(IEnumerable<string> names){
        var groups=new Dictionary<string,string>();
        foreach(string name in names){
            string text;
            if(Presets.TryGetValue(name,out text))groups[name]=text.Replace(";","\r\n");
            else{
                text=PriorityFile(Path.Combine(Root,name));
                Require(text!=null || name=="Items.txt","Missing "+name+". Check your archive.");
                groups[name]=text??"";
            }
        }
        return groups;
    }
    static List<int> ReadPriorities(out int skipped){
        lock(priorityGate){
            var s=LoadPriorities();
            return s.Collect(PriorityGroups(s.Enabled),out skipped);
        }
    }
    static void SavePriorities(PrioritySelection s,Dictionary<string,string> shown){
        lock(priorityGate){
            NoLink(Root);
            var current=PriorityGroups(s.Enabled);
            Require(PriorityFile(PriorityPath)==s.Original && current.All(p=>shown[p.Key]==p.Value),
                "The priority files changed. Close and reopen this window before saving.");
            int skipped;
            s.Collect(current,out skipped);
            Require(skipped==0,"Choose at most "+PriorityLimit+" distinct items.");
            string text=PriorityHeader+"\r\n"+String.Join(",",PriorityNames.Where(s.Enabled.Contains))+"\r\n"+s.Personal;
            string tmp=Path.Combine(Root,".priorities-"+Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(fs,new UTF8Encoding(false)))writer.Write(text);
                if(s.Original!=null)File.Replace(tmp,PriorityPath,null);
                else File.Move(tmp,PriorityPath);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }

    static Form priorityEditor;
    static void EditPriorities(){
        if(priorityEditor!=null){priorityEditor.Activate();return;}
        try{
            PrioritySelection choice;
            Dictionary<string,string> groups;
            lock(priorityGate){
                choice=LoadPriorities();
                groups=PriorityGroups(PriorityNames);
            }
            using(var f=new Form{Icon=BookIcon,Text=Title+" - Priority items",ClientSize=new Size(706,488),
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
                StartPosition=FormStartPosition.CenterScreen,AutoScaleMode=AutoScaleMode.Font}){
                priorityEditor=f;
                var title=new Label{Left=18,Top=16,Width=670,Height=24,Text="Hourly recovery   /   "+Label};
                var help=new Label{Left=18,Top=44,Width=670,Height=40,
                    Text="Full market recording continues for all listed items. Choose items for up to 7 days of missed hourly prices and more detailed sales. Changes take effect on the next scheduled checks."};
                var lists=new GroupBox{Left=18,Top=90,Width=298,Height=326,Text="Priority lists"};
                var check=new CheckedListBox{Left=12,Top=23,Width=274,Height=224,CheckOnClick=true,
                    IntegralHeight=false,BorderStyle=BorderStyle.FixedSingle,AccessibleName="Priority lists"};
                var tip=new Label{Left=12,Top=256,Width=274,Height=63,
                    Text="Untick Alchemy.txt and choose Herbalism to keep herbs and free up slots. Unticking a list keeps the original file intact."};
                lists.Controls.AddRange(new Control[]{check,tip});
                var custom=new GroupBox{Left=328,Top=90,Width=360,Height=164,Text="Personal IDs (checked first)"};
                var sample=new Label{Left=12,Top=22,Width=336,Height=34,Text="Enter one item ID per line. Names after # are optional.\r\nExample   14047  # Runecloth"};
                var edit=new TextBox{Left=12,Top=60,Width=336,Height=92,Multiline=true,AcceptsReturn=true,
                    ScrollBars=ScrollBars.Vertical,MaxLength=PriorityTextLimit,Text=choice.Personal,AccessibleName="Personal IDs"};
                custom.Controls.AddRange(new Control[]{sample,edit});
                var preview=new GroupBox{Left=328,Top=266,Width=360,Height=150};
                var display=new TextBox{Left=12,Top=23,Width=336,Height=115,Multiline=true,ReadOnly=true,
                    ScrollBars=ScrollBars.Vertical,AccessibleName="Preview of selected list"};
                preview.Controls.Add(display);
                var count=new Label{Left=18,Top=430,Width=421,Height=50,UseMnemonic=false};
                var save=new Button{Left=445,Top=434,Width=132,Height=32,Text="Save priorities"};
                var cancel=new Button{Left=588,Top=434,Width=100,Height=32,Text="Cancel",DialogResult=DialogResult.Cancel};
                f.Controls.AddRange(new Control[]{title,help,lists,custom,preview,count,save,cancel});
                f.CancelButton=cancel;
                string[] names=PriorityNames.ToArray();
                foreach(string name in names){
                    string size;
                    try{size=PriorityIds(groups[name],name).Distinct().Count().ToString();}
                    catch(InvalidDataException){size="check file";}
                    check.Items.Add(name+"  ("+size+")",choice.Enabled.Contains(name));
                }
                Action refresh=delegate{
                    choice.Personal=edit.Text;
                    save.Enabled=false;
                    count.ForeColor=Color.Firebrick;
                    try{
                        int extra;
                        int n=choice.Collect(groups,out extra).Count+extra;
                        count.Text=n+" / "+PriorityLimit+" unique items. "+
                            (extra>0?"Remove "+extra+" to save.":n==0?"No priority recovery.":"Duplicates count once.");
                        save.Enabled=extra==0;
                        if(save.Enabled)count.ForeColor=SystemColors.ControlText;
                    }catch(InvalidDataException ex){count.Text=ex.Message;}
                };
                check.ItemCheck+=delegate(object sender,ItemCheckEventArgs e){
                    if(e.NewValue==CheckState.Checked)choice.Enabled.Add(names[e.Index]);
                    else choice.Enabled.Remove(names[e.Index]);
                    refresh();
                };
                check.SelectedIndexChanged+=delegate{
                    if(check.SelectedIndex<0)return;
                    string name=names[check.SelectedIndex];
                    preview.Text="Preview   /   "+name;
                    display.Lines=groups[name].Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0 && !l.StartsWith("#")).ToArray();
                };
                edit.TextChanged+=delegate{refresh();};
                save.Click+=delegate{
                    try{SavePriorities(choice,groups);f.DialogResult=DialogResult.OK;}
                    catch(Exception ex){MessageBox.Show(f,ex.Message,Title);}
                };
                check.SelectedIndex=0;
                refresh();
                f.ShowDialog();
            }
        }catch(Exception ex){MessageBox.Show(ex.Message,Title);}
        finally{priorityEditor=null;}
    }
}
