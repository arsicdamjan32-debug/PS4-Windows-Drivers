using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;

partial class Dashboard {
    static readonly string[] PresetNames={"Power Saver","Balanced","Performance","Competitive • Low Latency","Custom"};
    static readonly int[][] profiles={new[]{2,2,2,1,0,1},new[]{6,2,2,2,0,1},new[]{1,1,2,2,0,1},new[]{1,1,1,1,0,1},new int[6]};
    readonly ComboBox[] defaults=new ComboBox[6];
    readonly ComboBox priority=new ComboBox();
    readonly CheckBox reserve=new CheckBox();
    readonly TextBox args=new TextBox();
    readonly PictureBox cover=new PictureBox();
    Label duration;Button clean,checkGame;
    Process active;Game playing;bool changing;
    const string PausedNotice="Profiles paused after an unfinished launch. Games start clean until you choose Gaming > Games > Resume profiles.";
    bool loadingProfiles=true,profilesPaused;
    FileStream launchMarker;
    readonly Stopwatch elapsed=new Stopwatch();
    static string settings {get{return Path.Combine(Path.GetDirectoryName(db),"defaults.txt");}}
    static string pending {get{return Path.Combine(Path.GetDirectoryName(db),"launch.pending");}}
    int LoadDefaults(){
        if(preview)return 1;
        try{
            if(!File.Exists(settings))return 1;
            string[] parts=File.ReadAllLines(settings);
            var api=RenderOptions.Parse(parts);
            var item=new Game{Exe=Application.ExecutablePath};
            for(int i=0;i<6;i++)item.Options[i]=int.Parse(parts[i+1]);item.Validate();
            int index=int.Parse(parts[0]);if(index<0 || index>4)return 4;
            profiles[4]=item.Options;apiCustom=api;return index;
        }catch(Exception){return 4;}
    }
    void SelectProfile(){
        changing=true;
        int index=global.SelectedIndex;
        for(int n=0;n<6;n++){defaults[n].SelectedIndex=profiles[index][n];defaults[n].Enabled=true;}
        for(int n=0;n<apiDefaults.Length;n++)apiDefaults[n].SelectedIndex=ApiSettings[n];
        changing=false;UpdateTiles();SaveProfile();
    }
    void SaveProfile(){
        if(changing)return;
        SyncSwitches();
        if(global.SelectedIndex==4)for(int n=0;n<6;n++)profiles[4][n]=defaults[n].SelectedIndex;
        UpdateGameGraphics();if(preview || loadingProfiles)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(db));
            string temp=settings+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,global.SelectedIndex+Environment.NewLine+String.Join(Environment.NewLine,profiles[4])+Environment.NewLine+String.Join(Environment.NewLine,apiCustom));
            if(File.Exists(settings))File.Replace(temp,settings,null);else File.Move(temp,settings);
        }
        catch(Exception e){notice.Text=e.Message;}
    }
    void BuildDisplay(){
        BuildGraphics();
        var d=Card(pages[6],0,0,960,258);
        var signal=Card(pages[6],0,272,960,262);
        Caption(signal,"Refresh rate and desktop activity",22,16,870,42,15,white,true);
        scanStatus=Caption(signal,"",22,61,908,85,10,white);
        Caption(signal,"0 or 1 Hz means unspecified. Firmware timing, display events and game FPS are separate measurements.",22,141,914,33,9,muted);
        ActionButton(signal,"Check driver health",22,187,200,delegate{SelectPage(5);});
        ActionButton(signal,"Graphics tests",234,187,180,delegate{SelectPage(7);},true);
        ActionButton(signal,"Driver counters",427,187,190,delegate{Details("Driver counters",DriverReport());});
        Caption(d,"Display",20,12,230,42,17,white,true);
        desktopGpu=ActionButton(d,"Prefer GPU desktop",526,15,208,delegate{SwitchDesktop(true);},true);
        desktopCpu=ActionButton(d,"CPU desktop",746,15,185,delegate{SwitchDesktop(false);});
        tips.SetToolTip(desktopGpu,"Requires a confirmed Stage 8 boot with the CPU desktop. Tests OpenGL and D3D11 first.");
        tips.SetToolTip(desktopCpu,"Restore the CPU desktop on the next Windows restart. Game profiles are unchanged.");
        compositorStatus=Caption(d,"",22,89,914,30,10,white);
        modeLabel=Caption(d,"",22,56,901,38,12,white);
        Caption(d,"Mode inherited from EDK2. GPU desktop needs a stable Stage 8 boot. Changing the desktop requires a restart.",22,118,914,32,9,muted);
        string[] features={"Custom mode","Scaling","Sharpening","Color controls","Enhanced sync"};
        for(int i=0;i<5;i++)ActionButton(d,features[i],22+i*185,156,173,delegate{}).Enabled=false;
        cacheSize=Caption(d,"Shared Mesa shader files",22,205,460,32,10,muted);
        measure=ActionButton(d,"Check size",542,205,172,delegate{CheckCache(false);});
        purge=ActionButton(d,"Clear cache",730,205,201,delegate{CheckCache(true);});purge.Enabled=false;
    }
    void BuildLibrary(){
        library=Card(pages[1],0,0,960,534);
        Caption(library,"Game profiles",20,10,360,44,17,white,true);
        checkGame=ActionButton(library,"Check game",378,17,135,InspectGame);
        ActionButton(library,"Scan folder",525,17,139,ScanFolder);
        ActionButton(library,"Add game",675,17,126,AddGame,true);
        ActionButton(library,"Remove",812,17,126,RemoveGame);
        AddSelector(library,games,22,74,916);games.SelectedIndexChanged+=delegate{LoadGame();};
        cover.Bounds=new Rectangle(22,125,136,136);cover.SizeMode=PictureBoxSizeMode.Zoom;cover.BackColor=bg;library.Controls.Add(cover);
        ActionButton(library,"Cover art",22,270,136,PickArt);
        Caption(library,"Launch arguments",185,124,350,27,10,white,true);
        args.SetBounds(185,157,748,32);args.Font=new Font("Segoe UI",11);args.BackColor=control;args.ForeColor=white;args.BorderStyle=BorderStyle.FixedSingle;args.MaxLength=2048;
        library.Controls.Add(args);args.Leave+=delegate{SaveIfSelected();};
        Caption(library,"CPU scheduling",185,210,280,26,10,white,true);
        AddSelector(library,priority,185,240,290);priority.Items.AddRange(new[]{"Use CPU tab","Below normal","Above normal"});priority.SelectedIndexChanged+=delegate{SaveIfSelected();};
        duration=Caption(library,"",502,201,428,34,9,muted);
        reserve.SetBounds(503,239,425,30);reserve.Text="Leave CPU 0 free (overrides model affinity)";library.Controls.Add(reserve);
        reserve.CheckedChanged+=delegate{SaveIfSelected();};
        gameGraphics=Caption(library,"",185,272,544,40,9,muted);
        editApi=ActionButton(library,"OpenGL + Vulkan",743,274,190,EditRenderSettings);
        for(int n=0;n<6;n++){
            int x=22+n%3*310,y=316+n/3*67;
            Caption(library,Game.Titles[n],x,y,282,22,9,muted,true);
            var c=inputs[n]=new ComboBox();AddSelector(library,c,x,y+23,287);c.Items.AddRange(Game.Labels[n]);
            c.SelectedIndexChanged+=delegate{SaveIfSelected();};
        }
        ActionButton(library,"Defaults",22,470,130,delegate{Preset(new int[6]);});
        ActionButton(library,"Steady 30",164,470,130,delegate{Preset(new[]{2,2,2,2,2,1});});
        ActionButton(library,"Target 60",306,470,130,delegate{Preset(new[]{6,1,1,2,2,1});});
        clean=ActionButton(library,"Clean launch",496,470,188,delegate{
            if(!profilesPaused){StartGame(Selected,true);return;}
            if(MessageBox.Show(this,"Resume saved arguments, graphics and CPU profiles on future launches?\n\nIf Windows or the panel stopped unexpectedly, review the game settings first.","Resume profiles",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                ResumeProfiles();
        });
        run=ActionButton(library,"Launch game",720,470,216,Launch,true);
    }
    void SaveIfSelected(){if(!loading && Selected!=null)try{Save();}catch(Exception e){Error(e);}}
    void SaveDetails(){Selected.ReserveCpu=reserve.Checked;Selected.Arguments=args.Text;Selected.Priority=Math.Max(0,priority.SelectedIndex);UpdateGameGraphics();UpdateRecent();}
    void LoadDetails(){
        UpdateGameGraphics();
        var g=Selected;checkGame.Enabled=g!=null;reserve.Enabled=reserve.Visible=g!=null;reserve.Checked=g!=null && g.ReserveCpu;args.Enabled=priority.Enabled=g!=null;
        args.Text=g==null?"":g.Arguments??"";priority.SelectedIndex=g==null?0:g.Priority;
        duration.Text=g==null?"Choose an executable to begin.":GameType(g.Exe)+"     /     "+(g.Seconds/60)+" minutes played";
        if(cover.Image!=null){cover.Image.Dispose();cover.Image=null;}
        if(g!=null)try{
            if(!String.IsNullOrEmpty(g.Cover) && new FileInfo(g.Cover).Length<=8388608){
                using(var img=Image.FromFile(g.Cover))cover.Image=new Bitmap(img,new Size(136,136));
            }else if(File.Exists(g.Exe))using(var icon=Icon.ExtractAssociatedIcon(g.Exe))if(icon!=null)cover.Image=icon.ToBitmap();
        }catch(Exception){duration.Text="Cover unavailable";}
        UpdateRecent();
    }
    void PickArt(){
        if(Selected==null)return;
        using(var dlg=new OpenFileDialog{Filter="Artwork|*.png;*.jpg;*.jpeg"})if(dlg.ShowDialog(this)==DialogResult.OK){
            if(new FileInfo(dlg.FileName).Length>8388608)throw new IOException("Use an image under 8 MiB.");
            Selected.Cover=dlg.FileName;Save();LoadGame();
        }
    }
    static List<string> FindGames(string root){
        var found=new List<string>();var todo=new Queue<string>();todo.Enqueue(root);int visited=0;
        while(todo.Count>0 && visited++<1500 && found.Count<150){
            string dir=todo.Dequeue();
            try{
                foreach(string f in Directory.EnumerateFiles(dir,"*.exe")){
                    string name=Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    if(Path.GetExtension(f).Equals(".exe",StringComparison.OrdinalIgnoreCase) && !name.Contains("setup") && !name.Contains("unins") && !name.Contains("redist"))found.Add(f);
                    if(found.Count>=150)break;
                }
                foreach(string child in Directory.EnumerateDirectories(dir)){
                    if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)todo.Enqueue(child);
                    if(todo.Count>=1500)break;
                }
            }catch(UnauthorizedAccessException){}catch(IOException){}
        }
        return found;
    }
    async void ScanFolder(){
        try{using(var dialog=new FolderBrowserDialog{Description="Search a game folder for up to 150 executables"}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            string root=dialog.SelectedPath;var files=await Task.Run(()=>FindGames(root));if(IsDisposed)return;
            using(var picker=new Form{Text="Select games to add",Width=740,Height=460,StartPosition=FormStartPosition.CenterParent,BackColor=panel}){
                var list=new CheckedListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,BackColor=panel,ForeColor=white,CheckOnClick=true};
                foreach(var file in files)list.Items.Add(file);
                picker.Controls.Add(list);ActionButton(picker,"Add selected",0,0,130,delegate{picker.DialogResult=DialogResult.OK;},true).Dock=DockStyle.Bottom;
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                foreach(string file in list.CheckedItems)if(!entries.Exists(x=>String.Equals(x.Exe,file,StringComparison.OrdinalIgnoreCase))){var item=new Game{Exe=file};entries.Add(item);games.Items.Add(item);}
                Game.Save(db,entries);if(games.Items.Count>0)games.SelectedIndex=games.Items.Count-1;UpdateRecent();
            }
        }}catch(Exception ex){Error(ex);}
    }
    // Home, Gaming and diagnostic launches all pass through this decision.
    // A clean run never acknowledges a previous interruption on the user's behalf.
    bool UseCleanLaunch(bool requested){
        if(!profilesPaused && launchMarker==null && (File.Exists(pending) || File.Exists(PowerFile))){
            profilesPaused=true;ResetClockChoice();LaunchState();notice.Text=PausedNotice;
        }
        return requested || profilesPaused;
    }
    void ResumeProfiles(){
        if(active!=null || launchMarker!=null)throw new InvalidOperationException("Close the running game before resuming profiles.");
        if(powerSession!=null || File.Exists(PowerFile))throw new InvalidOperationException("Resolve the temporary power plan in CPU > Clocks before resuming profiles.");
        // Another running instance holds its marker exclusively. Never clear it.
        try{if(File.Exists(pending))File.Delete(pending);}
        catch(IOException e){throw new IOException("Cannot clear the pending launch. Close other Liverpool sessions and retry.",e);}
        profilesPaused=false;ResetClockChoice();LaunchState();notice.Text="Saved profiles will apply to future launches.";
    }
    void BeginProfileLaunch(){
        var marker=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try{
            var stamp=System.Text.Encoding.ASCII.GetBytes(DateTime.UtcNow.ToString("o"));
            marker.Write(stamp,0,stamp.Length);marker.Flush(true);launchMarker=marker;
        }catch{marker.Dispose();throw;}
    }
    void EndProfileLaunch(bool completed){
        if(launchMarker==null)return;
        launchMarker.Dispose();launchMarker=null;
        if(completed && powerSession==null && !File.Exists(PowerFile))File.Delete(pending);
        else profilesPaused=true;
    }
    void SafeReset(){
        if(MessageBox.Show(this,"Clear all launch overrides and arguments for future launches? Local OpenGL files stay in place. Use Check game to undo them.","Reset profiles",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        ResetProfiles();
    }
    internal void TestRecovery(string root,Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
        CheckGpuLaunch(root,check);
        string original=db;
        try{
            db=Path.Combine(root,"profiles.json");
            entries.Add(new Game{Exe=Application.ExecutablePath,Priority=2,ReserveCpu=true,Arguments="--test",Options=new[]{6,1,2,0,1,0},Render=new[]{1,1,1,1,1,1,1}});
            for(int n=0;n<cpuIds.Length;n++)SaveCpuPolicy(cpuIds[n],new CpuPolicy(n%2+1,n/2+1));
            for(int n=0;n<cpuIds.Length;n++){
                var scope=ReadCpuPolicy(cpuIds[n]);
                check(scope.Priority==n%2+1 && scope.Placement==n/2+1,"Isolate CPU profile "+cpuIds[n]);
            }
            File.WriteAllText(CpuPath("9924"),"32");check(ReadCpuPolicy("9924").Stock,"Reject unsupported CPU priority");
            SaveCpuPolicy("9924",new CpuPolicy(1,1));
            entries.Add(new Game{Exe=Path.Combine(root,"second.exe"),Arguments="--second",Priority=1});
            Game.Save(db,entries);File.WriteAllText(settings,"3\n6\n1\n1\n2\n2\n1\n");
            string saved=File.ReadAllText(db),defaultsText=File.ReadAllText(settings);
            File.WriteAllText(pending,"interrupted");
            check(UseCleanLaunch(false) && clean.Text=="Resume profiles" && run.Text=="Clean launch" && play[0].Text==run.Text,"Pause game and Home launches after interruption");
            EndProfileLaunch(true);
            check(File.Exists(pending) && UseCleanLaunch(false),"A clean run never resumes saved overrides");
            File.WriteAllText(PowerFile,"unresolved");bool blocked=false;
            try{ResumeProfiles();}catch(InvalidOperationException){blocked=true;}
            check(blocked && File.Exists(pending) && profilesPaused,"Block resume before power recovery");File.Delete(PowerFile);
            using(new FileStream(pending,FileMode.Open,FileAccess.Read,FileShare.None)){
                blocked=false;try{ResumeProfiles();}catch(IOException){blocked=true;}
                check(blocked && profilesPaused,"Do not resume over a live panel's launch");
            }
            ResumeProfiles();
            check(!File.Exists(pending) && !UseCleanLaunch(false) && UseCleanLaunch(true) && clean.Text=="Clean launch","Resume only by explicit choice and keep one-off clean launches");
            check(File.ReadAllText(db)==saved && File.ReadAllText(settings)==defaultsText && ReadCpuPolicy("9924").Priority==1 && !File.Exists(db+".before-reset"),"Preserve all games, global defaults and CPU settings on recovery");
            BeginProfileLaunch();EndProfileLaunch(false);
            check(File.Exists(pending) && UseCleanLaunch(false),"Keep launch marker when closing before game exit");
            ResumeProfiles();BeginProfileLaunch();EndProfileLaunch(true);
            check(!File.Exists(pending) && !UseCleanLaunch(false),"A handled exit releases its marker");
            File.WriteAllText(pending,"test");ResetProfiles();var restored=Game.Load(db)[0];
            check(Array.TrueForAll(cpuIds,id=>!File.Exists(CpuPath(id))),"Manual reset clears per-model CPU settings");
            check(restored.Priority==0 && !restored.ReserveCpu && restored.Arguments=="" && restored.Options[0]==0 && Array.TrueForAll(restored.Render,x=>x==0) && !File.Exists(pending),"Explicit launch reset");
            check(Game.Load(db+".before-reset")[0].Priority==2,"Keep pre-reset profile backup");
        }finally{db=original;}
    }
    void ResetProfiles(){
        if(active!=null || launchMarker!=null)throw new InvalidOperationException("Close the running game before resetting profiles.");
        PowerCleanup(true);ResumeProfiles();
        if(File.Exists(db))File.Copy(db,db+".before-reset",true);
        foreach(string id in cpuIds)SaveCpuPolicy(id,new CpuPolicy());
        if(page==9)UpdateCpu();
        foreach(var item in entries){item.Options=new int[6];item.Render=new int[RenderOptions.Count];item.ReserveCpu=false;item.Priority=0;item.Arguments="";}
        profiles[4]=new int[6];apiCustom=new int[RenderOptions.Count];global.SelectedIndex=4;SelectProfile();LoadGame();Game.Save(db,entries);
        notice.Text="Launch settings reset to driver defaults.";
    }
    string lastGame="",launchType="";
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetBinaryType(string file,out uint type);
    internal static string GameType(string file){
        uint type;
        return !GetBinaryType(file,out type)?"unknown architecture":type==6?"64-bit":type==0?"32-bit":"other architecture";
    }
    internal static string ExitDetail(int code,double seconds){
        string hint;
        switch(unchecked((uint)code)){
            case 0xc0000135: hint="Missing DLL. Verify game files and required runtimes.";break;
            case 0xc000007b: hint="Invalid image. Check DLL architecture and game files.";break;
            case 0xc0000139: hint="Missing entry point. Verify game files and runtime versions.";break;
            case 0xc0000409: hint="Application stopped unexpectedly. Save a report for the faulting module.";break;
            case 0xc0000142: hint="DLL initialization failed.";break;
            case 0xc000001d: hint="Illegal instruction. Check CPU requirements.";break;
            case 0xc0000005: hint="Access violation. See Graphics tests for the faulting module.";break;
            case 0: hint=seconds<10?"Early exit or launcher handoff. Check Graphics tests and game logs.":"Process ended normally.";break;
            default: hint="Check the game log and System > Graphics tests.";break;
        }
        return String.Format(inv,"Exit 0x{0:X8} after {1:0.0}s. {2}",code,seconds,hint);
    }
    internal static bool LaunchDevice(Device d){return d!=null && d.Edk && !d.Excluded && d.Bound && (d.Wddm || d.Offer3D);}
    bool Available {get{return LaunchDevice(dev) && active==null && !installing && !drawing && !probing;}}
    void LaunchState(){
        run.Enabled=Available && Selected!=null;
        clean.Enabled=profilesPaused?active==null && !installing && !drawing && !probing:run.Enabled;
        clean.Text=profilesPaused?"Resume profiles":"Clean launch";
        run.Text=profilesPaused?"Clean launch":"Launch game";
        foreach(var button in play)button.Text=profilesPaused?"Clean launch":"Launch";
        UpdateRecent();
    }
    // Only read the names of known graphics components. Never load a game DLL here.
    internal static string LocalGraphics(string exe){
        var found=new List<string>();
        string dir=Path.GetDirectoryName(exe);
        foreach(string dll in new[]{"opengl32.dll","ps4gpu_gl.dll","ps4gpu_gl32.dll","vulkan-1.dll","dxgi.dll","d3d11.dll","d3d12.dll","d3d9.dll","libEGL.dll","libGLESv2.dll"})
            if(File.Exists(Path.Combine(dir,dll)))found.Add(dll);
        return found.Count==0?"None detected":String.Join(", ",found);
    }
    async void InspectGame(){
        var g=Selected;if(g==null)return;
        string file=g.Exe,name=Path.GetFileName(file);checkGame.Enabled=false;
        try{
            string detail=await Task.Run(()=>GameCheck.Scan(file)+"\n\nGame folder graphics files    "+LocalGraphics(file)+"\n\n"+RecentGameFault(name));
            if(IsDisposed || Disposing || g!=Selected)return;
            string type=GameType(file);
            bool undo=HasSoftwareReceipt(file);
            bool supported=HardwareReady(dev,live) && type=="64-bit" && Available && !undo;
            bool local=type=="64-bit" && ImportsOpenGl(detail) && Available;
            bool softwarePass=Passed(CpuGlTest);
            int choice=0;
            using(var d=new Form{Text="Check game",ClientSize=new Size(650,492),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,BackColor=bg,StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.None}){
                Caption(d,name+"     /     "+type,18,10,618,36,13,white,true);
                var output=new TextBox{Text=detail.Replace("\r\n","\n").Replace("\n",Environment.NewLine),Bounds=new Rectangle(20,55,610,178),Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Font=Font,BackColor=panel,ForeColor=white,BorderStyle=BorderStyle.None};
                d.Controls.Add(output);
                Caption(d,"OpenGL compatibility",18,241,390,31,12,white,true);
                var badge=Caption(d,undo?"LOCAL FILES ADDED":softwarePass?"CPU TEST PASSED":"CPU TEST AVAILABLE",400,245,227,22,9,undo?red:muted,true);
                badge.TextAlign=ContentAlignment.MiddleRight;
                Caption(d,undo?"The local CPU renderer stays in this folder for every launch, including Clean launch. Undo it before testing hardware OpenGL.":
                    local?"Try the included software renderer if Windows only offers OpenGL 1.1. This adds two files to the game folder until you undo it. CPU rendering can be slow.":
                    "Adding the CPU renderer requires a local x64 game with a direct OpenGL import. Only common direct imports are checked.",18,278,613,57,10,muted);
                ActionButton(d,undo?"Undo CPU OpenGL":"Use CPU OpenGL",20,341,192,delegate{choice=3;d.Close();},true).Enabled=undo || local;
                ActionButton(d,"Graphics tests",224,341,159,delegate{choice=4;d.Close();});
                Caption(d,supported?"One launch with the installed PS4 OpenGL driver":"Single-launch options require the live PS4 3D driver and no local override.",18,385,612,34,9,soft);
                ActionButton(d,"GDI presentation",20,430,177,delegate{choice=1;d.Close();}).Enabled=supported;
                ActionButton(d,"CPU hint once",207,430,164,delegate{choice=2;d.Close();}).Enabled=supported;
                d.CancelButton=ActionButton(d,"Close",493,430,137,delegate{d.Close();});
                d.ShowDialog(this);
            }
            if(choice==4)SelectPage(7);
            else if(choice==3)ChangeSoftwareGl(g,undo);
            else if(choice!=0)StartGame(g,true,choice);
        }catch(Exception ex){if(!IsDisposed)Error(ex);}finally{if(!IsDisposed)checkGame.Enabled=Selected!=null;}
    }
    bool plain;
    int launchSerial;
    DateTime launchedUtc;
    async void MatchCrash(int serial,string name,int pid,DateTime startUtc){
        // WER often writes Event 1000 just after process exit. Never attribute
        // an older crash with the same executable name to this launch.
        for(int attempt=0;attempt<3;attempt++){
            if(attempt!=0)await Task.Delay(1000*attempt);
            if(serial!=launchSerial || IsDisposed || Disposing)return;
            string fault=await Task.Run(()=>RecentGameFault(name,pid,startUtc));
            if(serial!=launchSerial || IsDisposed || Disposing)return;
            if(fault.Length==0)continue;
            lastGame+="    "+fault;UpdateTestSummary();
            notice.Text=fault;return;
        }
        lastGame+="    No matching crash event available for this launch.";UpdateTestSummary();
    }
    // The order matches the hardware rows in GraphicsTests. A game may import
    // multiple APIs. Don't infer the API from its title or an unrelated DLL.
    const int GlRoute=1,VkRoute=2,DxRoute=4,Dx12Route=8,Dx9Route=16;
    static int DirectRoutes(string report){
        const string prefix="Direct imports    ";
        if(!report.StartsWith(prefix,StringComparison.Ordinal))return 0;
        int routes=0;
        foreach(string token in report.Split('\r','\n')[0].Substring(prefix.Length).Split(',')){
            switch(token.Trim().ToLowerInvariant()){
                case "opengl32.dll":routes|=GlRoute;break;
                case "vulkan-1.dll":routes|=VkRoute;break;
                case "d3d11.dll":routes|=DxRoute;break;
                case "d3d12.dll":routes|=Dx12Route;break;
                case "d3d9.dll":routes|=Dx9Route;break;
            }
        }
        return routes;
    }
    int ChooseRoute(){
        int route=0;
        using(var dialog=new Form{Text="Choose the game's API",ClientSize=new Size(815,163),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,BackColor=bg,StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.None}){
            Caption(dialog,"The executable does not directly import a supported graphics API. Choose the one the game uses, or cancel if unsure. This runs a GPU test before launch.",16,7,783,76,10,white);
            for(int i=0;i<HardwareTests;i++){
                int id=i;
                ActionButton(dialog,apiNames[i],16+i*134,99,126,delegate{route=1<<id;dialog.Close();});
            }
            dialog.CancelButton=ActionButton(dialog,"Cancel",686,99,111,delegate{dialog.Close();});
            dialog.ShowDialog(this);
        }
        return route;
    }
    static bool HardwareReady(Device d,Snapshot sample){
        return LaunchDevice(d) && d.Wddm && d.Current && d.Stage=="8" && !d.ResetPending &&
            (sample.Caps&6)==6 && sample.Power==1 && sample.Pci==((Convert.ToUInt32(d.Id,16)<<16)|0x1002u);
    }
    static string HardwareBlock(Device d,Snapshot sample){
        if(HardwareReady(d,sample))return "";
        if(!d.Wddm)return "This display-only driver has no 3D engine. Check the driver options on Home.";
        if((sample.Caps&6)==6 && sample.Power!=1)return "GPU is outside D0. Resume Windows and refresh the panel.";
        string advice=d.StartupAdvice(sample.Caps,sample.Power);
        if(advice.Length==0)advice=d.CanRequest8?"Stage 0 is ready. Review the Stage 8 warnings on Home before testing.":"Check Graphics tests > Startup details and save a report.";
        return d.BootStatus(sample.Caps,sample.Power)+"\n\n"+advice;
    }
    static void RequireGameFiles(string file,int routes){
        string architecture=GameType(file);
        if(architecture!="64-bit" && architecture!="32-bit")throw new InvalidOperationException("Use a Windows x86 or x64 executable for a PS4 GPU launch.");
        if(architecture=="32-bit" && (routes&Dx12Route)!=0)throw new InvalidOperationException("The PS4 Direct3D 12 driver is x64 only. Select the 64-bit game binary.");
        if(HasSoftwareReceipt(file))throw new InvalidOperationException("Use Check game > Undo CPU OpenGL before testing the PS4 GPU.");
        string dir=Path.GetDirectoryName(file);
        foreach(string dll in new[]{"opengl32.dll","ps4gpu_gl.dll","ps4gpu_gl32.dll","vulkan-1.dll","dxgi.dll","d3d11.dll","d3d12.dll","d3d9.dll"}){
            int api=dll=="vulkan-1.dll"?VkRoute:dll=="dxgi.dll"?(DxRoute|Dx12Route):dll=="d3d11.dll"?DxRoute:dll=="d3d12.dll"?Dx12Route:dll=="d3d9.dll"?Dx9Route:GlRoute;
            if((routes&api)!=0 && File.Exists(Path.Combine(dir,dll)))
                throw new InvalidOperationException("The game's local "+dll+" can override the verified GPU route. Use Check game to review local files. Clean launch skips GPU verification.");
        }
    }
    // The probe loads the pinned file directly. Some games also accept a search
    // path. Keep this DLL read-locked while tracking the game, and leave the
    // parent environment, game directory and Windows runtime untouched.
    FileStream gameLoader;
    static string LoaderFolder {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Vulkan");}}
    static string WowLoaderFolder {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Win32","Vulkan");}}
    static string LoaderState(){
        try{return "x64 "+(MissingVulkan(false)?"missing":"present")+"    /    x86 "+(MissingVulkan(true)?"missing":"present");}
        catch(IOException){return "Loader status unavailable";}catch(UnauthorizedAccessException){return "Loader access unavailable";}
    }
    static bool MissingVulkan(bool wow){
        string system=wow?Environment.GetFolderPath(Environment.SpecialFolder.SystemX86):Environment.SystemDirectory;
        if(String.IsNullOrEmpty(system))throw new IOException("The WOW64 system directory is unavailable.");
        try{File.GetAttributes(Path.Combine(system,"vulkan-1.dll"));return false;}
        catch(FileNotFoundException){return true;}
    }
    static FileStream UsePrivateLoader(ProcessStartInfo info,string dir,bool wow=false){
        const string sha32="92FD925755F66D6A72F00C75F3D5A51753BC6E6689D26EB836C659384B60F123"; // native/loader_hash32.h
        const string sha="0F02AF6F59E99A2C05843D73601F4BFD78C04877846C8B0B426A221C416B7869"; // native/loader_hash.h
        const string error="Cannot verify the private Vulkan loader. Extract the original kit or install the matching Vulkan Runtime.";
        dir=Path.GetFullPath(dir);
        if(dir.Contains(";") || dir.StartsWith(@"\\",StringComparison.Ordinal))throw new IOException(error);
        for(var parent=new DirectoryInfo(dir);parent!=null;parent=parent.Parent)
            if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException(error);
        foreach(string entry in Directory.EnumerateFileSystemEntries(dir)){
            string name=Path.GetFileName(entry);
            if((File.GetAttributes(entry)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0 ||
               !(name=="vulkan-1.dll" || name=="NOTICE.txt"))throw new IOException(error);
        }
        string path=Path.Combine(dir,"vulkan-1.dll");
        var held=File.OpenRead(path);
        try{
            if(Gpu.Digest(path)!=(wow?sha32:sha))throw new IOException(error);
            string old=info.EnvironmentVariables["PATH"];
            info.EnvironmentVariables["PATH"]=String.IsNullOrEmpty(old)?dir:dir+";"+old;
            return held;
        }catch{held.Dispose();throw;}
    }
    void CheckGpuLaunch(string root,Action<bool,string> check){
        check(profiles[1][5]==1 && HardwareTests==5 && apiCodes[2]=="dx" && apiCodes[3]=="dx12" && apiCodes[4]=="dx9" && apiCodes[WarpTest]=="warp","Balanced requests hardware and CPU comparisons stay opt-in");
        check(DirectRoutes("Direct imports    opengl32.dll, fmod.dll\nMissing d3d11.dll")==GlRoute &&
            DirectRoutes("Direct imports    vulkan-1.dll, d3d11.dll, d3d12.dll")== (VkRoute|DxRoute|Dx12Route) &&
            DirectRoutes("Direct imports    dxgi.dll, libGLESv2.dll")==0,"Match complete direct API imports only");
        check(DirectRoutes("Direct imports    msvcr100.dll, d3d9.dll, d3dx9_43.dll")==Dx9Route &&
            DirectRoutes("Direct imports    D3D9.DLL, d3d11.dll")== (Dx9Route|DxRoute),"Use the game's actual D3D9 preflight instead of a D3D11 comparison");
        check(!ProbeSucceeded(4,"Passed    D3D11 WARP (software)") && !ProbeSucceeded(4,"Passed    Host D3D9 HAL / 230400 pixels verified / accepted 4 presents") &&
            ProbeSucceeded(4,"Passed    PS4 D3D9 HAL / 230400 pixels verified / accepted 4 presents"),"D3D9 requires its own physical PS4 draw and presentation evidence");
        check(!ProbeSucceeded(0,"Passed    CPU rendering only") && !ProbeSucceeded(2,"Passed    D3D11 WARP (software)") &&
            !ProbeSucceeded(1,"Timeout    GPU readback passed") && ProbeSucceeded(2,"Passed    D3D11 via DXVK + RADV / 1843200 pixels / accepted 12 presents"),"Reject software or stale results at GPU launch");
        check(!ProbeSucceeded(3,"Passed    Host D3D12 / 230400 pixels verified") && !ProbeSucceeded(3,"Passed    D3D12 via VKD3D + RADV") &&
            ProbeSucceeded(3,"Passed    D3D12 via VKD3D + RADV / 230400 pixels verified"),"Require D3D12 hardware modules and pixels");
        check(!ProbeSucceeded(0,"Pixel readback and swap calls passed (GLSL)    OpenGL x64 / PS4 ICD loaded True") &&
            ProbeSucceeded(0,"Pixel readback and swap calls passed (GLSL)    OpenGL x64 / PS4 ICD loaded True / WGL presentation confirmed.") &&
            !ProbeSucceeded(1,"Passed    4 KiB GPU readback passed.") &&
            ProbeSucceeded(1,"Passed    Panel-only loader in use. 4 KiB GPU readback passed. 4 draws and presents / 230400 pixels verified."),"Allow the expected hardware GL and Vulkan probe results");
        var unit=new Device{Id="9924",Service="ps4gpu",Version="1.1.0.6",Marker="MCFG",Bound=true,Healthy=true,Stage="8"};
        var sample=new Snapshot{Caps=7,Power=1,Pci=0x99241002};
        check(HardwareReady(unit,sample),"Live WDDM in D0 with matching PCI ID");
        sample.Caps=3;check(!HardwareReady(unit,sample),"A saved Stage 8 request cannot enable launch");
        sample.Caps=7;sample.Power=4;check(!HardwareReady(unit,sample),"No launch in D3");
        sample.Power=1;sample.Pci=0x99231002;check(!HardwareReady(unit,sample),"No launch using a different GPU");
        var child=new ProcessStartInfo{UseShellExecute=false};string old=Environment.GetEnvironmentVariable("PATH");
        using(var held=UsePrivateLoader(child,LoaderFolder))
            check(held.CanRead && child.EnvironmentVariables["PATH"].StartsWith(LoaderFolder,StringComparison.OrdinalIgnoreCase) &&
                old==Environment.GetEnvironmentVariable("PATH"),"Pinned Vulkan loader is offered only on the game PATH");
        using(var held=UsePrivateLoader(child,WowLoaderFolder,true))
            check(held.CanRead && child.EnvironmentVariables["PATH"].StartsWith(WowLoaderFolder,StringComparison.OrdinalIgnoreCase),"Use the pinned WOW64 loader only for a 32-bit child");
        bool wrong=false;try{UsePrivateLoader(child,LoaderFolder,true).Dispose();}catch(IOException){wrong=true;}
        check(wrong,"Reject an x64 private loader for an x86 child");
        string fixture=Path.Combine(root,"loader-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixture);
        string file=Path.Combine(fixture,"vulkan-1.dll"),extra=Path.Combine(fixture,"unexpected.dll");
        try{
            File.WriteAllText(file,"incorrect hash");
            bool blocked=false;try{UsePrivateLoader(child,fixture).Dispose();}catch(IOException){blocked=true;}
            check(blocked,"Reject modified game Vulkan runtime");
            File.Copy(Path.Combine(LoaderFolder,"vulkan-1.dll"),file,true);File.WriteAllText(extra,"unrelated");
            blocked=false;try{UsePrivateLoader(child,fixture).Dispose();}catch(IOException){blocked=true;}
            check(blocked,"Reject unexpected files in game loader folder");
        }finally{File.Delete(extra);File.Delete(file);Directory.Delete(fixture);}
    }
    string ProfileStamp(Game g){
        return nextPowerId+"/"+(nextPlan==null?"":nextPlan.Selected.ToString())+"/"+String.Join("/",g.Options)+"/"+String.Join("/",g.Render)+"/"+String.Join("/",ApiSettings)+"/"+global.SelectedIndex+"/"+String.Join("/",profiles[global.SelectedIndex])+"/"+
            g.Priority+"/"+g.ReserveCpu+"/"+ReadCpuPolicy(dev.Id).Summary+"/"+(g==Selected?args.Text:g.Arguments);
    }
    async Task<bool> CheckLaunchGpu(Game g,Device source,int routes,bool usePrivate,ProcessStartInfo info){
        int generation=deviceGeneration;
        var selected=Selected;
        string file=g.Exe,stamp=ProfileStamp(g);
        bool wow=launchType=="32-bit";
        var modified=File.GetLastWriteTimeUtc(file);
        SetTesting(true);
        try{
            for(int i=0;i<HardwareTests;i++){
                if((routes&(1<<i))==0)continue;
                string value=await ProbeOne(i,generation,info,wow);
                if(IsDisposed || Disposing)return false;
                RefreshDevice();
                if(value==null || generation!=deviceGeneration || dev.Generation!=source.Generation ||
                   !HardwareReady(dev,live) || active!=null || installing || drawing || selected!=Selected ||
                   !entries.Contains(g) || g.Exe!=file || modified!=File.GetLastWriteTimeUtc(file) || stamp!=ProfileStamp(g))
                    throw new InvalidOperationException("Game, profile or driver state changed during GPU testing. Review the settings and try again.");
                if(!ProbeSucceeded(i,value)){
                    SelectPage(7);notice.Text="Launch stopped. "+apiNames[i]+" GPU test failed.";
                    Details(notice.Text,value);return false;
                }
                if(i==1 && value.Contains("Panel-only loader")!=usePrivate)
                    throw new InvalidOperationException("Vulkan loader changed or failed. Check the system matching Vulkan Runtime.");
            }
            RequireGameFiles(file,routes);
            if(GameType(file)!=launchType)throw new IOException("Game architecture changed. Try again.");
            if((routes&VkRoute)!=0 && MissingVulkan(wow)!=usePrivate)throw new IOException("Vulkan runtime changed. Try again.");
            return true;
        }finally{SetTesting(false);}
    }
    async void StartGame(Game g,bool unmodified=false,int comparison=0){
        try{await PrepareLaunch(g,unmodified,comparison);}
        catch(Exception e){if(!IsDisposed && !Disposing)Error(e);}
    }
    async Task PrepareLaunch(Game g,bool unmodified,int comparison){
        if(g==null || !Available)return;
        var previousDevice=dev;RefreshDevice();
        var current=dev;if(!Available || current.Instance!=previousDevice.Instance || current.Version!=previousDevice.Version || current.Service!=previousDevice.Service)return;
        unmodified=UseCleanLaunch(unmodified);
        if(Selected!=null)Save();
        var info=unmodified?g.CleanLaunch():g.LaunchInfo(profiles[global.SelectedIndex],ApiSettings);
        launchType=GameType(info.FileName);
        bool wow=launchType=="32-bit";
        bool gpu=!unmodified && (g.Options[5]==0?profiles[global.SelectedIndex][5]:g.Options[5])==1;
        int routes=0;bool usePrivate=false;
        string stamp=gpu?ProfileStamp(g):"";
        DateTime modified=gpu?File.GetLastWriteTimeUtc(g.Exe):DateTime.MinValue;
        string warning=current.Id=="9924" && !current.HasRecoveryRecords && launchType=="32-bit"?"This older Pro driver has no 32-bit GPU support.\n":
            (live.Caps&4)==0?"Full WDDM is unconfirmed. Check Graphics tests.\n":"";
        if(gpu){
            string block=HardwareBlock(current,live);
            if(block.Length!=0){SelectPage(7);Details("Launch stopped • PS4 GPU unavailable",block);return;}
            if(wow && !current.HasRecoveryRecords)throw new InvalidOperationException("Update the PS4 driver for verified 32-bit hardware launches.");
            routes=DirectRoutes(GameCheck.Scan(g.Exe));
            if(routes==0){RequireGameFiles(g.Exe,0);routes=ChooseRoute();}
            if(routes==0)return;
            RequireGameFiles(g.Exe,routes);
            var names=new List<string>();
            for(int i=0;i<HardwareTests;i++)if((routes&(1<<i))!=0)names.Add(apiNames[i]);
            warning="Test "+launchType+" "+String.Join(", ",names)+" on the PS4 GPU first. Games may choose a different renderer after launch.\n";
            usePrivate=(routes&VkRoute)!=0 && MissingVulkan(wow);
            if(usePrivate)warning+="System Vulkan loader missing. Try the verified loader on this game's PATH only. Some games still require the matching Vulkan Runtime.\n";
        }
        if(comparison!=0){
            if(!HardwareReady(current,live) || launchType!="64-bit" || !unmodified)return;
            info.EnvironmentVariables[comparison==1?"PS4_GL_GDI":"LIBGL_ALWAYS_SOFTWARE"]="1";
            warning+=(comparison==1?"OpenGL GDI presentation":"OpenGL CPU rendering")+" for this process only.\n";
        }
        if(HasSoftwareReceipt(g.Exe))warning+="Local CPU OpenGL files were added to this folder. Use Check game to undo.\n";
        if(current.Offer3D)warning+="This display-only driver provides no PS4 3D acceleration.\n";
        if(profilesPaused)warning+=PausedNotice+"\n";
        var powerChoice=unmodified?null:nextPlan;
        var launchCpu=unmodified?new CpuPolicy():EffectiveCpuPolicy(g,ReadCpuPolicy(current.Id));
        if(!unmodified)warning+="CPU    /    Direct game process only    /    "+launchCpu.Summary+"\n";
        if(powerChoice!=null)warning+="All apps on AC until game exit. Reopen Liverpool after an interruption to restore.\nCurrent    "+powerChoice.Preview+"\n";
        if(!unmodified)warning+=RenderOptions.Describe(info)+"\n";
        string prompt=unmodified?"Start without saved arguments or profile? A visible HUD still measures presents.":"Launch with this profile?";
        if(MessageBox.Show(this,warning+prompt+"\n\n"+info.FileName+"\n"+info.Arguments,"Game launcher",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        if(gpu){
            if(!Available || g.Exe!=info.FileName || stamp!=ProfileStamp(g) || modified!=File.GetLastWriteTimeUtc(g.Exe))
                throw new InvalidOperationException("Launch settings or game files changed. Review your profile and try again.");
            if(!await CheckLaunchGpu(g,current,routes,usePrivate,info))return;
        }
        if(!unmodified && (!Available || !launchCpu.Equals(EffectiveCpuPolicy(g,ReadCpuPolicy(current.Id))) || powerChoice!=nextPlan))
            throw new InvalidOperationException("The CPU profile changed. Review settings and launch again.");
        gameGpu=gamePeak=-1;gameSamples=0;
        plain=unmodified;launchSerial++;
        lastGame=DateTime.UtcNow.ToString("u")+"    "+Path.GetFileName(g.Exe)+"    "+launchType+(comparison==1?"    GL GDI":comparison==2?"    GL CPU":plain?"    clean":"    profiled")+"    local graphics files    "+LocalGraphics(g.Exe);
        if(!plain)lastGame+="    "+RenderOptions.Describe(info);
        if(gpu)lastGame+="    GPU preflight passed"+(usePrivate?"    private Vulkan loader offered via PATH":"");
        UpdateTestSummary();
        if(!plain)BeginProfileLaunch();
        try{
            if(usePrivate)gameLoader=UsePrivateLoader(info,wow?WowLoaderFolder:LoaderFolder,wow);
            ApplyGamePower(current,powerChoice);
            if(!plain && current.HasRecoveryRecords && HardwareReady(current,live))present=PresentChannel.Create(info);
            launchedUtc=DateTime.UtcNow;
            active=Process.Start(info);
            if(active==null)throw new InvalidOperationException("Windows returned no game process.");
            try{launchedUtc=active.StartTime.ToUniversalTime();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }catch(Exception ex){
            ReleasePresent();
            PowerCleanup(powerChoice!=null);
            if(gameLoader!=null){gameLoader.Dispose();gameLoader=null;}
            var win=ex as System.ComponentModel.Win32Exception;
            lastGame+=win==null?"    Start failed":"    Win32 error "+win.NativeErrorCode;
            EndProfileLaunch(true);
            notice.Text="Launch failed. Check Graphics tests or Save report.";UpdateTestSummary();throw;
        }
        purge.Enabled=false;playing=g;elapsed.Restart();g.LastPlayed=DateTime.UtcNow.Ticks;LaunchState();
        notice.Text="Playing   /   "+Path.GetFileName(g.Exe);
        cpuSessionReport="Clean launch. No process settings applied.";
        if(!plain)ApplyCpuPolicy(current,launchCpu);
        SyncFrameCapture();
    }
    void FinishGame(){
        if(active==null)return;
        RestoreChildPolicy();gameCpuChanges=null;PowerCleanup(false);
        if(gameLoader!=null){gameLoader.Dispose();gameLoader=null;}
        string timing=EndCaptureSummary();
        FinishCpuCapture("Game ended");
        StopTrace();ReleasePresent();elapsed.Stop();playing.Seconds+=(long)elapsed.Elapsed.TotalSeconds;
        bool exited=active.HasExited;
        int code=exited?active.ExitCode:0;
        string detail=exited?ExitDetail(code,elapsed.Elapsed.TotalSeconds):"Panel closed while running.";
        lastGame+="    "+detail+"    "+GameGpuSummary()+timing;
        gameGpu=-1;
        if(exited && code!=0 && toolsStarted)MatchCrash(launchSerial,Path.GetFileName(playing.Exe),active.Id,launchedUtc);
        active.Dispose();active=null;playing=null;
        // A handled child failure is different from an interrupted panel or OS session.
        EndProfileLaunch(exited);
        Game.Save(db,entries);LoadGame();UpdateTestSummary();
        notice.Text=launchType+"    /    "+detail;
    }
}
