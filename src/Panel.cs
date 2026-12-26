using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

class Chart : Control {
    readonly List<int> history=new List<int>();
    public Color Ink;
    public Chart(){DoubleBuffered=true;}
    public void Push(int n){history.Add(n);if(history.Count>60)history.RemoveAt(0);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Ink,2))using(var grid=new Pen(Color.FromArgb(36,Ink))){
            for(int y=3;y<Height;y+=12)g.DrawLine(grid,0,y,Width,y);
            PointF? last=null;
            for(int i=0;i<history.Count;i++){
                int v=history[i]; if(v<0){last=null;continue;}
                var p=new PointF((60-history.Count+i)*(Width-2)/59f,(Height-4)*(100-Math.Min(100,v))/100f+2);
                if(last.HasValue)g.DrawLine(pen,last.Value,p);last=p;
            }
        }
    }
}
class Dashboard:Form {
    static Color bg=Color.FromArgb(15,18,25),panel=Color.FromArgb(26,31,42), muted=Color.FromArgb(174,186,208),
        hot=Color.FromArgb(216,48,73),mint=Color.FromArgb(84,226,193),white=Color.FromArgb(245,247,254),control=Color.FromArgb(47,56,74);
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
        bt.FlatAppearance.BorderSize=0;bt.Click+=delegate{try{act();}catch(Exception ex){Error(ex);}}; p.Controls.Add(bt);return bt;
    }
    void Error(Exception e){MessageBox.Show(this,e.Message,"Liverpool",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    void AddSelector(Control p,ComboBox m,int x,int y,int width){
        m.SetBounds(x,y,width,30);m.DropDownStyle=ComboBoxStyle.DropDownList;m.FlatStyle=FlatStyle.Flat;m.BackColor=control;m.ForeColor=white;m.Font=new Font("Segoe UI",10);m.DrawMode=DrawMode.OwnerDrawFixed;m.ItemHeight=21;
        m.DrawItem+=delegate(object sender,DrawItemEventArgs e){
            if(e.Bounds.Width<=0)return;
            bool focus=(e.State&DrawItemState.Selected)!=0;
            var fill=focus?Color.FromArgb(63,78,105):control;
            using(var brush=new SolidBrush(fill))e.Graphics.FillRectangle(brush,e.Bounds);
            string label=e.Index<0?"Select a game executable…":m.Items[e.Index].ToString();
            TextRenderer.DrawText(e.Graphics,label,m.Font,e.Bounds,m.Enabled?white:muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        };p.Controls.Add(m);
    }
    public Dashboard(bool preview=false){
        Text=Device.ProOnly?"Liverpool   /   PS4 Pro only":"Liverpool   /   PS4 Graphics";BackColor=bg;ForeColor=white;ClientSize=new Size(920,672);
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.None;Font=new Font("Segoe UI",9);
        entries=preview?new List<Game>():Game.Load(db);
        Caption(this,"//",24,8,44,48,21,hot,true);Caption(this,"Liverpool",68,8,175,48,21,white,true);
        Caption(this,Device.ProOnly?"PS4 PRO ONLY    /    CUH-7xxx":"PS4    /    GRAPHICS CONTROL",248,17,296,34,9,muted,true);
        ActionButton(this,"Save report",653,16,124,Report);ActionButton(this,"Refresh",788,16,108,RefreshDevice);
        var driver=Box(24,68,872,122);
        headline=Caption(driver,"Reading display devices…",18,10,487,28,13,white,true);
        status=Caption(driver,"",18,40,489,24,9,muted);
        result=Caption(driver,"Run the draw test to check the active Direct3D 11 path.",18,76,836,33,9,mint);
        install=ActionButton(driver,"Install driver",18,78,135,delegate{InstallDriver();},true);result.SetBounds(164,74,690,43);
        test=ActionButton(driver,"Draw test",509,18,106,delegate{Draw();},true);
        arm=ActionButton(driver,"Stage 8",625,18,106,delegate{Stage(8);});reset=ActionButton(driver,"Stage 0",741,18,112,delegate{Stage(0);});
        copyTest=ActionButton(driver,"Test 2D once",685,18,168,delegate{QueueCopy();},true);
        string[] titles={"GPU   /   3D ENGINE","APU   /   TEMPERATURE","SYSTEM   /   CPU"}; Color[] accents={mint,Color.FromArgb(255,121,136),Color.FromArgb(134,173,255)};
        for(int i=0;i<3;i++){
            var p=Box(24+294*i,202,i==2?284:282,116);
            metricTitles[i]=Caption(p,titles[i],16,8,255,21,9,muted,true);values[i]=Caption(p,"—",16,29,230,40,20,accents[i],true);
            charts[i]=new Chart{Ink=accents[i],Bounds=new Rectangle(16,70,250,36)};p.Controls.Add(charts[i]);
        }
        diagnostics=Box(24,330,872,295);
        Caption(diagnostics,"Gladius display",18,10,450,31,14,white,true);
        Caption(diagnostics,"PS4 PRO    /    1080p DESKTOP",558,12,302,28,9,muted,true);
        Caption(diagnostics,"FIRMWARE HANDOFF",18,50,300,23,9,mint,true);
        handoff=Caption(diagnostics,"",18,74,836,76,10,white);
        Caption(diagnostics,"DRIVER STARTUP",18,154,300,23,9,mint,true);
        startup=Caption(diagnostics,"",18,178,836,95,10,white);
        library=Box(24,330,872,295);
        Caption(library,"Game profiles",18,10,320,31,14,white,true);
        Caption(library,"Saved automatically   /   Applied at launch",525,14,335,27,9,muted);
        AddSelector(library,games,18,52,602);games.DropDownWidth=810;
        games.SelectedIndexChanged+=delegate{LoadGame();};
        ActionButton(library,"Add game",635,48,107,AddGame);ActionButton(library,"Remove",751,48,102,RemoveGame);
        for(int i=0;i<inputs.Length;i++){
            int x=18+283*(i%3), y=89+62*(i/3);Caption(library,Game.Titles[i],x,y,256,20,9,muted,true);
            var m=inputs[i]=new ComboBox();AddSelector(library,m,x,y+22,268);m.Items.AddRange(Game.Labels[i]);
            m.SelectedIndexChanged+=delegate{if(!loading && Selected!=null)try{Save();}catch(Exception e){Error(e);}};
        }
        ActionButton(library,"Defaults",18,235,103,delegate{Preset(new int[6]);});
        ActionButton(library,"Steady 30",130,235,108,delegate{Preset(new[]{2,2,2,2,2,1});});
        ActionButton(library,"Target 60",247,235,108,delegate{Preset(new[]{6,1,1,2,2,1});});
        run=ActionButton(library,"Launch game",676,235,176,Launch,true);
        notice=Caption(this,"",24,631,872,28,9,muted);
        foreach(var g in entries)games.Items.Add(g);
        if(entries.Count>0) games.SelectedIndex=0;else LoadGame();
        RefreshDevice();timer.Tick+=delegate{Poll();};timer.Start();
    }
    void RefreshDevice(){
        if(monitor!=IntPtr.Zero){Gpu.CloseMonitor(monitor);monitor=IntPtr.Zero;}
        DisplayDevice(Device.Scan());
    }
    internal void DisplayDevice(Device detected){
        if(dev==null || dev.Instance!=detected.Instance || dev.Version!=detected.Version || dev.Service!=detected.Service)
            lastDraw="";
        dev=detected;headline.Text=dev.Name;status.Text=dev.Summary();
        test.Visible=arm.Visible=reset.Visible=dev.Wddm;
        run.Visible=!dev.Found || dev.Wddm;
        bool pro=dev.Id=="9924" && !dev.Pro3D;
        copyTest.Visible=pro && (dev.Current || dev.CancelOldCopy);copyTest.Enabled=!installing && (dev.CanCopy || dev.PendingCopy);
        copyTest.Text=dev.PendingCopy?"Cancel 2D test":"Test 2D once";
        library.Visible=!pro;diagnostics.Visible=pro;
        metricTitles[0].Text=pro?"STARTUP   /   PRESENTS":"GPU   /   3D ENGINE";
        metricTitles[1].Text=pro?"STARTUP   /   DATA COPIED":"APU   /   TEMPERATURE";
        charts[0].Visible=charts[1].Visible=!pro;
        handoff.Text=dev.ProReport!=""?dev.ProReport:dev.StoreStatus+Environment.NewLine+"The Gladius driver records the display handoff when it starts.";
        startup.Text=dev.StartReport!=""?dev.StartReport:"No startup record available. After installing the driver, restart and let the desktop run for two minutes, then select Refresh.";
        install.Enabled=!installing && dev.Reason=="";
        install.Text=dev.Offer3D?"Install 3D test":dev.Upgrade && !installing?"Update driver":dev.Bound?"Installed":installing?"Installing…":"Install driver";
        if(dev.CanRender)monitor=Gpu.OpenMonitor(0);
        arm.Enabled=dev.CanArm;reset.Enabled=dev.CanRender;test.Enabled=!drawing && dev.CanRender && monitor!=IntPtr.Zero;
        run.Enabled=test.Enabled && Selected!=null;
        if(pro)notice.Text=dev.CopyReport!=""?"Last SDMA record    /    "+dev.CopyReport:"Startup counters cover initial desktop activity. Select Refresh to read the latest record.";
        else if(dev.Wddm)notice.Text=dev.EngineReport!="" && (dev.EngineProblem || dev.Queued || dev.FullStart)?dev.EngineReport:dev.LastStart==""?"No startup record available. Use Draw test to verify 3D rendering.":dev.LastStart+"    /    Save report for details";
        result.ForeColor=mint;result.Text=dev.Reason!=""?dev.Reason:dev.Offer3D?"Optional Pro x64 3D test. Back up Windows before replacing this display driver.":dev.StoreStatus+ (dev.Wddm?". Starts at Stage 0." : ". Install display first, then restart to check Pro 3D eligibility.");
        Poll();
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
        if(installing)return;
        installing=true;install.Enabled=false;install.Text="Checking…";
        try{
            var d=Device.Scan();Install.RequireMatch(d,dev.Id);
            await Task.Run(()=>Install.Verify(d));
            install.Text="Installing…";
            int exit=await Task.Run(()=>{
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--install "+d.Id){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                    p.WaitForExit();return p.ExitCode;
                }
            });
            installing=false;RefreshDevice();
            if(exit==3)result.Text="Windows accepted the driver. Restart, then use Refresh to check the device.";
            else if(exit==0)result.Text=dev.Current?"Installed and detected. Save a report for the driver version and recovery INF.":"Windows accepted the package. Driver binding is unconfirmed. Restart and check Device Manager.";
            else if(exit==2)result.Text="Installation cancelled.";
            else result.Text="Installation failed. Check the Windows setupapi.dev.log file.";
        }catch(Exception e){Error(e);}finally{
            installing=false;install.Text=dev.Offer3D?"Install 3D test":dev.Upgrade && !installing?"Update driver":dev.Bound?"Installed":"Install driver";install.Enabled=dev.Reason=="";
        }
    }
    void Report(){
        using(var dialog=new SaveFileDialog{Title="Save graphics report",Filter="Text files (*.txt)|*.txt",FileName="Liverpool-report.txt"}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            var report=new StringBuilder();
            report.AppendLine((Device.ProOnly?"Liverpool v0.5.0-pro.1 PS4 Pro only    ":"Liverpool v0.5.0-test.1 graphics    ")+DateTime.UtcNow.ToString("u"));
            report.AppendLine(dev.Name);report.AppendLine(dev.Summary());
            report.AppendLine("Display service   "+dev.Service);
            report.AppendLine("Firmware table   "+dev.Marker+"    Test mode   "+dev.TestMode);
            report.AppendLine(dev.StoreStatus);
            if(dev.Wddm)report.AppendLine("Last engine step   "+(dev.EngineReport==""?"unavailable":dev.EngineReport));
            report.AppendLine(dev.StartReport==""?"Driver startup record unavailable":dev.StartReport);
            if(dev.Id=="9924" && !dev.Pro3D)report.AppendLine("Gladius copy test pending    "+dev.PendingCopy+Environment.NewLine+"Last SDMA record    "+(dev.CopyReport==""?"unavailable":dev.CopyReport));
            if(dev.Id=="9924" && !dev.Pro3D)report.AppendLine(dev.ProReport==""?"Gladius probe unavailable":dev.ProReport);
            report.AppendLine("Published INF   "+dev.Inf);
            if(dev.Wddm)report.AppendLine("DXGI 1002:"+dev.Id+"   "+(monitor!=IntPtr.Zero?"available":"unavailable"));
            report.AppendLine(result.Text);
            if(lastDraw!="")report.AppendLine("Last draw test this session    "+lastDraw);
            if(dev.Wddm)report.AppendLine("GPU 3D   "+values[0].Text+"    APU   "+values[1].Text);
            report.AppendLine("CPU   "+values[2].Text);
            using(var search=new System.Management.ManagementObjectSearcher("SELECT Name,DeviceID,DriverVersion FROM Win32_VideoController"))
            using(var rows=search.Get())foreach(System.Management.ManagementObject row in rows)report.AppendLine("Display   "+row["Name"]+"    "+row["DriverVersion"]);
            using(var search=new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE Present=True AND PNPClass='Display'"))
            using(var rows=search.Get())foreach(System.Management.ManagementObject row in rows){
                string id=Convert.ToString(row["DeviceID"]);var parts=id.Split((char)92);
                if(parts.Length>1 && parts[0]=="PCI")report.AppendLine("PCI   "+parts[1]);
            }
            try{if(dev.Found && !dev.Excluded)report.AppendLine("Package SYS SHA256   "+Gpu.Digest(Path.Combine(dev.PackageDirectory(),dev.Target+".sys")));}
            catch(IOException){report.AppendLine("Package unavailable");}
            File.WriteAllText(dialog.FileName,report.ToString());notice.Text="Report saved. It excludes game paths and device instance serials.";
        }
    }
    void Poll(){
        int temp,load;Gpu.Sample(monitor,out temp,out load);
        int cpu=-1;long i,k,u;
        if(Gpu.GetSystemTimes(out i,out k,out u)){
            long delta=k+u-total;
            if(total!=0 && delta>0)cpu=(int)Math.Max(0,Math.Min(100,100.0*(delta-i+idle)/delta));
            total=k+u;idle=i;
        }
        int[] samples={load,temp<0?-1:temp/10,cpu};
        for(int n=0;n<3;n++){
            if(dev.Id=="9924" && !dev.Pro3D && n<2){
                string value=n==0?dev.StartFrames:dev.StartVolume;
                values[n].Text=value==""?"\u2014":value;
                continue;
            }
            values[n].Text=samples[n]<0?"—":n==1?(temp/10.0).ToString("0.0")+" °C":samples[n]+" %";
            charts[n].Push(samples[n]);
        }
    }
    void LoadGame(){
        loading=true;
        for(int i=0;i<6;i++){inputs[i].Enabled=Selected!=null;inputs[i].SelectedIndex=Selected==null?0:Selected.Options[i];}
        loading=false;run.Enabled=test.Enabled && Selected!=null;
        notice.Text=Selected==null?"Add a game executable to create a profile. The charts show the last 60 seconds.":"Use Launch game for these settings. The overlay shows FPS and frame times on supported D3D11 games.";
    }
    void Save(){
        if(Selected==null)return;
        for(int i=0;i<6;i++) Selected.Options[i]=inputs[i].SelectedIndex;
        Game.Save(db,entries);
    }
    void Preset(int[] options){if(Selected==null){AddGame();if(Selected==null)return;}Selected.Options=options;LoadGame();Save();}
    void AddGame(){
        using(var dlg=new OpenFileDialog{Filter="Game executable (*.exe)|*.exe",Title="Select the game executable",RestoreDirectory=true}){
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            var g=entries.Find(o=>String.Equals(o.Exe,dlg.FileName,StringComparison.OrdinalIgnoreCase));
            if(g==null){g=new Game{Exe=dlg.FileName};g.Validate();entries.Add(g);games.Items.Add(g);}
            games.SelectedItem=g;Save();
        }
    }
    void RemoveGame(){
        if(Selected==null || MessageBox.Show(this,"Remove this profile? Your game files will stay in place.","Game profiles",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        var g=Selected;entries.Remove(g);games.Items.Remove(g);if(games.Items.Count>0)games.SelectedIndex=0;LoadGame();Game.Save(db,entries);
    }
    void Launch(){
        if(Selected==null || !Device.Scan().CanRender)return;
        Save();var info=Selected.LaunchInfo();
        if(MessageBox.Show(this,"Start this executable with the selected settings?\n\n"+info.FileName,"Launch game",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        using(var p=Process.Start(info))notice.Text="Launched "+Path.GetFileName(info.FileName)+" with the selected profile.";
    }
    void Stage(int n){
        var now=Device.Scan();if(!now.CanRender || now.Id!=dev.Id || (n==8 && !now.CanArm))throw new InvalidOperationException("Check the PS4 device, driver and firmware.");
        var cmd=Gpu.StageScript();
        string question=n==8?"Request full acceleration? This experimental mode can hang or lose video. Save work first. Allow the desktop to run for 60 seconds on each boot. Restart twice, then run the draw test.":"Return to display only? Restart once after the command finishes.";
        if(MessageBox.Show(this,question,"Change requested stage",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        using(var p=Process.Start(new ProcessStartInfo(cmd,n.ToString()){WorkingDirectory=Path.GetDirectoryName(cmd),UseShellExecute=true,Verb="runas"})){}
        result.Text="Check the stage command window for errors before restarting. Nothing restarts automatically.";
    }
    async void Draw(){
        if(drawing || !dev.CanRender)return;
        var source=dev;drawing=true;
        test.Enabled=false;result.Text="Testing shader output…";
        try{
            var msg=new StringBuilder(512);
            int ok=await Task.Run(()=>Gpu.DrawTest(0,msg));
            RememberDraw(source,msg.ToString());
            if(lastDraw!=""){result.Text=msg.ToString();result.ForeColor=ok==1?mint:Color.Salmon;}
        }catch(Exception e){Error(e);}finally{drawing=false;test.Enabled= dev.CanRender && monitor!=IntPtr.Zero;}
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();if(monitor!=IntPtr.Zero){Gpu.CloseMonitor(monitor);monitor=IntPtr.Zero;}}
        base.Dispose(disposing);
    }
}
static class App {
    [STAThread] public static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            if(args.Length==2 && args[0]=="--self-test")return Checks.Run(args[1]);
            if(args.Length==1 && (args[0]=="--copy-once" || args[0]=="--cancel-copy"))return Install.CopyTest(args[0]=="--copy-once");
            if(args.Length==2 && args[0]=="--install")return Install.Elevated(args[1]);
            Application.Run(new Dashboard());return 0;
        }catch(Exception e){if(args.Length==2 && args[0]=="--self-test"){File.WriteAllText(args[1]+".error",e.ToString());return 1;}MessageBox.Show(e.Message,"Liverpool");return 1;}
    }
}
