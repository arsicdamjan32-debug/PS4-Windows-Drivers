using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

partial class Dashboard {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle,int id);
    [StructLayout(LayoutKind.Sequential)] internal struct Mode { public uint Width,Height,Bpp,Legacy,N,D,Source; }
    [DllImport("LiverpoolGpu.dll")] static extern int PrimaryMode(out Mode mode);
    [DllImport("LiverpoolGpu.dll")] static extern int CompositionCounters(out ulong frames,out ulong dropped);
    internal static string RateLabel(Mode m){
        if(m.D==0 || m.N<=m.D || m.N>1000UL*m.D)return "Refresh unspecified";
        return ((double)m.N/m.D).ToString("0.###",inv)+" Hz";
    }
    string modeInfo="",desktopRate="";
    long lastTime;ulong lastShown,lastDropped;
    string DisplayMode(){
        Mode m;lastTime=0;desktopRate=modeInfo="";
        if(PrimaryMode(out m)==0)return "Primary display mode unavailable";
        string method=m.Source==3?"target signal":m.Source==2?"active path":m.Source==1?"DEVMODE":"unspecified";
        modeInfo="Windows mode source    "+method+"    /    "+m.N+"/"+m.D+"    /    DEVMODE "+m.Legacy+(m.Legacy<=1?" (default)":"");
        return "Primary     /     "+m.Width+" \u00d7 "+m.Height+"     /     "+RateLabel(m)+"     /     "+m.Bpp+" bits per pixel";
    }
    void DesktopSample(){
        ulong shown,drops;long now=Stopwatch.GetTimestamp();
        desktopRate="DWM counters unavailable";
        if(CompositionCounters(out shown,out drops)==0){lastTime=0;return;}
        double dt=(now-lastTime)/(double)Stopwatch.Frequency;
        if(lastTime!=0 && dt>=0.25 && dt<4 && shown>=lastShown && drops>=lastDropped && shown>0)
            desktopRate=String.Format(inv,"DWM displayed {0:0.0}/s    /    {1} dropped in {2:0.0}s    /    varies with activity",(shown-lastShown)/dt,drops-lastDropped,dt);
        lastShown=shown;lastDropped=drops;lastTime=now;
    }
    NotifyIcon tray;PerformanceHud hud;bool toolsStarted;Icon applicationIcon;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string className,string title);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr owner);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    static bool ShellHasTray {get{return FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero;}}
    internal bool TrayReady {get{return tray!=null && tray.Visible && ShellHasTray;}}
    void StartTray(){
        try{applicationIcon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);}
        catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
        if(applicationIcon!=null)Icon=applicationIcon;
        toolsStarted=true;
        if(!RegisterHotKey(Handle,1,0x4006,0x4f))notice.Text="Ctrl+Shift+O unavailable. Use Performance to open the HUD.";
        if(!RegisterHotKey(Handle,2,0x4006,0x4c))notice.Text="Ctrl+Shift+L unavailable. Use Performance to record CSV.";
        if(!RegisterHotKey(Handle,3,0x4006,0x4d))notice.Text="Ctrl+Shift+M unavailable. Use Performance to edit the HUD.";
        var menu=new ContextMenuStrip();
        menu.Items.Add("Open Liverpool",null,delegate{ShowPanel();});
        menu.Items.Add("GPU setup",null,delegate{ShowPanel(true);});
        menu.Items.Add(new ToolStripSeparator());
        var select=new ToolStripMenuItem("Global profile");menu.Items.Add(select);
        for(int i=0;i<PresetNames.Length;i++){int j=i;select.DropDownItems.Add(PresetNames[i],null,delegate{global.SelectedIndex=j;});}
        menu.Items.Add("Toggle HUD",null,delegate{ToggleHud();});
        menu.Items.Add("HUD settings",null,delegate{EditHud();});
        menu.Items.Add("CPU test",null,delegate{ShowPanel();if(IsWindowEnabled(Handle)){SelectPage(9);ChooseCpuTab(2);}});
        menu.Items.Add("Restore CPU session",null,delegate{ShowPanel();if(IsWindowEnabled(Handle))OpenCpuRestore();});
        menu.Items.Add("Reset launch settings",null,delegate{ShowPanel();if(IsWindowEnabled(Handle))SafeReset();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit",null,delegate{Close();});
        tray=new NotifyIcon{Text="Liverpool • PS4 Graphics",Icon=Icon,ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)ShowPanel();};
    }
    void HidePanel(){
        // Minimal Windows images can run without the Explorer shell.
        if(!TrayReady){Close();return;}
        Hide();
    }
    internal void ShowPanel(bool setup=false){
        if(IsDisposed || Disposing)return;
        // A setup or permission dialog must remain the only active prompt.
        if(!IsWindowEnabled(Handle)){SetForegroundWindow(GetLastActivePopup(Handle));return;}
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
        if(setup)try{SelectPage(0);ShowSetup();}catch(Exception e){Error(e);}
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312){try{if(m.WParam.ToInt32()==1)ToggleHud();else if(m.WParam.ToInt32()==2)ToggleLogging();else if(m.WParam.ToInt32()==3)EditHud();else if(m.WParam.ToInt32()==4)MarkCpuCapture();}catch(Exception e){Error(e);}return;}
        base.WndProc(ref m);
    }
    void StopTools(){
        if(!toolsStarted)return;toolsStarted=false;
        FinishCpuCapture("Panel closed");
        if(IsHandleCreated){UnregisterHotKey(Handle,1);UnregisterHotKey(Handle,2);UnregisterHotKey(Handle,3);}
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}
        if(applicationIcon!=null)applicationIcon.Dispose();
        if(hud!=null && !hud.IsDisposed){hud.SaveOptions();hud.Dispose();}if(cover.Image!=null)cover.Image.Dispose();
        PowerCleanup(false);
        StopTrace();StopLog();
        try{FinishGame();}catch(IOException){}
        CheckLogging(1500); // Bound shutdown even with a stalled disk.
    }
    string HealthText(){
        if(dev==null)return "";
        return dev.Name+"     /     "+dev.Summary()+"\n"+modeLabel.Text+"\n"+desktopRate+"\n"+compositor.Summary+"\n"+LiveText()+"\n"+
            dev.BootStatus(live.Caps,live.Power)+"\n"+
            "Test signing   "+(dev.Found?(dev.TestMode?"On":"Off"):"Unknown")+"      /      INF   "+(dev.Inf==""?"Unavailable":dev.Inf)+"      /      "+dev.StoreStatus+"\n"+
            "POST surface   "+(live.Caps==0?"Unconfirmed":live.Width+" × "+live.Height+"    Pitch "+live.Pitch+" bytes    "+((live.Caps&8)!=0?"Write combined":"WC unconfirmed"))+"     /     DMA alignment unverified\n"+
            "\n"+handoff.Text+"\n"+startup.Text+"\n"+dev.EngineReport;
    }
    struct SampleRecord {internal long Utc;internal int Load,Temp,Cpu,Ram;}
    readonly SampleRecord[] history=new SampleRecord[60];int cursor,records;
    void RememberSample(int load,int temp,int cpu){history[cursor]=new SampleRecord{Utc=DateTime.UtcNow.Ticks,Load=load,Temp=temp,Cpu=cpu,Ram=ram};cursor=(cursor+1)%60;records=Math.Min(60,records+1);}
    static void Put(ZipArchive zip,string name,string text){using(var file=new StreamWriter(zip.CreateEntry(name).Open()))file.Write(text);}
    // Read only Event 1000 fields. ProcessId here is the faulting application,
    // not System/Execution/@ProcessID (the event publisher). Never export XML,
    // paths, command lines, report IDs or user names from the Application log.
    static bool FaultHex(string value,int digits,out ulong result){
        result=0;
        if(String.IsNullOrEmpty(value))return false;
        if(value.StartsWith("0x",StringComparison.OrdinalIgnoreCase))value=value.Substring(2);
        return value.Length<=digits && ulong.TryParse(value,NumberStyles.AllowHexSpecifier,inv,out result);
    }
    static bool FaultTime(XmlElement system,string ns,string processTime,DateTime startUtc){
        var stamp=system["TimeCreated",ns];
        if(stamp==null)return false;
        DateTime created;
        if(!DateTime.TryParseExact(stamp.GetAttribute("SystemTime"),"yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",inv,
             DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out created) || created<startUtc)return false;
        // Where available, also reject a previous instance with a reused PID.
        // Event 1000 stores ProcessCreationTime as a hexadecimal FILETIME.
        if(String.IsNullOrEmpty(processTime))return true;
        ulong ticks;
        if(!FaultHex(processTime,16,out ticks) || ticks>long.MaxValue)return false;
        DateTime launched=DateTime.FromFileTimeUtc((long)ticks);
        return launched>=startUtc && launched<=created;
    }
    internal static string FaultDetail(string xml,string exe){return ParseFault(xml,exe,0,DateTime.MinValue);}
    internal static string FaultDetail(string xml,string exe,int pid,DateTime startUtc){
        if(pid<=0 || startUtc==DateTime.MinValue || startUtc.Kind!=DateTimeKind.Utc)return "";
        return ParseFault(xml,exe,pid,startUtc);
    }
    static string ParseFault(string xml,string exe,int pid,DateTime startUtc){
        if(String.IsNullOrEmpty(exe) || String.IsNullOrEmpty(xml) || xml.Length>65536)return "";
        try{
            var doc=new XmlDocument{XmlResolver=null};
            var options=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536};
            using(var reader=XmlReader.Create(new StringReader(xml),options))doc.Load(reader);
            var root=doc.DocumentElement;
            if(root==null || root.LocalName!="Event")return "";
            string ns=root.NamespaceURI;
            var system=root["System",ns];
            if(system!=null){
                var provider=system["Provider",ns];var id=system["EventID",ns];
                if(provider==null || provider.GetAttribute("Name")!="Application Error" || id==null || id.InnerText!="1000")return "";
            }else if(pid!=0)return "";
            var data=root["EventData",ns];
            if(data==null || data.ChildNodes.Count>32)return "";
            // Legacy entries use the same insertion order as the Application
            // Error provider manifest. Never infer positions in mixed events.
            string[] fields={"AppName","AppVersion","AppTimeStamp","ModuleName","ModuleVersion",
                             "ModuleTimeStamp","ExceptionCode","FaultingOffset","ProcessId","ProcessCreationTime"};
            var values=new string[fields.Length];
            int count=0;bool named=false;
            foreach(XmlNode node in data.ChildNodes){
                var field=node as XmlElement;
                if(field==null || field.LocalName!="Data" || field.NamespaceURI!=ns || field.ChildNodes.Count>1)return "";
                string key=field.GetAttribute("Name");
                if(count==0)named=key.Length!=0;
                if(named!=(key.Length!=0))return "";
                int index=named?Array.IndexOf(fields,key):count;
                if(index>=0 && index<values.Length){
                    if(values[index]!=null || (field.FirstChild!=null && field.FirstChild.NodeType!=XmlNodeType.Text))return "";
                    values[index]=field.InnerText;
                }
                count++;
            }
            if((!named && count<8) || !String.Equals(values[0],exe,StringComparison.OrdinalIgnoreCase))return "";
            if(pid!=0){
                string value=values[8]??"";
                ulong process;
                bool parsed=value.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?FaultHex(value,8,out process):
                    ulong.TryParse(value,NumberStyles.None,inv,out process);
                if(!parsed || process!=(ulong)pid || !FaultTime(system,ns,values[9],startUtc))return "";
            }
            ulong code,offset;
            if(!FaultHex(values[6],8,out code))return "";
            string module=values[3]??"",version=values[4]??"";
            if(!Regex.IsMatch(module,@"\A[\w. -]{1,128}\z") || String.IsNullOrWhiteSpace(module))module="unknown";
            if(!Regex.IsMatch(version,@"\A[0-9]{1,10}(?:\.[0-9]{1,10}){1,3}\z"))version="";
            return "Faulting module "+module+(version.Length==0?"":" v"+version)+"    /    0x"+code.ToString("X8",inv)+
                (code==0xC0000005?" access violation":"")+
                (FaultHex(values[7],16,out offset)?"    /    offset 0x"+offset.ToString("X",inv):"");
        }catch(XmlException){return "";}catch(ArgumentOutOfRangeException){return "";}
    }
    static string RecentGameFault(string exe){return ReadGameFault(exe,0,DateTime.MinValue);}
    internal static string RecentGameFault(string exe,int pid,DateTime startUtc){
        if(pid<=0 || startUtc.Kind!=DateTimeKind.Utc || startUtc==DateTime.MinValue || startUtc>DateTime.UtcNow)return "";
        return ReadGameFault(exe,pid,startUtc);
    }
    static string ReadGameFault(string exe,int pid,DateTime startUtc){
        if(String.IsNullOrEmpty(exe))return "";
        try{
            var query=new System.Diagnostics.Eventing.Reader.EventLogQuery("Application",System.Diagnostics.Eventing.Reader.PathType.LogName,
                "*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= 86400000]]]"){ReverseDirection=true};
            using(var events=new System.Diagnostics.Eventing.Reader.EventLogReader(query)){
                var timer=Stopwatch.StartNew();
                for(int i=0;i<32 && timer.ElapsedMilliseconds<500;i++)using(var item=events.ReadEvent(TimeSpan.FromMilliseconds(100))){
                    if(item==null)break;
                    if(pid!=0 && (!item.TimeCreated.HasValue || item.TimeCreated.Value.ToUniversalTime()<startUtc))continue;
                    string detail=ParseFault(item.ToXml(),exe,pid,startUtc);
                    if(detail!="")return pid==0?"Recent matching event 1000    "+item.TimeCreated+"    "+detail:detail;
                }
            }
            return pid==0?"No matching event in the recent Application Error sample.":"";
        }catch(Exception){return pid==0?"Application events unavailable.":"";}
    }
    internal void ExportReport(string path,string report){
        if(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
            var csv=new StringBuilder("utc,gpu_pct,apu_deci_c,cpu_pct,ram_pct\n");
            for(int i=0;i<records;i++){
                var r=history[(cursor+60-records+i)%60];csv.AppendFormat(inv,"{0:u},{1},{2},{3},{4}\n",new DateTime(r.Utc,DateTimeKind.Utc),r.Load,r.Temp,r.Cpu,r.Ram);
            }
            string crash="No accessible recent bugcheck event.";
            try{
                using(var events=new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery("System",System.Diagnostics.Eventing.Reader.PathType.LogName,"*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001]]"){ReverseDirection=true}))
                using(var item=events.ReadEvent(TimeSpan.FromSeconds(1)))if(item!=null){
                    crash="Last system bugcheck report   "+item.TimeCreated+"   Event 1001";
                    if(item.Properties.Count>0){var match=System.Text.RegularExpressions.Regex.Match(Convert.ToString(item.Properties[0].Value),@"0x[0-9a-fA-F]{1,8}");if(match.Success)crash+="   "+match.Value;}
                }
            }catch(Exception){crash="System event log unavailable.";}
            using(var file=File.Create(path))using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){
                Put(zip,"driver.txt",report);Put(zip,"samples.csv",csv.ToString());Put(zip,"bugcheck.txt",crash);
                Put(zip,"overrides.txt","Ps4GpuStage="+dev.Stage+"\nGladiusCopyOnce="+dev.PendingCopy+"\nLaunch preset="+global.Text);
            }
        }else File.WriteAllText(path,report);
        notice.Text="Saved diagnostics. Review the report before sharing it.";
    }
}
