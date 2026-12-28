using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class Dashboard {
    readonly Panel[] cpuPages=new Panel[4];
    readonly Button[] cpuTabs=new Button[4],cpuStart=new Button[2],cpuSave=new Button[2],cpuInspect=new Button[2];
    readonly Button[] cpuLoads=new Button[8];
    readonly Label[] cpuResult=new Label[2],cpuDetail=new Label[2];
    Label cpuTopology,cpuSession;
    readonly ComboBox cpuGameSelect=new ComboBox{Name="CpuGame",AccessibleName="Next launch game profile"};
    // Mirror the library only when the selection or the library changes. The
    // sampler never rebuilds this list or edits the game that is running.
    void SyncCpuGame(){
        int count=games.Items.Count;
        bool rebuild=cpuGameSelect.Items.Count!=count;
        for(int i=0;i<count && !rebuild;i++)rebuild=cpuGameSelect.Items[i]!=games.Items[i];
        if(rebuild || count==0){
            cpuGameSelect.BeginUpdate();
            try{
                cpuGameSelect.Items.Clear();
                if(count==0)cpuGameSelect.Items.Add("No saved games");
                else foreach(Game game in games.Items)cpuGameSelect.Items.Add(game);
            }finally{cpuGameSelect.EndUpdate();}
        }
        cpuGameSelect.SelectedIndex=count==0?0:games.SelectedIndex;
        cpuGameSelect.Enabled=count>0 && !CpuWatching;
    }
    void CommitCpuGame(){
        var item=cpuGameSelect.SelectedItem as Game;
        if(!CpuWatching && item!=null && games.Items.Contains(item))games.SelectedItem=item;
        else SyncCpuGame();
    }
    Button inspectCores;
    readonly ComboBox cpuBudget=new ComboBox();
    readonly CheckBox cpuMatched=new CheckBox();
    Label cpuMatchedLabel,cpuTimeline,cpuLiveGame,cpuLiveFrames,cpuSummary,cpuAdvice,cpuMatch,cpuTestStatus;
    Button cpuStop,cpuClear,cpuOptions,cpuHistory,cpuReplay,cpuAnalysis;
    Label cpuSettings;
    int cpuTab;
    long cpuLastTime,cpuLastGame;
    int cpuLastLaunch;
    double cpuGameUse=-1;
    void ReadGameCpu(){
        if(active==null || active.HasExited){cpuGameUse=-1;cpuLastTime=0;return;}
        long now=Stopwatch.GetTimestamp(),ticks=CpuTime(active);
        bool same=cpuLastTime>0 && cpuLastLaunch==launchSerial;
        if(same && now>=cpuLastTime && now-cpuLastTime<Stopwatch.Frequency/2)return;
        cpuGameUse=same && now-cpuLastTime<=3*Stopwatch.Frequency?CpuTrial.Processors(cpuLastGame,ticks,now-cpuLastTime,Stopwatch.Frequency):-1;
        cpuLastTime=now;cpuLastGame=ticks;cpuLastLaunch=launchSerial;
    }
    internal static bool CurrentSample(long tick,long now,long frequency){return tick>0 && now>=tick && now-tick<=3.0*frequency;}
    double RecentGameCpu {get{return active!=null && cpuLastLaunch==launchSerial && CurrentSample(cpuLastTime,Stopwatch.GetTimestamp(),Stopwatch.Frequency)?cpuGameUse:-1;}}
    int RecentBusiest {get{
        var data=clocks.History;
        return data.Size>0 && CurrentSample(data.Tick(data.Size-1),Stopwatch.GetTimestamp(),data.Frequency)?Busiest(clocks.Loads):-1;
    }}
    Panel BuildCpuPages(Panel parent){
        string[] names={"Live","Tune","Test","Advanced"};
        for(int i=0;i<4;i++){
            int index=i;
            cpuTabs[i]=ActionButton(parent,names[i],i*93,3,87,delegate{ChooseCpuTab(index);});
            cpuPages[i]=Card(parent,0,74,960,460);cpuPages[i].BackColor=bg;cpuPages[i].Visible=false;
        }
        BuildCpuLive(cpuPages[0]);BuildCpuTest(cpuPages[2]);BuildCpuAdvanced(cpuPages[3]);
        ChooseCpuTab(0);
        return cpuPages[1];
    }
    void ChooseCpuTab(int index){
        cpuTab=index;
        for(int i=0;i<cpuPages.Length;i++){
            cpuPages[i].Visible=i==index;
            cpuTabs[i].BackColor=i==index?hot:control;
        }
        RefreshCpuWorkspace();
    }
    void BuildCpuLive(Panel parent){
        var usage=Card(parent,0,0,584,137);
        Caption(usage,"SYSTEM CPU    /    60 SAMPLES AT 1 HZ",16,6,355,25,9,muted,true);
        cpuTimeline=Caption(usage,"",400,4,160,28,13,white,true);cpuTimeline.TextAlign=ContentAlignment.MiddleRight;
        var plot=Card(usage,16,39,552,81);plot.BackColor=bg;plot.Paint+=PaintCpuTrend;
        timer.Tick+=delegate{if(page==9 && cpuTab==0 && Visible && WindowState!=FormWindowState.Minimized)plot.Invalidate();};
        var game=Card(parent,595,0,365,137);
        Caption(game,"LAUNCHED GAME    /    CPU TIME",16,6,335,25,9,muted,true);
        cpuLiveGame=Caption(game,"",16,31,335,43,16,white,true);
        cpuLiveFrames=Caption(game,"",16,77,336,52,9,muted);
        for(int i=0;i<8;i++){
            var tile=Card(parent,243*(i%4),148+(i/4)*76,231,66);
            int index=i;
            Caption(tile,"LOGICAL CPU "+i,15,6,197,21,9,muted,true);
            var link=ActionButton(tile,"",10,25,210,delegate{ShowCoreWindow(index);});
            link.AccessibleName="Inspect logical CPU "+i;link.BackColor=tile.BackColor;
            link.Font=new Font("Segoe UI",11,FontStyle.Bold);link.TextAlign=ContentAlignment.MiddleLeft;
            link.FlatAppearance.MouseOverBackColor=control;link.UseMnemonic=false;
            cpuLoads[i]=link;
            tile.Cursor=Cursors.Hand;tile.Click+=delegate{link.PerformClick();};
            foreach(Control child in tile.Controls)if(child!=link)child.Click+=delegate{link.PerformClick();};
            tile.Paint+=delegate(object sender,PaintEventArgs e){
                int load=index<clocks.Loads.Length?clocks.Loads[index]:-1;
                if(load>=0 && load<=100)using(var brush=new SolidBrush(hot))e.Graphics.FillRectangle(brush,0,tile.Height-3,tile.Width*load/100,3);
            };
        }
        cpuTopology=Caption(parent,"",16,224,920,64,11,muted);
        var overview=Card(parent,0,300,960,160);Card(overview,0,0,3,160).BackColor=hot;
        cpuSummary=Caption(overview,"",16,6,923,32,10,white,true);
        Caption(overview,"Windows estimates frequency. Each CPU tile includes all processes. Game CPU time is shown in logical CPUs, so 1.0 means one processor-second per second. It cannot identify the limiting thread.",16,38,918,59,10,muted);
        ActionButton(overview,"Compare two runs",16,109,181,delegate{ChooseCpuTab(2);},true);
        ActionButton(overview,"Tune next launch",207,109,168,delegate{ChooseCpuTab(1);});
        ActionButton(overview,"Timing sources",385,109,168,delegate{OpenCpuEvidence(false);});
        inspectCores=ActionButton(overview,"Compare cores",563,109,178,delegate{ShowCoreWindow(0);});
        cpuAnalysis=ActionButton(overview,"Frame analysis",751,109,191,delegate{if(cpuArchive.Count>0)InspectCpu(cpuArchive[cpuArchive.Count-1]);else ChooseCpuTab(2);});
    }
    void BuildCpuTest(Panel parent){
        var top=Card(parent,0,0,960,149);
        Caption(top,"Repeat a scene",16,4,231,36,14,white,true);
        cpuSettings=Caption(top,"",254,7,687,32,10,white,true);cpuSettings.TextAlign=ContentAlignment.MiddleRight;
        Caption(top,"Return to the game for 3 s of warm-up. Mark a slowdown with Ctrl+Shift+K. Switching away ends the run.\nTo compare HUD cost, toggle Ctrl+Shift+O between runs. Check that the scene and game settings match.",16,40,928,52,10,muted);
        Caption(top,"Target",16,101,59,32,10,white,true);
        cpuBudget.Items.AddRange(new object[]{"30 FPS","60 FPS","120 FPS"});cpuBudget.SelectedIndex=1;
        AddSelector(top,cpuBudget,83,104,115);
        tips.SetToolTip(cpuBudget,"Deadline used for analysis only. This does not cap the game or change refresh rate.");
        for(int i=0;i<2;i++){
            int index=i;
            cpuStart[i]=ActionButton(top,"Record "+(i==0?"A":"B"),215+i*144,100,134,delegate{
                StartCpuCapture(index,cpuBudget.SelectedIndex==0?30:cpuBudget.SelectedIndex==2?120:60);
                if(CpuWatching)cpuMatched.Checked=false;
                RefreshCpuWorkspace();
            },i==0);
            var tile=Card(parent,i*486,160,474,162);
            cpuResult[i]=Caption(tile,"",16,6,442,31,11,white,true);
            cpuDetail[i]=Caption(tile,"",16,40,442,112,9,muted);
        }
        cpuStop=ActionButton(top,"Cancel",503,100,117,delegate{FinishCpuCapture("Cancelled");RefreshCpuWorkspace();});
        cpuOptions=ActionButton(top,"Settings",630,100,133,ConfigureCapture);
        cpuHistory=ActionButton(top,"History",773,100,171,CpuHistoryMenu);
        var bottom=Card(parent,0,333,960,127);
        cpuTestStatus=Caption(bottom,"",16,3,929,31,10,white,true);
        cpuMatched.AccessibleName="Same scene and settings";cpuMatched.SetBounds(16,37,20,30);
        cpuMatchedLabel=Caption(bottom,cpuMatched.AccessibleName,39,37,211,30,9,muted,true);
        cpuMatchedLabel.Click+=delegate{if(cpuMatched.Enabled)cpuMatched.Checked=!cpuMatched.Checked;};
        cpuMatched.ForeColor=white;cpuMatched.CheckedChanged+=delegate{UpdateCpuComparison();};bottom.Controls.Add(cpuMatched);
        cpuMatch=Caption(bottom,"",255,30,690,43,9,white,true);
        Caption(bottom,"Timing measures game presents. Changes within 3% are inconclusive. One pair cannot establish a cause.\nThe target sets a deadline for analysis only. A new A starts a pair. Previous runs are in History.",16,75,930,45,9,muted);
    }
    void BuildCpuAdvanced(Panel parent){
        var data=Card(parent,0,0,960,242);
        Caption(data,"Run data",16,6,802,35,14,white,true);
        cpuAdvice=Caption(data,"",16,42,923,135,9,muted);
        for(int i=0;i<2;i++){
            int index=i;
            string name=i==0?"A":"B";
            cpuInspect[i]=ActionButton(data,"Inspect "+name,16+i*138,191,128,delegate{
                InspectCpu(cpuRuns[index]);
            });
            cpuSave[i]=ActionButton(data,"Save "+name+" as CSV",292+i*136,191,126,delegate{ExportCpu(cpuRuns[index],this);});
        }
        cpuClear=ActionButton(data,"Clear history",564,191,154,delegate{
            if(CpuWatching || MessageBox.Show(this,"Clear the current pair and all recordings in this session? Saved CSV files will stay on disk.","Liverpool",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            cpuArchive.Clear();cpuRuns[0]=cpuRuns[1]=null;cpuMatched.Checked=false;cpuMessage="";RefreshCpuWorkspace();
        });
        ActionButton(data,"Return to tests",759,191,185,delegate{ChooseCpuTab(2);},true);
        var notes=Card(parent,0,253,960,207);
        Caption(notes,"Capture and replay",16,6,909,35,13,white,true);
        Caption(notes,"Compare equal early, middle and late windows in Frame analysis. Gaps, mixed sources, fewer than 100 intervals or under 90% coverage block comparison. CPU samples continue without timing.\n\nOpen CSV replays a saved run here without applying settings. A minus one in a CSV means missing data.",16,45,923,104,10,muted);
        cpuReplay=ActionButton(notes,"Open CSV",16,158,153,OpenRecording);
        ActionButton(notes,"Session history",180,158,174,CpuHistoryMenu);
        ActionButton(notes,"Recording settings",365,158,157,ConfigureCapture);
        ActionButton(notes,"Shader workers",533,158,182,delegate{OpenCpuEvidence(true);}).Name="ShaderWorkers";
        ActionButton(notes,"Capture diagnostics",726,158,218,delegate{OpenCpuEvidence(false);});
    }
    static string CpuEquivalent(double load){return load<0?"Unavailable":load.ToString("0.00")+" CPUs";}
    void RefreshCpuLive(){
        if(cpuAnalysis!=null)cpuAnalysis.Enabled=!CpuWatching;
        cpuTimeline.Text=values[2].Text;
        for(int i=0;i<8;i++){
            cpuLoads[i].Parent.Visible=i<clocks.Count;
            if(i>=clocks.Count)continue;
            string value=clocks.Core(i);
            if(cpuLoads[i].Text!=value){cpuLoads[i].Text=value;cpuLoads[i].Parent.Invalidate();}
        }
        cpuTopology.Visible=clocks.Count<=4;
        cpuTopology.Text=clocks.Count==0?"Logical CPU data unavailable. This view requires a single Windows processor group.":
            clocks.Count+" logical processors reported by Windows. Compare cores to see user time, kernel time and recent clock readings.";
        inspectCores.Enabled=clocks.Count>0;
        cpuSummary.Text=clocks.Count+" logical CPUs    /    "+clocks.Summary;
        if(active==null || active.HasExited){cpuLastTime=0;cpuLiveGame.Text="No game running";cpuLiveFrames.Text="Launch a game from the library to see process CPU use.";return;}
        cpuLiveGame.Text=RecentGameCpu<0?"Sampling...":CpuEquivalent(RecentGameCpu);
        cpuLiveFrames.Text=Capturing && frames.Count>0?SourceName+"    /    "+Rate(frames.Fps," FPS")+"    /    P99 "+Rate(frames.P99," ms"):TraceHint();
    }
    string RunInfo(int slot,bool detail){
        var row=cpuRuns[slot];
        if(row==null)return "";
        var t=row.Trial;
        string source=t.Source==0?"No timing source":TimingName(t.Source);
        string result=source+"    /    HUD "+(row.Overlay?"on":"off")+"    /    "+t.Count+" intervals    /    "+t.Coverage.ToString("0%")+" covered";
        if(detail)return result+"\nTarget "+t.Target+" FPS    /    Median "+Rate(t.Median," ms")+"    /    P95 "+Rate(t.P95," ms")+"    /    P99 "+Rate(t.P99," ms")+
            "\nOver 1x / 2x / 3x    "+t.Over+" / "+t.Twice+" / "+t.Thrice+"    /    Longest streak "+t.Streak+
            "\nGame "+CpuEquivalent(t.GameCpu)+"    /    Panel "+CpuEquivalent(t.PanelCpu)+"\n"+(t.Problem!=""?t.Problem:t.Around(t.Marks!=0));
        return result+"    /    "+row.Mode+"    /    "+row.Profile+"\n"+t.Around(false)+"    /    "+t.Marks+" markers    /    "+t.Gaps+" gaps    /    "+t.Lost+" overflowed    /    "+t.Samples+" CPU samples";
    }
    void UpdateCpuComparison(){cpuMatch.Text=CpuComparison(cpuMatched.Checked);}
    void RefreshCpuWorkspace(){
        if(cpuSession!=null){
            cpuSession.Text=CpuWatching?"Recording":profilesPaused?"Profiles paused":active!=null && playing!=null?"Playing "+Path.GetFileName(playing.Exe):HasCpuOverride(Selected)?"Game overrides":"Next launch";
            cpuGameSelect.Enabled=games.Items.Count>0 && !CpuWatching;
        }
        if(cpuTab==0){RefreshCpuLive();return;}
        if(cpuTab==1)return;
        bool available=!preview && CanEditCpu(dev) && active!=null && !active.HasExited && !plain;
        bool hasPair=cpuRuns[0]!=null && cpuRuns[1]!=null;
        cpuStop.Enabled=CpuWatching;cpuBudget.Enabled=!CpuWatching;
        cpuOptions.Enabled=cpuHistory.Enabled=!CpuWatching;
        cpuReplay.Enabled=!CpuWatching && !preview;
        cpuSettings.Text=cpuDuration+" s    /    "+cpuScenes[cpuScene]+"    /    "+cpuCaches[cpuCache]+"    /    "+CpuTrial.StorageKb(cpuDuration)+" KiB per run";
        cpuClear.Enabled=cpuRuns[0]!=null && !CpuWatching;cpuMatched.Enabled=hasPair && !CpuWatching;cpuMatchedLabel.ForeColor=cpuMatched.Enabled?white:muted;
        for(int i=0;i<2;i++){
            var record=cpuRuns[i];
            bool matching=cpuRuns[0]!=null && cpuRuns[0].Launch==launchSerial;
            MarkCpu(cpuStart[i],available && !CpuWatching && (i==0 || matching),i==(matching?1:0));
            cpuSave[i].Enabled=cpuInspect[i].Enabled=!CpuWatching && record!=null;
            cpuResult[i].Text=(i==0?"A":"B")+"    /    "+(record==null?"Waiting":Rate(record.Trial.Fps," FPS")+"    /    Worst "+Rate(record.Trial.Max," ms"));
            cpuDetail[i].Text=record==null?(i==0?"Launch a profiled game and warm up the scene, then select Record A.":"Record B in the same game process. Keep the same analysis target."):RunInfo(i,true);
        }
        cpuTestStatus.Text=cpuMessage!=""?cpuMessage:available?"Ready. Keep the game in focus while recording.":"Start a profiled game from the library to enable recording.";
        UpdateCpuComparison();
        cpuAdvice.Text=cpuRuns[0]==null?"No test runs yet. Record A and B in the Test tab. Export includes no paths, arguments or process names.":"A    /    "+RunInfo(0,false)+(hasPair?"\n\nB    /    "+RunInfo(1,false):"");
    }
    internal void SnapshotCpu(int index){if(preview)ChooseCpuTab(index);}
    void CheckCpuWorkspace(Action<bool,string> check){
        int old=cpuTab;
        try{
            ChooseCpuTab(0);
            check(cpuGameSelect.Visible && cpuGameSelect.Enabled==(games.Items.Count!=0),"Keep the selected game visible across CPU tabs");
            int selected=games.SelectedIndex;
            var sample=new Game{Exe=Application.ExecutablePath,Priority=1};
            games.Items.Add(sample);SyncCpuGame();
            cpuGameSelect.SelectedItem=sample;CommitCpuGame();
            check(Selected==sample && sample.Priority==1 && HasCpuOverride(Selected),"CPU selection reuses the game profile without replacing its settings");
            games.Items.Remove(sample);games.SelectedIndex=selected;SyncCpuGame();
            check(cpuGameSelect.Enabled==(games.Items.Count!=0) && !cpuGameSelect.Items.Contains(sample),"Clear stale CPU profile choices after removal");
            ChooseCpuTab(3);
            check(Array.Exists(cpuPages[3].Controls.Find("ShaderWorkers",true),c=>c.Enabled && c.Visible),"Expose a read-only shader and cache view");
            ChooseCpuTab(0);
            for(int i=0;i<cpuLoads.Length;i++)check(cpuLoads[i].Parent.Visible==(i<clocks.Count),"Only enumerated processors get live tiles    "+i);
            for(int i=0;i<cpuPages.Length;i++){
                ChooseCpuTab(i);
                check(cpuTab==i && cpuPages[i].Controls.Count!=0,"CPU workspace page "+cpuTabs[i].Text);
            }
            check(!CpuWatching && !CpuTracing && !cpuStart[0].Enabled && !cpuSave[0].Enabled && !cpuKey,"Preview cannot capture a game or claim a hotkey");
            check(CpuOnlyTick(true,true,false,false,false) && !CpuOnlyTick(false,true,false,false,false) && !CpuOnlyTick(true,false,false,false,false) &&
                !CpuOnlyTick(true,true,true,false,false) && !CpuOnlyTick(true,true,false,true,false) && !CpuOnlyTick(true,true,false,false,true),
                "Minimized CPU tests skip hidden charts without displacing HUD, CSV or monitor");
            check(CurrentSample(10,3010,1000) && !CurrentSample(10,3011,1000) && !CurrentSample(11,10,1000) && !CurrentSample(0,10,1000),"Hide CPU HUD values after a pause or clock reset");
            var rolling=new FrameWindow();for(int i=0;i<99;i++)rolling.Push(10);rolling.Compute();
            check(rolling.Low==0 && rolling.VeryLow==0,"Suppress short rolling tails");
            rolling.Push(10);rolling.Push(100);rolling.Compute();
            check(Math.Abs(rolling.Low-2000.0/110)<0.001 && rolling.VeryLow==0,"Use the slowest ceiling of one percent in a 101 interval window");
            check(cpuBudget.SelectedIndex==1 && Busiest(new[]{-1,26,72,101})==72 && Busiest(new[]{-1,130})==-1,"Default 60 FPS analysis and valid per-CPU load range");
            var run=new CpuTrial(1000,60,0);
            for(int i=0;i<=110;i++)run.Frame(i*16,1);
            run.Complete(1760);
            var a=new CpuRecord{Trial=run,Scene=0,Cache=2};var b=new CpuRecord{Trial=run,Scene=1,Cache=2};
            check(CpuMismatch(a,b).Contains("Scene"),"Reject a different scene before recording");b.Scene=0;b.Cache=1;
            check(CpuMismatch(a,b).Contains("Cache"),"Separate first-pass and warm cache measurements");b.Cache=2;b.Mode="changed";
            check(CpuMismatch(a,b).Contains("Resolution"),"Name mismatched display mode");b.Mode=null;b.Profile="changed";
            check(CpuMismatch(a,b).Contains("priority"),"Name mismatched process policy");b.Profile=null;b.OnAc=true;
            check(CpuMismatch(a,b).Contains("Power"),"Flag mismatched power source");b.OnAc=false;
            check(CpuMismatch(a,b)=="","Allow matched session settings");
            check(CompareCpuPair(run,run,false,true,true).Contains("Repeat") && CompareCpuPair(run,run,true,false,true).Contains("Repeat") &&
                CompareCpuPair(run,run,true,true,false).Contains("Confirm") && CompareCpuPair(run,run,true,true,true).Contains("inconclusive"),
                "Only compare matched process, context and confirmed scenes");
        }finally{ChooseCpuTab(old);}
    }
}
