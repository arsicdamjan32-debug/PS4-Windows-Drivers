using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class Dashboard:Form {
    static readonly Color bg=Color.FromArgb(16,16,16),panel=Color.FromArgb(32,32,32),muted=Color.FromArgb(177,177,177),
        hot=Color.FromArgb(222,0,52),mint=Color.FromArgb(239,239,243),white=Color.FromArgb(250,250,252),control=Color.FromArgb(54,54,54),red=Color.FromArgb(255,52,87);
    static string db=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Liverpool","profiles.json");
    Device dev; IntPtr monitor;
    string lastDraw="";
    bool drawing;
    internal string DrawRecord {get{return lastDraw;}}
    internal void RememberDraw(Device source,string detail){
        if(dev.Instance==source.Instance && dev.Version==source.Version && dev.Service==source.Service)
            lastDraw=DateTime.UtcNow.ToString("u")+"    "+detail;
    }
    long idle,total;
    readonly Timer timer=new Timer{Interval=1000};
    readonly ComboBox games=new ComboBox(); readonly ComboBox[] inputs=new ComboBox[6];
    readonly Label[] values=new Label[3]; readonly Chart[] charts=new Chart[3];
    readonly Label[] metricTitles=new Label[3];
    Panel library,diagnostics;
    Label handoff,startup,result,status,headline,notice; Button run,arm,reset,test,install,copyTest; bool installing;
    readonly List<Game> entries; bool loading;
    Game Selected {get{return games.SelectedItem as Game;}}
    Label Caption(Control parent,string s,int x,int y,int w,int h,float size,Color color,bool bold=false){
        var l=new Label{Text=s,Bounds=new Rectangle(x,y,w,h),Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
        parent.Controls.Add(l);return l;
    }
    Panel Box(int x,int y,int w,int h){var p=new Panel{Bounds=new Rectangle(x,y,w,h),BackColor=panel};Controls.Add(p);return p;}
    Button ActionButton(Control p,string s,int x,int y,int w,Action act,bool main=false){
        var bt=new Button{Text=s,Bounds=new Rectangle(x,y,w,34),BackColor=main?hot:control,ForeColor=white,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Segoe UI",9,FontStyle.Bold)};
        bt.FlatAppearance.BorderSize=0;
        bt.Paint+=delegate(object sender,PaintEventArgs e){
            if(bt.Enabled)return;
            e.Graphics.Clear(bt.BackColor);
            TextRenderer.DrawText(e.Graphics,bt.Text,bt.Font,bt.ClientRectangle,muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        };bt.Click+=delegate{try{act();}catch(Exception ex){Error(ex);}}; p.Controls.Add(bt);return bt;
    }
    void Error(Exception e){MessageBox.Show(this,e.Message,"Liverpool",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    void AddSelector(Control p,ComboBox m,int x,int y,int width){
        m.SetBounds(x,y,width,30);m.DropDownStyle=ComboBoxStyle.DropDownList;m.FlatStyle=FlatStyle.Flat;m.BackColor=control;m.ForeColor=white;m.Font=new Font("Segoe UI",10);m.DrawMode=DrawMode.OwnerDrawFixed;m.ItemHeight=21;
        m.DrawItem+=delegate(object sender,DrawItemEventArgs e){
            if(e.Bounds.Width<=0)return;
            bool focus=(e.State&DrawItemState.Selected)!=0;
            var fill=focus?hot:control;
            using(var brush=new SolidBrush(fill))e.Graphics.FillRectangle(brush,e.Bounds);
            string label=e.Index<0?"Select a game executable…":m.Items[e.Index].ToString();
            TextRenderer.DrawText(e.Graphics,label,m.Font,e.Bounds,m.Enabled?white:muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        };p.Controls.Add(m);
    }
    public Dashboard(bool preview=false,bool compactPreview=false){
        Text=Device.ProOnly?"Liverpool   /   PS4 Pro only":"Liverpool   /   PS4 Graphics";BackColor=bg;ForeColor=white;FitWindow(preview && compactPreview);
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.None;
        AutoScaleMode=AutoScaleMode.None;Font=new Font("Segoe UI",9);
        this.preview=preview;
        // Restore a prior plan before any profile parsing or UI setup that can
        // fail on a stripped image. Self-tests never touch real power policy.
        if(!preview && File.Exists(PowerFile))try{powerStatus=GamePower.Recover(plans,PowerFile);}
        catch(Exception e){powerStatus="Check Power Options. Temporary plan recovery failed. "+e.Message;}
        entries=preview?new List<Game>():Game.Load(db);
        BuildShell();
        foreach(var g in entries)games.Items.Add(g);
        if(entries.Count>0) games.SelectedIndex=0;else LoadGame();
        if(preview)DisplayDevice(new Device());else {
            bool recover=File.Exists(pending);
            if(recover)ResetProfiles();
            RefreshDevice();timer.Tick+=delegate{Tick();};timer.Start();StartTray();
            if(recover)notice.Text="Previous launch interrupted. Restored driver defaults. Profile backup retained.";
            if(powerStatus.Length>0)notice.Text=powerStatus;
        }
    }
    void RefreshDevice(){
        if(monitor!=IntPtr.Zero){Gpu.CloseMonitor(monitor);monitor=IntPtr.Zero;}
        DisplayDevice(Device.Scan());
    }
    internal void DisplayDevice(Device detected){
        if(dev==null || dev.Instance!=detected.Instance || dev.Version!=detected.Version || dev.Service!=detected.Service || dev.Stage!=detected.Stage || dev.StartUtc!=detected.StartUtc)
            {lastDraw="";ClearTests();ClearSamples();}
        if(nextPowerMode!=0 && (dev==null || dev.Instance!=detected.Instance || !CanEditCpu(detected) || detected.Id!=nextPowerId))ResetClockChoice();
        dev=detected;UpdateDesktopRoute(true);purge.Enabled=false;headline.Text=dev.Name;status.Text=dev.Summary();
        test.Visible=arm.Visible=reset.Visible=dev.Wddm;
        run.Visible=clean.Visible=!dev.Excluded;
        bool pro=dev.Id=="9924" && !dev.Pro3D;
        copyTest.Visible=pro && (dev.Current || dev.CancelOldCopy);copyTest.Enabled=!installing && (dev.CanCopy || dev.PendingCopy);
        copyTest.Text=dev.PendingCopy?"Cancel 2D test":"Test 2D once";
        diagnostics.Visible=pro;quick.Visible=!pro;
        metricTitles[0].Text=pro?"STARTUP   /   PRESENTS":"GPU   /   3D ENGINE";
        metricTitles[1].Text=pro?"STARTUP   /   DATA COPIED":"APU   /   TEMPERATURE";
        charts[0].Visible=charts[1].Visible=!pro;
        handoff.Text=dev.ProReport!=""?dev.ProReport:dev.StoreStatus+(pro?Environment.NewLine+"The Gladius driver records the display handoff when it starts.":"");
        startup.Text=dev.StartReport!=""?dev.StartReport:"No startup record available. After installing the driver, restart and let the desktop run for two minutes, then select Refresh.";
        install.Enabled=!installing && dev.Reason=="";
        install.Text=InstallLabel();
        if(!preview && dev.Bound && dev.Edk && !dev.Excluded)monitor=Gpu.OpenMonitor(0);
        if(!pro && !dev.Wddm)notice.Text="Connect a supported console to enable driver actions.";
        UpdateHome();
        arm.Enabled=!installing && dev.CanRequest8;reset.Enabled=!installing && dev.CanRender;test.Enabled=!installing && !drawing && dev.CanRender;
        LaunchState();
        if(pro)notice.Text=dev.CopyReport!=""?"Last SDMA record    /    "+dev.CopyReport:"Startup counters cover initial desktop activity. Select Refresh to read the latest record.";
        else if(dev.Wddm)notice.Text=dev.EngineReport!="" && (dev.EngineProblem || dev.Queued || dev.FullStart)?dev.EngineReport:dev.LastStart==""?"No startup record available. Use Draw test to verify 3D rendering.":dev.LastStart+"    /    Save report for details";
        result.ForeColor=mint;result.Text=dev.Reason!=""?dev.Reason:dev.Offer3D?"Optional Pro x64 3D test. Back up Windows before replacing this display driver.":
            dev.RecoveryUpgrade?"A previous test is guarded. Update at Stage 0 to archive it after the desktop is confirmed.":
            dev.CanInstallFresh3D?"Choose Install + Stage 8 for the GPU test, or stay at display-only Stage 0.":
            dev.StoreStatus+ (dev.Wddm?". Starts at Stage 0." : ". Install display first, then restart to check Pro 3D eligibility.");
        Poll();UpdateBootLabels();
    }
    async void QueueCopy(){
        bool enable=!dev.PendingCopy;copyTest.Enabled=false;
        try{
            int exit=await Task.Run(()=>{
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,enable?"--copy-once":"--cancel-copy"){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                    p.WaitForExit();return p.ExitCode;
                }
            });
            RefreshDevice();
            if(exit==1)result.Text="Could not change the Pro test. Check driver, firmware and last probe.";
            else if(exit==0 && !enable)result.Text="Pending SDMA test cancelled.";
        }catch(Exception e){Error(e);}finally{copyTest.Enabled=dev.CanCopy || dev.PendingCopy;}
    }
    async void InstallDriver(){
        if(installing || probing || drawing || active!=null){notice.Text="Close the game or finish the test first.";return;}
        installing=true;LaunchState();install.Enabled=false;install.Text="Checking…";
        try{
            var d=Device.Scan();Install.RequireMatch(d,dev.Id);
            bool guided=false;
            if(!d.RecoveryUpgrade && (d.CanInstallFresh3D || (d.Firmware && (d.Liverpool || d.Select3D)))){
                var choice=ChooseInstall(d);
                if(choice==DialogResult.Cancel)return;
                guided=choice==DialogResult.Yes;
            }
            bool fresh=guided && d.CanInstallFresh3D;
            bool request=guided && (fresh || d.CanInstall3D);
            Install.SelectPayload(d,dev.Id,fresh);
            await Task.Run(()=>Install.Verify(d));
            install.Text="Installing…";
            int exit=await Task.Run(()=>{
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,(request?(fresh?"--install-render-8 ":"--install-8 "):"--install ")+d.Id){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                    p.WaitForExit();return p.ExitCode;
                }
            });
            installing=false;RefreshDevice();
            if(exit==0 || exit==3 || exit==Install.InstalledRequest){
                startupTicks=0;setupPrompted=true;
                if(File.Exists(SetupFile))File.Delete(SetupFile);
                if(exit==Install.InstalledRequest){
                    result.Text=dev.InstallNeedsRestart?"Stage 8 saved with the driver. Restart Windows once, wait two minutes and reopen Liverpool.":
                        dev.Stage=="8" && dev.InstallReceipt?dev.StartupAdvice(live.Caps,live.Power):"Install request changed. Save a report before restarting.";
                    notice.Text="Open GPU setup to check progress. Do not press Stage 8 again.";
                    return;
                }
                if(guided){
                    result.Text="Windows accepted the driver at Stage 0. Reopen Liverpool after restart for the Stage 8 prompt.";
                    notice.Text="Stage 8 is pending. Let the desktop stabilize and check GPU setup before continuing.";
                    Directory.CreateDirectory(Path.GetDirectoryName(SetupFile));
                    using(var writer=new StreamWriter(new FileStream(SetupFile,FileMode.CreateNew,FileAccess.Write,FileShare.None)))
                        writer.Write(d.SetupStamp(DateTime.UtcNow));
                    return;
                }
            }
            if(exit==3)result.Text="Windows accepted the driver. Restart, then use Refresh to check the device.";
            else if(exit==0)result.Text=dev.Current?"Installed and detected. Save a report for the driver version and recovery INF.":"Windows accepted the package. Driver binding is unconfirmed. Restart and check Device Manager.";
            else if(exit==2)result.Text="Installation cancelled.";
            else if(request && dev.LatestRender && dev.Instance==d.Instance)
                result.Text="Windows selected the driver but setup could not verify Stage 8. Open GPU setup and save a report before restarting.";
            else result.Text="Installation failed. Check the Windows setupapi.dev.log file.";
        }catch(Exception e){Error(e);}finally{
            installing=false;LaunchState();install.Text=InstallLabel();install.Enabled=dev.Reason=="";
        }
    }
    void Report(){
        using(var dialog=new SaveFileDialog{Title="Save graphics report",Filter="Diagnostics ZIP (*.zip)|*.zip|Text report (*.txt)|*.txt",FileName="Liverpool-report.zip"}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            var report=new StringBuilder();
            report.AppendLine((Device.ProOnly?"Liverpool v0.9.0-pro.1 PS4 Pro only    ":"Liverpool v0.9.0-test.1 graphics    ")+DateTime.UtcNow.ToString("u"));
            report.AppendLine(dev.Name);report.AppendLine(dev.Summary());
            report.AppendLine("Display service   "+dev.Service);
            report.AppendLine("Device status    "+dev.PnpStatus);
            report.AppendLine("Stage 8 requested during setup    "+(dev.Stage=="8" && dev.InstallReceipt));
            report.AppendLine("Firmware table   "+dev.Marker+"    Test mode   "+dev.TestMode);
            report.AppendLine(dev.StoreStatus);
            if(dev.Wddm)report.AppendLine("Last engine step   "+(dev.EngineReport==""?"unavailable":dev.EngineReport));
            report.AppendLine(dev.StartReport==""?"Driver startup record unavailable":dev.StartReport);
            if(dev.Id=="9924" && !dev.Pro3D)report.AppendLine("Gladius copy test pending    "+dev.PendingCopy+Environment.NewLine+"Last SDMA record    "+(dev.CopyReport==""?"unavailable":dev.CopyReport));
            if(dev.Id=="9924" && !dev.Pro3D)report.AppendLine(dev.ProReport==""?"Gladius probe unavailable":dev.ProReport);
            report.AppendLine("Published INF   "+dev.Inf);
            report.AppendLine(dev.BootStatus(live.Caps,live.Power));
            if(dev.Wddm){
                report.AppendLine(dev.StageState);report.AppendLine(dev.Components);
                report.AppendLine("Matched Stage 0 recovery request    "+dev.RecoveryRequested);
                if(dev.RecoveryReport!="")report.AppendLine(dev.RecoveryReport);
                report.AppendLine("From this boot    startup="+dev.CurrentStart+"    engine="+dev.CurrentEngine);
                report.AppendLine("Stage advice    "+dev.StartupAdvice(live.Caps,live.Power));
            }
            report.AppendLine("Vulkan system loaders    "+LoaderState());
            if(inventory!="")report.AppendLine("Adapter inventory    "+inventory);
            report.AppendLine(result.Text);
            if(lastDraw!="")report.AppendLine("Last draw test this session    "+lastDraw);
            if(dev.Wddm)report.AppendLine("GPU 3D   "+values[0].Text+"    APU   "+values[1].Text);
            report.AppendLine("CPU   "+values[2].Text);
            clocks.Read();report.AppendLine(CpuReport());report.AppendLine(PowerReport());
            report.AppendLine(CoolingStatus());
            if(active!=null)report.AppendLine(GameGpuSummary());
            report.AppendLine(HealthText());
            report.AppendLine(modeInfo);
            report.AppendLine(DriverReport());
            for(int i=0;i<apiNames.Length;i++)if(outcomes[i]!=null)report.AppendLine(apiNames[i]+" x64 test    "+outcomes[i]);
            for(int i=0;i<wowOutcomes.Length;i++)if(wowOutcomes[i]!=null)report.AppendLine(apiNames[i]+" x86 test    "+wowOutcomes[i]);
            if(lastGame!="")report.AppendLine("Last game launch    "+lastGame);
            if(Selected!=null){
                string name=Path.GetFileName(Selected.Exe);
                report.AppendLine("Selected game    "+name+"    "+GameType(Selected.Exe));
                report.AppendLine(GameCheck.Scan(Selected.Exe));
                report.AppendLine(RenderOptions.Describe(Selected.BuildInfo(profiles[global.SelectedIndex],ApiSettings)));
                report.AppendLine("Game folder graphics files    "+LocalGraphics(Selected.Exe));
                report.AppendLine("Local CPU OpenGL receipt    "+(HasSoftwareReceipt(Selected.Exe)?"present":"none"));
                report.AppendLine(RecentGameFault(name));
            }
            ExportReport(dialog.FileName,report.ToString());
        }
    }
    void Poll(){
        int temp,load;Gpu.SampleGame(monitor,active==null?0:active.Id,out gameGpu,out temp,out load);
        int cpu=-1;long i,k,u;
        if(Gpu.GetSystemTimes(out i,out k,out u)){
            long delta=k+u-total;
            if(total!=0 && delta>0)cpu=(int)Math.Max(0,Math.Min(100,100.0*(delta-i+idle)/delta));
            total=k+u;idle=i;
        }
        if(page==9 || powerSession!=null)clocks.Read();
        DesktopSample();
        SampleMetrics(load,temp,cpu);
    }
    void LoadGame(){
        loading=true;
        for(int i=0;i<6;i++){inputs[i].Enabled=Selected!=null;inputs[i].SelectedIndex=Selected==null?0:Selected.Options[i];}
        LoadDetails();loading=false;LaunchState();
        notice.Text=Selected==null?"Add a game executable to create a profile. The charts show the last 60 seconds.":"Use Launch game for these settings. The overlay shows FPS and frame times on supported D3D11 games.";
    }
    void Save(){
        if(Selected==null)return;
        for(int i=0;i<6;i++) Selected.Options[i]=inputs[i].SelectedIndex;
        SaveDetails();Game.Save(db,entries);
    }
    void Preset(int[] options){if(Selected==null){AddGame();if(Selected==null)return;}Selected.Options=options;Selected.Render=new int[RenderOptions.Count];LoadGame();Save();}
    void AddGame(){
        using(var dlg=new OpenFileDialog{Filter="Game executable (*.exe)|*.exe",Title="Select the game executable",RestoreDirectory=true}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            var g=entries.Find(o=>String.Equals(o.Exe,dlg.FileName,StringComparison.OrdinalIgnoreCase));
            if(g==null){g=new Game{Exe=dlg.FileName};g.Validate();entries.Add(g);games.Items.Add(g);}
            games.SelectedItem=g;Save();
        }
    }
    void RemoveGame(){
        if(Selected!=null && HasSoftwareReceipt(Selected.Exe)){
            notice.Text="Use Check game > Undo CPU OpenGL before removing this profile.";return;
        }
        if(Selected==null || MessageBox.Show(this,"Remove this profile? Your game files will stay in place.","Game profiles",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        var g=Selected;entries.Remove(g);games.Items.Remove(g);if(games.Items.Count>0)games.SelectedIndex=0;LoadGame();Game.Save(db,entries);
    }
    void Launch(){
        StartGame(Selected);
    }
    async void Stage(int n){
        if(active!=null || installing || drawing || probing){notice.Text="Finish the game, installation or test first.";return;}
        try{
            var now=Device.Scan();
            if(!Install.StageTarget(now,n==8) || now.Instance!=dev.Instance || now.Version!=dev.Version){RefreshDevice();return;}
            setupPrompted=true;
            installing=true;arm.Enabled=reset.Enabled=test.Enabled=install.Enabled=false;LaunchState();
            int exit=await Task.Run(()=>{
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,n==8?"--stage-8":"--stage-0"){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                    p.WaitForExit();return p.ExitCode;
                }
            });
            if(IsDisposed || Disposing)return;
            installing=false;RefreshDevice();
            if(exit==2)notice.Text="Stage change canceled.";
            else if(exit!=0 || dev.Stage!=n.ToString())notice.Text="Stage change unconfirmed. Save a report before restarting.";
            else notice.Text=dev.StartupAdvice(live.Caps,live.Power);
        }catch(Exception e){if(!IsDisposed)Error(e);}
        finally{if(installing && !IsDisposed && !Disposing){installing=false;DisplayDevice(dev);}}
    }
    async void Draw(){
        if(drawing || probing || installing || active!=null || !dev.CanRender)return;
        var source=dev;drawing=true;LaunchState();
        test.Enabled=false;result.Text="Testing shader output…";
        try{
            string msg=await Task.Run(()=>GlProbe.RunChild("draw"));
            if(IsDisposed || Disposing)return;
            RememberDraw(source,msg);
            if(lastDraw!=""){result.Text=msg;result.ForeColor=msg.StartsWith("Passed")?mint:Color.Salmon;}
        }catch(Exception e){if(!IsDisposed)Error(e);}finally{drawing=false;if(!IsDisposed){LaunchState();test.Enabled=dev.CanRender;}}
    }
    protected override void Dispose(bool disposing){
        if(disposing){tips.Dispose();StopTools();ReleasePresent();frameTimer.Dispose();timer.Dispose();if(monitor!=IntPtr.Zero){Gpu.CloseMonitor(monitor);monitor=IntPtr.Zero;}}
        base.Dispose(disposing);
    }
}
static class App {
    [STAThread] public static int Main(string[] args){
        if(args.Length==1 && args[0]=="--cpu-check-child"){System.Threading.Thread.Sleep(1500);return 0;}
        if(args.Length==1 && args[0].StartsWith("--probe-",StringComparison.Ordinal)){
            try{return GlProbe.Dispatch(args[0]);}catch(Exception ex){Console.WriteLine(ex.GetType().Name);return 7;}
        }
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            if(args.Length==2 && args[0]=="--self-test")return Checks.Run(args[1]);
            if(args.Length==1 && (args[0]=="--desktop-gpu" || args[0]=="--desktop-cpu"))return Dashboard.DesktopElevated(args[0]=="--desktop-gpu");
            if(args.Length==1 && (args[0]=="--copy-once" || args[0]=="--cancel-copy"))return Install.CopyTest(args[0]=="--copy-once");
            if(args.Length==1 && (args[0]=="--stage-8" || args[0]=="--stage-0"))return Install.Stage(args[0]=="--stage-8");
            if(args.Length==2 && (args[0]=="--install" || args[0]=="--install-render-8" || args[0]=="--install-8"))
                return Install.Elevated(args[1],args[0]=="--install-render-8",args[0]!="--install");
            bool first;
            using(var mutex=new System.Threading.Mutex(false,@"Local\Liverpool.Graphics.Panel",out first)){
                if(!first){MessageBox.Show("Liverpool is already running. Open it from the system tray.");return 0;}
                Application.Run(new Dashboard());return 0;
            }
        }catch(Exception e){if(args.Length==2 && args[0]=="--self-test"){File.WriteAllText(args[1]+".error",e.ToString());return 1;}MessageBox.Show(e.Message,"Liverpool");return 1;}
    }
}
