using System;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Windows.Forms;
using System.Globalization;

sealed class Chart:Control {
    readonly int[] samples=new int[60];int head,count;
    public Color Ink;
    public Chart(){DoubleBuffered=true;}
    public void Clear(){Array.Clear(samples,0,samples.Length);head=count=0;Invalidate();}
    public void Push(int n){samples[head]=n;head=(head+1)%60;if(count<60)count++;if(Visible)Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Ink,2))using(var grid=new Pen(Color.FromArgb(36,Ink)))using(var area=new SolidBrush(Color.FromArgb(30,Ink))){
            for(int y=3;y<Height;y+=15)g.DrawLine(grid,0,y,Width,y);
            int top=100;foreach(int v in samples)if(v>top)top=v;
            PointF last=PointF.Empty;
            for(int i=0;i<count;i++){
                int v=samples[(head+60-count+i)%60];if(v<0){last=PointF.Empty;continue;}
                var pt=new PointF((60-count+i)*(Width-2)/59f,(Height-4)*(top-v)/(float)top+2);
                if(!last.IsEmpty){g.FillRectangle(area,last.X,pt.Y,pt.X-last.X,Height-pt.Y);g.DrawLine(pen,last,pt);}last=pt;
            }
        }
    }
}
// Rolling 2048 intervals. Lows use the slowest ceil(fraction * N)
// durations and remain unavailable until at least 100 / 1000 samples.
internal sealed class FrameWindow {
    readonly double[] times=new double[2048],work=new double[2048];int count,index;
    internal double Fps,Low,VeryLow,Ms,P95,P99;
    internal int Count {get{return count;}}
    internal double Recent(int back){return back<0 || back>=count?0:times[(index+2047-back)%2048];}
    internal void Push(double ms){if(!(ms>0 && ms<10000))return;times[index]=ms;index=(index+1)%2048;if(count<2048)count++;}
    internal void Reset(){count=index=0;Fps=Low=VeryLow=Ms=P95=P99=0;}
    double Rate(int n){if(n==0)return 0;double sum=0;for(int i=0;i<n;i++)sum+=work[count-1-i];return 1000*n/sum;}
    internal void Compute(bool tails=true){
        // Respond to frame pacing changes within one second. The larger
        // 2,048-interval window is retained only for meaningful tail lows.
        int n=0;double total=0;
        while(n<count && total<1000)total+=Recent(n++);
        Ms=n>0?total/n:0;Fps=Ms>0?1000/Ms:0;
        if(!tails)return;
        Array.Copy(times,work,count);Array.Sort(work,0,count);
        Low=count>=100?Rate((count+99)/100):0;VeryLow=count>=1000?Rate((count+999)/1000):0;
        P95=count>=20?work[count-1-count/20]:0;
        P99=count>=100?work[count-1-count/100]:0;
    }
}
partial class Dashboard {
    [StructLayout(LayoutKind.Sequential,Pack=1)] internal struct Snapshot {
        public uint Code,Version,Bytes,Reserved,Caps,Pci,Power,Interrupt,Width,Height,Pitch,Temperature;
        public ulong Presents,Vram;
    }
    [StructLayout(LayoutKind.Sequential)] struct Memory {public uint Length,Load;public ulong Total,Free,Page,PageFree,Virtual,VirtualFree,Extended;}
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory mem);
    [DllImport("LiverpoolGpu.dll")] static extern IntPtr TraceFrames(int pid,out uint error);
    [DllImport("LiverpoolGpu.dll")] static extern void EndFrames(IntPtr t);
    [DllImport("LiverpoolGpu.dll")] static extern int ReadFrameEvents(IntPtr t,[Out] long[] ticks,int capacity,out uint lost,out uint source);
    [DllImport("LiverpoolGpu.dll")] static extern uint TryKernelPresents(IntPtr t);
    long traceStarted;
    uint traceError,frameSource,kernelError;
    bool kernelTried;
    bool HudActive {get{return hud!=null && !hud.IsDisposed && hud.Visible;}}
    string SourceName {get{return TimingName(frameSource);}}
    static string TimingName(uint source){
        switch(source){
            case 1:return "DXGI";case 2:return "WDDM";
            case 3:return "WGL";case 4:return "WGL GDI";
            case 5:return "Vulkan";case 6:return "VK GDI";case 7:return "Mixed";
            default:return "";
        }
    }
    PresentChannel present;
    readonly Timer frameTimer=new Timer{Interval=250};
    bool DirectCapture {get{return present!=null && present.Enabled;}}
    bool Capturing {get{return DirectCapture || trace!=IntPtr.Zero;}}
    int recentLoad=-1,recentTemp=-1,recentCpu=-1;
    long directLast;
    ulong traceLost;
    void ReleasePresent(){
        if(present!=null){present.Dispose();present=null;}
        frameTimer.Stop();directLast=0;
    }
    string EndCaptureSummary(){
        if(!Capturing)return "";
        // Flush samples arriving after the last one-second hardware snapshot.
        try{ReadTiming(recentLoad,recentTemp,recentCpu);}
        catch(IOException){StopLog();}
        string label=frames.Count==0?"No complete timing window.":SourceName+"    /    "+frames.Count+" intervals    /    Last second "+Rate(frames.Fps," FPS")+
            "    /    1% low "+Rate(frames.Low," FPS")+"    /    0.1% low "+Rate(frames.VeryLow," FPS")+
            "    /    P95 "+Rate(frames.P95," ms")+"    /    P99 "+Rate(frames.P99," ms");
        return "    "+label+"    /    Discarded "+(traceLost+(present==null?0:present.Lost));
    }
    [DllImport("LiverpoolGpu.dll")] static extern void ReadExtras(IntPtr m,out int gpu,out int mem,out int vram);
    int gpuClock=-1,memClock=-1,vram=-1;
    readonly Chart[] graphs=new Chart[9];readonly Label[] stats=new Label[9];
    readonly CheckBox capture=new CheckBox();readonly FrameWindow frames=new FrameWindow();
    readonly long[] times=new long[2048];long previous;
    IntPtr trace;MetricWriter log,closingLog;Button logging;Label traceStatus;Snapshot live;
    int ram=-1,gameGpu=-1,gamePeak=-1,gameSamples;
    string GameGpuSummary(){
        return gameSamples==0?"No matching game GPU samples.":"Game 3D engine peak "+gamePeak+"% in "+gameSamples+" samples.";
    }
    static readonly CultureInfo inv=CultureInfo.InvariantCulture;
    void BuildPerformance(){
        var p=pages[3];string[] titles={"GPU 3D","APU TEMPERATURE","CPU","SYSTEM RAM","GAME PRESENT RATE","MEAN FRAME TIME","GPU CLOCK","MEMORY CLOCK","DEDICATED VRAM"};
        Caption(p,"Performance",0,0,270,46,18,white,true);
        ActionButton(p,"HUD settings   Ctrl+Shift+M",280,6,233,EditHud);
        ActionButton(p,"HUD   Ctrl+Shift+O",524,6,191,ToggleHud);
        logging=ActionButton(p,"Record CSV   Ctrl+Shift+L",726,6,234,ToggleLogging,true);
        for(int n=0;n<9;n++){
            var card=Card(p,n%3*324,58+n/3*110,312,102);
            Caption(card,titles[n],16,6,282,22,9,muted,true);stats[n]=Caption(card,"—",14,25,285,38,16,white,true);
            graphs[n]=new Chart{Ink=charts[n%3].Ink,Bounds=new Rectangle(15,64,282,32)};card.Controls.Add(graphs[n]);
        }
        var bottom=Card(p,0,388,960,146);
        apiLabel=Caption(bottom,"",15,7,930,31,10,white,true);
        capture.SetBounds(16,45,292,33);capture.Text="Keep capturing with HUD and CSV off";bottom.Controls.Add(capture);
        capture.CheckedChanged+=delegate{SyncFrameCapture();};
        frameTimer.Tick+=delegate{
            // Only direct UMD samples need sub-second updates. Leave sensors,
            // ETW and rolling low-percentile calculations on the 1 Hz timer.
            if(!DirectCapture || !HudActive || active==null || active.HasExited){frameTimer.Stop();return;}
            try{if(ReadDirect(recentLoad,recentTemp,recentCpu,false))PaintHud();}
            catch(IOException e){StopLog();notice.Text=e.Message;}
        };
        traceStatus=Caption(bottom,"Open the HUD and launch a game through Liverpool to measure FPS.",317,38,628,48,9,white);
        Caption(bottom,"OpenGL and Vulkan can report game presents directly. Other paths use ETW. FPS covers the latest second. The 1% and 0.1% lows need 100 and 1,000 frame intervals.",16,87,923,48,9,muted);
    }
    void ClearSamples(){
        detail=new Diagnostics();live=new Snapshot();records=cursor=0;previous=0;frames.Reset();foreach(var c in graphs)c.Clear();foreach(var c in charts)c.Clear();
    }
    internal static bool WantsCapture(bool playing,bool clean,bool visible,bool keep,bool recording){
        return playing && (visible || (!clean && (keep || recording)));
    }
    void SyncFrameCapture(){
        // A scheduled CPU test subscribes only once the profiled game has
        // focus. Clean launches still require an explicitly visible HUD.
        if(!WantsCapture(active!=null && !active.HasExited,plain,HudActive,capture.Checked || CpuTracing,log!=null)){
            StopTrace();return;
        }
        if(Capturing){frameTimer.Enabled=DirectCapture && HudActive;return;}
        previous=directLast=0;traceLost=0;frames.Reset();frameSource=traceError=kernelError=0;kernelTried=false;
        traceStarted=Stopwatch.GetTimestamp();
        if(present!=null)present.Enable(active.Id);
        frameTimer.Enabled=DirectCapture && HudActive;
        // Prefer successful Win32 WSI and WGL completion timestamps. Start ETW
        // after a short grace period only when no driver timestamps appear.
        if(!DirectCapture)trace=TraceFrames(active.Id,out traceError);
        TraceLabel();
    }
    void StopEtw(){
        if(trace!=IntPtr.Zero){EndFrames(trace);trace=IntPtr.Zero;}
        traceError=kernelError=0;kernelTried=false;
    }
    void StopTrace(){
        frameTimer.Stop();if(present!=null)present.Disable();directLast=0;StopEtw();
        frames.Reset();previous=traceStarted=0;frameSource=traceError=kernelError=0;kernelTried=false;
        stats[4].Text=stats[5].Text="—";graphs[4].Clear();graphs[5].Clear();
        TraceLabel();
    }
    string TraceHint(){
        if(active==null)return "Launch a game through Liverpool.";
        if(DirectCapture && frameSource>=3 && frames.Count>0)return "";
        if(traceError==5)return "ETW access denied. Try D3D11 overlay.";
        if(traceError!=0)return "ETW unavailable. Windows error "+traceError+".";
        if(!Capturing)return plain?"Open the HUD for clean launches.":"Open the HUD or start CSV for FPS.";
        if(frames.Count>0)return "";
        if(Stopwatch.GetTimestamp()-traceStarted<6*Stopwatch.Frequency)return "Waiting for game presents…";
        if(kernelError!=0)return "No DXGI frames. WDDM error "+kernelError+".";
        return "No presents. Launch the game EXE directly.";
    }
    void TraceLabel(){
        if(skipCpuPaint)return;
        string hint=TraceHint();
        traceStatus.Text=hint.Length!=0?hint:SourceName+"   /   1% low   "+Rate(frames.Low," FPS")+"       0.1% low   "+Rate(frames.VeryLow," FPS");
    }
    bool ReadDirect(int load,int temp,int cpu,bool tails){
        uint source;bool gap;
        ulong before=present.Lost;
        int n=present.Read(times,out source,out gap);
        if(n==0){
            if(gap && (frameSource>=3 || frameSource==0)){
                CpuFrames(0,frameSource,true,present.Lost-before);previous=0;frames.Reset();
            }
            return false;
        }
        StopEtw();
        directLast=times[n-1];
        ApplyTiming(n,source,gap,load,temp,cpu,tails);
        return true;
    }
    void ApplyTiming(int n,uint source,bool gap,int load,int temp,int cpu,bool tails,ulong dropped=0){
        CpuFrames(n,source,gap,dropped);
        if(gap || source!=frameSource){frames.Reset();previous=0;frameSource=source;}
        // No HUD, CSV or rolling monitor requested. The trial owns its raw
        // buffer and computes tails exactly once, after the timed window.
        if(skipCpuPaint){previous=0;frames.Reset();return;}
        for(int i=0;i<n;i++){
            double ms=(times[i]-previous)*1000.0/Stopwatch.Frequency;
            if(previous!=0 && ms>0 && ms<3000){frames.Push(ms);if(log!=null)WriteSample(times[i],ms,load,temp,cpu);}
            else frames.Reset();
            previous=times[i];
        }
        if(previous>0 && Stopwatch.GetTimestamp()-previous>=3*Stopwatch.Frequency){frames.Reset();previous=0;}
        else if(n>0 || (tails && frameSource>=3 && frames.Count>0))frames.Compute(tails);
    }
    void ReadTiming(int load,int temp,int cpu){
        if(DirectCapture && ReadDirect(load,temp,cpu,true)){TraceLabel();return;}
        long now=Stopwatch.GetTimestamp();
        if(DirectCapture && directLast>0 && now-directLast<3*Stopwatch.Frequency){
            ApplyTiming(0,frameSource,false,load,temp,cpu,true);TraceLabel();return;
        }
        if(frameSource>=3){CpuFrames(0,frameSource,true);frames.Reset();previous=directLast=0;frameSource=0;}
        if(trace==IntPtr.Zero && traceError==0 && active!=null && !active.HasExited &&
            (!DirectCapture || now-traceStarted>=Stopwatch.Frequency)){
            traceStarted=now;trace=TraceFrames(active.Id,out traceError);
        }
        if(trace==IntPtr.Zero){TraceLabel();return;}
        uint dropped,source;
        int n=ReadFrameEvents(trace,times,times.Length,out dropped,out source);
        traceLost+=dropped;
        // Many GL/Vulkan titles skip DXGI. Listen for successful presents
        // from this PID only after the DXGI provider had time to flush.
        if(!kernelTried && source==0 && now-traceStarted>=3*Stopwatch.Frequency){
            kernelTried=true;kernelError=TryKernelPresents(trace);
        }
        ApplyTiming(n,source,dropped>0,load,temp,cpu,true,dropped);
        TraceLabel();
    }
    bool skipCpuPaint;
    internal static bool CpuOnlyTick(bool hidden,bool watching,bool hud,bool csv,bool monitor){
        return hidden && watching && !hud && !csv && !monitor;
    }
    void Tick(){
        try{
            CheckLogging(0);
            if(active!=null && active.HasExited)FinishGame();
            CheckPowerSource();
            bool hidden=!Visible || WindowState==FormWindowState.Minimized;
            if(hidden && log==null && !Capturing && !HudActive && !CpuWatching)return;
            if(CpuOnlyTick(hidden,CpuWatching,HudActive,log!=null,capture.Checked)){
                skipCpuPaint=true;
                try{
                    if(CpuTracing && Capturing)ReadTiming(-1,-1,-1);
                    TickCpuCapture();
                }finally{skipCpuPaint=false;}
                return;
            }
            CheckStartup();
            Poll();
            TickCpuCapture();
            if(page==9 && !hidden)RefreshCpuWorkspace();
        }catch(Exception e){FinishCpuCapture("Sampling failed");StopLog();notice.Text=e.Message;}
    }
    static string Rate(double n,string unit){return n>0?n.ToString("0.0")+unit:"—";}
    static string Percent(int n){return n<0?"—":n+" %";}
    void UpdateGraph(int i,int value,string label){stats[i].Text=label;graphs[i].Push(value);}
    void SampleMetrics(int load,int temp,int cpu){
        var mem=new Memory{Length=64};ram=GlobalMemoryStatusEx(ref mem)?(int)mem.Load:-1;
        ReadExtras(monitor,out gpuClock,out memClock,out vram);
        uint previousCaps=live.Caps,previousPower=live.Power;
        SampleDriver();
        if(page==6 || page==5)UpdateDesktopRoute((cursor%5)==0);
        if(temp<0 && live.Power==1 && (live.Caps&16)!=0)temp=(int)live.Temperature;
        if(previousCaps!=live.Caps || previousPower!=live.Power)UpdateBootLabels();
        if((live.Caps&2)!=0 && live.Power!=1){temp=load=gpuClock=memClock=vram=-1;}
        if(active==null || active.HasExited || !HardwareReady(dev,live))gameGpu=-1;
        if(gameGpu>=0){gamePeak=Math.Max(gamePeak,gameGpu);gameSamples++;}
        bool display=dev.Id=="9924" && !dev.Pro3D;
        string temperature=temp<0?"—":(temp/10.0).ToString("0.0")+" °C";
        thermal.Text=temperature;UpdateCooling(temp);
        UpdateGraph(0,load,Percent(load));UpdateGraph(1,temp<0?-1:temp/10,temperature);UpdateGraph(2,cpu,Percent(cpu));UpdateGraph(3,ram,Percent(ram));
        values[0].Text=display?(dev.StartFrames==""?"—":dev.StartFrames):stats[0].Text;
        values[1].Text=display?(dev.StartVolume==""?"—":dev.StartVolume):temperature;
        values[2].Text=stats[2].Text;charts[0].Push(load);charts[1].Push(temp<0?-1:temp/10);charts[2].Push(cpu);
        recentLoad=load;recentTemp=temp;recentCpu=cpu;
        if(Capturing)ReadTiming(load,temp,cpu);else TraceLabel();
        UpdateGraph(4,frames.Fps>0?(int)Math.Min(9999,frames.Fps):-1,Rate(frames.Fps," FPS"));
        UpdateGraph(5,frames.Ms>0?(int)frames.Ms:-1,Rate(frames.Ms," ms"));
        UpdateGraph(6,gpuClock,gpuClock<0?"\u2014":gpuClock+" MHz");UpdateGraph(7,memClock,memClock<0?"\u2014":memClock+" MHz");
        UpdateGraph(8,vram,(vram<0?"\u2014":vram.ToString())+((live.Caps&32)!=0?" / "+(live.Vram>>20):"")+" MiB");
        apiLabel.Text=(active==null?"":"Game 3D   "+Percent(gameGpu)+"    /    ")+LiveText();if(page==5)health.Text=HealthText();
        if(HudActive)PaintHud();
        if(log!=null){
            WriteSample(Stopwatch.GetTimestamp(),0,load,temp,cpu);log.Flush();
            if(log.Dropped!=0)notice.Text="CSV storage is slow. Dropped "+log.Dropped+" rows. Stop logging to finish the file.";
        }
        RememberSample(load,temp,cpu);
    }
    string LiveText(){
        if(live.Caps==0)return "Driver telemetry unavailable     /     Missing readings appear as dashes";
        return ((live.Caps&4)!=0?"WDDM":"Display only")+"     /     "+live.Presents+" adapter presents     /     "+((live.Caps&32)!=0?(live.Vram>>20)+" MiB VRAM":"VRAM unknown")+"     /     "+(live.Interrupt==2?"MSI":live.Interrupt==1?"Line IRQ":"IRQ unknown")+"     /     "+(live.Power>0?"D"+(live.Power-1):"Power unknown");
    }
    readonly FrameCsv frameCsv=new FrameCsv();
    void WriteSample(long time,double ms,int gpu,int temp,int cpu){
        if(ms>0){
            frameCsv.Write(log,time,Stopwatch.Frequency,ms,gpu,temp,cpu,ram,live.Caps!=0,live.Presents,gpuClock,memClock,vram,gameGpu,SourceName);
            return;
        }
        log.WriteLine(String.Format(inv,"{0},{1},,{2},{3},{4},{5},{6},{7},{8},{9},{10},",time,Stopwatch.Frequency,gpu,temp,cpu,ram,
            live.Caps==0?"":live.Presents.ToString(inv),gpuClock,memClock,vram,gameGpu)+DriverCsv());
    }
    string lastCsv="";
    void StopLog(){
        if(log==null)return;
        closingLog=log;log=null;closingLog.Dispose();
        logging.Text="Finishing CSV...";logging.Enabled=false;
        if(!HudActive && !capture.Checked && !CpuTracing)StopTrace();
        if(HudActive)PaintHud();
    }
    void CheckLogging(int wait){
        if(log!=null && log.Failure!=null)StopLog();
        if(closingLog==null || !closingLog.Wait(wait))return;
        lastCsv=(closingLog.Failure==null?"CSV saved":"CSV incomplete. Check file permissions and free space")+"    /    Dropped rows    "+closingLog.Dropped;
        if(closingLog.Failure!=null)lastCsv+="    /    "+closingLog.Failure.GetType().Name;
        notice.Text=lastCsv;closingLog=null;
        logging.Enabled=true;logging.Text="Record CSV   Ctrl+Shift+L";
        if(HudActive)PaintHud();
    }
    void ToggleLogging(){
        if(log!=null){StopLog();notice.Text="Finishing CSV...";CheckLogging(0);return;}
        CheckLogging(0);
        if(closingLog!=null){notice.Text="Waiting for the previous CSV to finish. Check the drive.";return;}
        var dir=Path.Combine(Path.GetDirectoryName(db),"Metrics");
        string path=Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".csv");
        log=new MetricWriter(delegate{
            Directory.CreateDirectory(dir);
            return new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read),Encoding.ASCII,16384);
        });
        log.WriteLine("qpc,qpc_hz,frame_ms,gpu_pct,apu_deci_c,cpu_pct,ram_pct,adapter_presents,gpu_mhz,memory_mhz,dedicated_mib,game_gpu_pct,present_source"+DriverColumns);
        SyncFrameCapture();if(HudActive)PaintHud();
        notice.Text="Recording   /   "+path;logging.Text="Stop CSV   Ctrl+Shift+L";
    }
}
