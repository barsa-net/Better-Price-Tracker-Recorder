// Synthetic market folder only. Exercise the same parser and save path as the form.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

static partial class Recorder {
    public static void TestPriorities(){
        string previous=Root;
        Root=Path.Combine(TestRecorder.Temp,"priority-test");
        try{
            FirstArchive(null);
            string items=Path.Combine(Root,"Items.txt");
            string alchemy=Path.Combine(Root,"Alchemy.txt");
            string enchanting=Path.Combine(Root,"Enchanting.txt");
            string[] before=Lists.Select(name=>File.ReadAllText(Path.Combine(Root,name))).ToArray();
            var old=LoadPriorities();
            var groups=PriorityGroups(PriorityNames);
            int skipped;
            var ids=ReadPriorities(out skipped);
            Assert(skipped==0 && ids.Count==195 && ids.First()==13463 && !File.Exists(PriorityPath),"preserve old watchlists");
            Assert(Presets.Count==7 && Presets.Keys.All(k=>PriorityIds(groups[k],k).Distinct().Count()>=10),"preset coverage");
            old.Enabled.Add("Mining");
            old.Collect(groups,out skipped);
            Assert(skipped>0,"show priority overflow before save");
            ExpectBad(delegate{SavePriorities(old,groups);});
            Assert(!File.Exists(PriorityPath),"refuse silent truncation");
            old.Enabled.Clear();
            old.Enabled.UnionWith(Presets.Keys);
            old.Personal="11176 # personal\r\n14047   # duplicate\r\n11176\r\n# ignored\r\n";
            SavePriorities(old,groups);
            ids=ReadPriorities(out skipped);
            Assert(ids[0]==11176 && ids[1]==14047 && ids.Distinct().Count()==ids.Count && skipped==0,
                "per-market personal and deduplicated priority order");
            Assert(new[]{13463,2770,14047,8170,12365,13759,2840}.All(ids.Contains) && !ids.Contains(13512),
                "switch professions and keep herbs");
            Assert(LoadPriorities().Personal==old.Personal && !SalesPriorities().Contains(13512),"sales follow selected groups");
            string saved=File.ReadAllText(PriorityPath);
            var custom=LoadPriorities();
            foreach(string invalid in new[]{"10000001","0","14047\nx","1 # ok\n-4"}){
                custom.Personal=invalid;
                ExpectBad(delegate{SavePriorities(custom,groups);});
                Assert(File.ReadAllText(PriorityPath)==saved,"invalid IDs preserve last settings");
            }
            custom.Personal="12360";
            custom.Enabled.Clear();
            SavePriorities(custom,groups);
            ExpectBad(delegate{SavePriorities(custom,groups);});
            Assert(ReadPriorities(out skipped).SequenceEqual(new[]{12360}),"stale editor cannot overwrite a newer save");
            Assert(Lists.Select(name=>File.ReadAllText(Path.Combine(Root,name))).SequenceEqual(before),"original three files unchanged");
            var empty=LoadPriorities();
            empty.Personal="";
            SavePriorities(empty,groups);
            Assert(ReadPriorities(out skipped).Count==0 && SalesPriorities().Count==0,"optional empty selection");
            var edit=LoadPriorities();
            edit.Enabled.Add("Items.txt");
            File.AppendAllText(items,"\n9999\n");
            ExpectBad(delegate{SavePriorities(edit,groups);});
            SavePriorities(edit,PriorityGroups(PriorityNames));
            Assert(ReadPriorities(out skipped).Contains(9999),"resume reading customised Items.txt");
            File.AppendAllText(alchemy,"\ninvalid\n");
            File.AppendAllText(enchanting,"\ninvalid\n");
            Assert(ReadPriorities(out skipped).Contains(9999),"disabled files do not block recovery");
            var jobs=Enumerable.Range(0,3).Select(i=>Task.Run(delegate{
                for(int n=0;n<8;n++){
                    int ignored;
                    Assert(ReadPriorities(out ignored).Contains(9999),"complete selection for both worker threads");
                }
            })).ToArray();
            for(int n=0;n<4;n++){
                var update=LoadPriorities();
                update.Personal=(n+1).ToString();
                SavePriorities(update,PriorityGroups(PriorityNames));
            }
            Task.WaitAll(jobs);
            File.WriteAllText(PriorityPath,"BPT priorities 1\r\nUnknownGroup\r\n");
            ExpectBad(delegate{LoadPriorities();});
            Console.WriteLine("PASS priority presets, personal editor, cap, defaults, conflict rejection, rotation inputs and concurrent reads");
        }finally{Root=previous;}
    }
}
