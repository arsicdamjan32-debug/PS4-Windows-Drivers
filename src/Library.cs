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
    Label duration;
    Process active;Game playing;bool changing;
    readonly Stopwatch elapsed=new Stopwatch();
    static string settings {get{return Path.Combine(Path.GetDirectoryName(db),"defaults.txt");}}
    static string pending {get{return Path.Combine(Path.GetDirectoryName(db),"launch.pending");}}
    int LoadDefaults(){
        if(preview)return 1;
        try{
            if(File.Exists(pending))return 4;
            if(!File.Exists(settings))return 4;
            string[] parts=File.ReadAllLines(settings);
            if(parts.Length!=7)return 4;
            var item=new Game{Exe=Application.ExecutablePath};
            for(int i=0;i<6;i++)item.Options[i]=int.Parse(parts[i+1]);item.Validate();
            int index=int.Parse(parts[0]);if(index<0 || index>4)return 4;
            profiles[4]=item.Options;return index;
        }catch(Exception){return 4;}
    }
    void SelectProfile(){
        changing=true;
        int index=global.SelectedIndex;
        for(int n=0;n<6;n++){defaults[n].SelectedIndex=profiles[index][n];defaults[n].Enabled=index==4;}
        changing=false;SaveProfile();
    }
    void SaveProfile(){
        if(changing || preview)return;
        if(global.SelectedIndex==4)for(int n=0;n<6;n++)profiles[4][n]=defaults[n].SelectedIndex;
        try{Directory.CreateDirectory(Path.GetDirectoryName(db));File.WriteAllText(settings,global.SelectedIndex+Environment.NewLine+String.Join(Environment.NewLine,profiles[4]));}
        catch(Exception e){notice.Text=e.Message;}
    }
    void BuildDisplay(){
        var p=Card(pages[2],0,0,960,264);
        Caption(p,"Global graphics",20,10,360,40,17,white,true);
        Caption(p,"Choose Custom to edit. Inherit uses the driver default.",405,16,410,30,9,muted);
        ActionButton(p,"Custom",812,14,125,delegate{global.SelectedIndex=4;});
        for(int n=0;n<6;n++){
            int x=22+n%3*310,y=66+n/3*88;
            Caption(p,Game.Titles[n],x,y,282,24,10,white,true);
            var c=defaults[n]=new ComboBox();AddSelector(p,c,x,y+30,287);c.Items.AddRange(Game.Labels[n]);
            c.SelectedIndexChanged+=delegate{SaveProfile();};
        }
        var d=Card(pages[2],0,276,960,258);
        Caption(d,"Display",20,12,230,42,17,white,true);
        modeLabel=Caption(d,"",22,56,901,38,12,white);
        Caption(d,"This driver inherits the firmware mode. Custom timings, scaling, sharpening, color controls and enhanced sync require additional hardware support.",22,101,904,58,10,muted);
        string[] features={"Custom mode","Scaling","Sharpening","Color controls","Enhanced sync"};
        for(int i=0;i<5;i++)ActionButton(d,features[i],22+i*185,156,173,delegate{}).Enabled=false;
        cacheSize=Caption(d,"Shared Mesa shader files",22,205,460,32,10,muted);
        measure=ActionButton(d,"Check size",542,205,172,delegate{CheckCache(false);});
        purge=ActionButton(d,"Clear cache",730,205,201,delegate{CheckCache(true);});purge.Enabled=false;
    }
    void BuildLibrary(){
        library=Card(pages[1],0,0,960,534);
        Caption(library,"Game profiles",20,10,360,44,17,white,true);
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
        AddSelector(library,priority,185,240,290);priority.Items.AddRange(new[]{"Default","Below normal","Above normal"});priority.SelectedIndexChanged+=delegate{SaveIfSelected();};
        duration=Caption(library,"",502,173,428,45,9,muted);
        reserve.SetBounds(503,239,425,30);reserve.Text="Leave logical CPU 0 free for the system";library.Controls.Add(reserve);
        reserve.CheckedChanged+=delegate{SaveIfSelected();};
        for(int n=0;n<6;n++){
            int x=22+n%3*310,y=316+n/3*67;
            Caption(library,Game.Titles[n],x,y,282,22,9,muted,true);
            var c=inputs[n]=new ComboBox();AddSelector(library,c,x,y+23,287);c.Items.AddRange(Game.Labels[n]);
            c.SelectedIndexChanged+=delegate{SaveIfSelected();};
        }
        ActionButton(library,"Defaults",22,470,130,delegate{Preset(new int[6]);});
        ActionButton(library,"Steady 30",164,470,130,delegate{Preset(new[]{2,2,2,2,2,1});});
        ActionButton(library,"Target 60",306,470,130,delegate{Preset(new[]{6,1,1,2,2,1});});
        run=ActionButton(library,"Launch game",720,470,216,Launch,true);
    }
    void SaveIfSelected(){if(!loading && Selected!=null)try{Save();}catch(Exception e){Error(e);}}
    void SaveDetails(){Selected.ReserveCpu=reserve.Checked;Selected.Arguments=args.Text;Selected.Priority=Math.Max(0,priority.SelectedIndex);UpdateRecent();}
    void LoadDetails(){
        var g=Selected;reserve.Enabled=g!=null;reserve.Checked=g!=null && g.ReserveCpu;args.Enabled=priority.Enabled=g!=null;
        args.Text=g==null?"":g.Arguments??"";priority.SelectedIndex=g==null?0:g.Priority;
        duration.Text=g==null?"Choose an executable to begin.":(g.Seconds/60)+" minutes played   /   Inherit uses the global profile";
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
    void SafeReset(){
        if(MessageBox.Show(this,"Clear all launch overrides and arguments for future launches? This leaves the installed driver and running games alone.","Reset profiles",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        ResetProfiles();
    }
    internal void TestRecovery(string root,Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
        string original=db;
        try{
            db=Path.Combine(root,"profiles.json");
            entries.Add(new Game{Exe=Application.ExecutablePath,Priority=2,ReserveCpu=true,Arguments="--test",Options=new[]{6,1,2,0,1,0}});
            Game.Save(db,entries);File.WriteAllText(pending,"test");ResetProfiles();var restored=Game.Load(db)[0];
            check(restored.Priority==0 && !restored.ReserveCpu && restored.Arguments=="" && restored.Options[0]==0 && !File.Exists(pending),"Interrupted launch reset");
            check(Game.Load(db+".before-reset")[0].Priority==2,"Keep pre-reset profile backup");
        }finally{db=original;}
    }
    void ResetProfiles(){
        if(File.Exists(db))File.Copy(db,db+".before-reset",true);
        foreach(var item in entries){item.Options=new int[6];item.ReserveCpu=false;item.Priority=0;item.Arguments="";}
        profiles[4]=new int[6];global.SelectedIndex=4;SelectProfile();LoadGame();Game.Save(db,entries);
        File.Delete(pending);notice.Text="Launch settings reset to driver defaults.";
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
            case 0xc0000142: hint="DLL initialization failed.";break;
            case 0xc000001d: hint="Illegal instruction. Check CPU requirements.";break;
            case 0xc0000005: hint="Access violation. Check the faulting module in Event Viewer.";break;
            case 0: hint=seconds<10?"Early exit or launcher handoff. Try Steam and System > OpenGL test.":"Process ended normally.";break;
            default: hint="Check the game log and System > OpenGL test.";break;
        }
        return String.Format(inv,"Exit 0x{0:X8} after {1:0.0}s. {2}",code,seconds,hint);
    }
    void StartGame(Game g){
        if(g==null || active!=null || monitor==IntPtr.Zero)return;
        var current=Device.Scan();if(!current.CanRender || current.Instance!=dev.Instance || current.Version!=dev.Version){RefreshDevice();return;}
        if(Selected!=null)Save();var info=g.LaunchInfo(profiles[global.SelectedIndex]);
        launchType=GameType(info.FileName);
        string warning=current.Pro3D && launchType=="32-bit"?"The Pro driver has no 32-bit GPU support.\n":
            (live.Caps&4)==0?"Full WDDM is unconfirmed. Check System > OpenGL test.\n":"";
        if(MessageBox.Show(this,warning+"Launch with this profile?\n\n"+info.FileName+"\n"+info.Arguments,"Game launcher",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        File.WriteAllText(pending,DateTime.UtcNow.ToString("o"));
        lastGame=DateTime.UtcNow.ToString("u")+"    "+Path.GetFileName(g.Exe)+"    "+launchType;
        try{
            active=Process.Start(info);
            if(active==null)throw new InvalidOperationException("Windows returned no game process.");
        }catch(Exception ex){
            var win=ex as System.ComponentModel.Win32Exception;
            lastGame+=win==null?"    Start failed":"    Win32 error "+win.NativeErrorCode;
            File.Delete(pending);throw;
        }
        purge.Enabled=false;playing=g;elapsed.Restart();g.LastPlayed=DateTime.UtcNow.Ticks;run.Enabled=false;UpdateRecent();
        notice.Text="Playing   /   "+Path.GetFileName(g.Exe);
        if(g.ReserveCpu)try{
            long mask=active.ProcessorAffinity.ToInt64() & ~1L;
            if(mask!=0)active.ProcessorAffinity=new IntPtr(mask);
        }catch(Exception){notice.Text="Game running with unchanged CPU affinity.";}
        if(g.Priority!=0)try{active.PriorityClass=g.Priority==1?ProcessPriorityClass.BelowNormal:ProcessPriorityClass.AboveNormal;}catch(Exception){notice.Text="Game running with unchanged priority.";}
        if(capture.Checked)StartTrace();
    }
    void FinishGame(){
        if(active==null)return;
        StopTrace();elapsed.Stop();playing.Seconds+=(long)elapsed.Elapsed.TotalSeconds;
        bool exited=active.HasExited;
        int code=exited?active.ExitCode:0;
        string detail=exited?ExitDetail(code,elapsed.Elapsed.TotalSeconds):"Panel closed while running.";
        lastGame+="    "+detail;
        active.Dispose();active=null;playing=null;
        if(code<0){ResetProfiles();detail+=" Launch profiles reset.";}
        else {Game.Save(db,entries);File.Delete(pending);LoadGame();}
        notice.Text=launchType+"    /    "+detail;
    }
}
