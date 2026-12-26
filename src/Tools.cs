using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;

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
    NotifyIcon tray;Form hud;Label hudText;Chart hudChart;bool toolsStarted;
    readonly CheckBox[] shown=new CheckBox[4];
    void StartTray(){
        toolsStarted=true;
        if(!RegisterHotKey(Handle,1,0x4006,0x4f))notice.Text="Ctrl+Shift+O unavailable. Use Performance to open the HUD.";
        if(!RegisterHotKey(Handle,2,0x4006,0x4c))notice.Text="Ctrl+Shift+L unavailable. Use Performance to record CSV.";
        var menu=new ContextMenuStrip();
        menu.Items.Add("Open Liverpool",null,delegate{ShowPanel();});
        var select=new ToolStripMenuItem("Global profile");menu.Items.Add(select);
        for(int i=0;i<PresetNames.Length;i++){int j=i;select.DropDownItems.Add(PresetNames[i],null,delegate{global.SelectedIndex=j;});}
        menu.Items.Add("Toggle HUD",null,delegate{ToggleHud();});
        menu.Items.Add("Reset launch settings",null,delegate{ShowPanel();SafeReset();});
        menu.Items.Add("Exit",null,delegate{Close();});
        tray=new NotifyIcon{Text="Liverpool • PS4 Graphics",Icon=Icon,ContextMenuStrip=menu,Visible=true};tray.DoubleClick+=delegate{ShowPanel();};
    }
    void ShowPanel(){Show();WindowState=FormWindowState.Normal;Activate();}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312){try{if(m.WParam.ToInt32()==1)ToggleHud();else if(m.WParam.ToInt32()==2)ToggleLogging();}catch(Exception e){Error(e);}return;}
        base.WndProc(ref m);
    }
    void ToggleHud(){
        if(hud!=null && !hud.IsDisposed){if(hud.Visible)hud.Hide();else hud.Show();return;}
        hud=new Form{TopMost=true,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,BackColor=bg,Opacity=.91,ClientSize=new Size(258,157),Location=new Point(14,14)};
        hudText=Caption(hud,"",12,3,238,82,10,white,true);
        hudChart=new Chart{Ink=red,Bounds=new Rectangle(10,84,238,33),BackColor=panel};hud.Controls.Add(hudChart);
        ActionButton(hud,"Metrics",9,121,108,delegate{hud.Width=hud.Width==258?425:258;}).Height=28;
        ActionButton(hud,"Hide",126,121,122,delegate{hud.Hide();}).Height=28;
        string[] labels={"Frame rate","GPU / CPU","Temperature","RAM"};
        for(int i=0;i<4;i++){shown[i]=new CheckBox{Text=labels[i],Checked=true,Bounds=new Rectangle(270,5+i*27,146,25),ForeColor=white};hud.Controls.Add(shown[i]);}
        ActionButton(hud,"Toggle CSV",267,121,143,ToggleLogging).Height=28;
        hud.Show();PaintHud();
    }
    void PaintHud(){
        hudText.Text=(shown[0].Checked?stats[4].Text+"    "+stats[5].Text+"\n":"")+(shown[1].Checked?"GPU  "+stats[0].Text+"    CPU  "+stats[2].Text+"\n":"")+(shown[2].Checked?"APU  "+thermal.Text+"    ":"")+(shown[3].Checked?"RAM  "+stats[3].Text:"");
        hudChart.Push(frames.Ms>0?(int)frames.Ms:-1);
    }
    void StopTools(){
        if(!toolsStarted)return;toolsStarted=false;
        if(IsHandleCreated){UnregisterHotKey(Handle,1);UnregisterHotKey(Handle,2);}
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}
        if(hud!=null)hud.Dispose();if(cover.Image!=null)cover.Image.Dispose();
        StopTrace();try{StopLog();FinishGame();}catch(IOException){}
    }
    string HealthText(){
        if(dev==null)return "";
        return dev.Name+"     /     "+dev.Summary()+"\n"+modeLabel.Text+"\n"+desktopRate+"\n"+LiveText()+"\n"+
            "Test signing   "+(dev.Found?(dev.TestMode?"On":"Off"):"Unknown")+"      /      INF   "+(dev.Inf==""?"Unavailable":dev.Inf)+"      /      "+dev.StoreStatus+"\n"+
            "POST surface   "+(live.Caps==0?"Unconfirmed":live.Width+" × "+live.Height+"    Pitch "+live.Pitch+" bytes    "+((live.Caps&8)!=0?"Write combined":"WC unconfirmed"))+"     /     DMA alignment unverified\n"+
            "\n"+handoff.Text+"\n"+startup.Text+"\n"+dev.EngineReport;
    }
    struct SampleRecord {internal long Utc;internal int Load,Temp,Cpu,Ram;}
    readonly SampleRecord[] history=new SampleRecord[60];int cursor,records;
    void RememberSample(int load,int temp,int cpu){history[cursor]=new SampleRecord{Utc=DateTime.UtcNow.Ticks,Load=load,Temp=temp,Cpu=cpu,Ram=ram};cursor=(cursor+1)%60;records=Math.Min(60,records+1);}
    static void Put(ZipArchive zip,string name,string text){using(var file=new StreamWriter(zip.CreateEntry(name).Open()))file.Write(text);}
    // Application Error 1000 has named fields on recent Windows builds. Never
    // export the event XML, full paths, command line, user name or report ID.
    internal static string FaultDetail(string xml,string exe){
        var doc=new System.Xml.XmlDocument{XmlResolver=null};doc.LoadXml(xml);
        string app="",module="",code="";
        foreach(System.Xml.XmlElement node in doc.GetElementsByTagName("Data")){
            switch(node.GetAttribute("Name")){
                case "AppName":app=node.InnerText;break;
                case "ModuleName":module=node.InnerText;break;
                case "ExceptionCode":code=node.InnerText;break;
            }
        }
        if(String.IsNullOrEmpty(exe) || !String.Equals(app,exe,StringComparison.OrdinalIgnoreCase))return "";
        if(!System.Text.RegularExpressions.Regex.IsMatch(module,@"\A[\w. -]{1,128}\z"))module="unknown";
        if(code.StartsWith("0x",StringComparison.OrdinalIgnoreCase))code=code.Substring(2);
        uint n;
        return "Faulting module "+module+"    /    "+(uint.TryParse(code,System.Globalization.NumberStyles.AllowHexSpecifier,inv,out n)?"0x"+n.ToString("X8"):"unknown exception");
    }
    static string RecentGameFault(string exe){
        try{
            var query=new System.Diagnostics.Eventing.Reader.EventLogQuery("Application",System.Diagnostics.Eventing.Reader.PathType.LogName,
                "*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= 86400000]]]"){ReverseDirection=true};
            using(var events=new System.Diagnostics.Eventing.Reader.EventLogReader(query)){
                var timer=Stopwatch.StartNew();
                for(int i=0;i<32 && timer.ElapsedMilliseconds<500;i++)using(var item=events.ReadEvent(TimeSpan.FromMilliseconds(100))){
                    if(item==null)break;
                    string detail=FaultDetail(item.ToXml(),exe);
                    if(detail!="")return "Recent matching event 1000    "+item.TimeCreated+"    "+detail;
                }
            }
            return "No matching named event in the recent Application Error sample.";
        }catch(Exception){return "Application events unavailable.";}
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
