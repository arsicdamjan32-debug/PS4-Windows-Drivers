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
// Rolling 2048 intervals. Lows are the reciprocal of the slowest tail's mean duration.
internal sealed class FrameWindow {
    readonly double[] times=new double[2048],work=new double[2048];int count,index;
    internal double Fps,Low,VeryLow,Ms;
    internal void Push(double ms){if(ms<=0 || ms>10000)return;times[index]=ms;index=(index+1)%2048;if(count<2048)count++;}
    internal void Reset(){count=index=0;Fps=Low=VeryLow=Ms=0;}
    double Rate(int n){if(n==0)return 0;double sum=0;for(int i=0;i<n;i++)sum+=work[count-1-i];return 1000*n/sum;}
    internal void Compute(){Array.Copy(times,work,count);Array.Sort(work,0,count);Fps=Rate(count);Ms=Fps>0?1000/Fps:0;Low=Rate(count/100);VeryLow=Rate(count/1000);}
}
partial class Dashboard {
    [StructLayout(LayoutKind.Sequential,Pack=1)] internal struct Snapshot {
        public uint Code,Version,Bytes,Reserved,Caps,Pci,Power,Interrupt,Width,Height,Pitch,Temperature;
        public ulong Presents,Vram;
    }
    [StructLayout(LayoutKind.Sequential)] struct Memory {public uint Length,Load;public ulong Total,Free,Page,PageFree,Virtual,VirtualFree,Extended;}
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory mem);
    [DllImport("LiverpoolGpu.dll")] static extern int ReadSnapshot(IntPtr m,out Snapshot s);
    [DllImport("LiverpoolGpu.dll")] static extern IntPtr TraceFrames(int pid,out uint error);
    [DllImport("LiverpoolGpu.dll")] static extern void EndFrames(IntPtr t);
    [DllImport("LiverpoolGpu.dll")] static extern int ReadFrames(IntPtr t,[Out] long[] ticks,int capacity,out uint lost);
    [DllImport("LiverpoolGpu.dll")] static extern void ReadExtras(IntPtr m,out int gpu,out int mem,out int vram);
    int gpuClock=-1,memClock=-1,vram=-1;
    readonly Chart[] graphs=new Chart[9];readonly Label[] stats=new Label[9];
    readonly CheckBox capture=new CheckBox();readonly FrameWindow frames=new FrameWindow();
    readonly long[] times=new long[2048];long previous;
    IntPtr trace;StreamWriter log;Button logging;Label traceStatus;Snapshot live;
    int ram=-1,gameGpu=-1,gamePeak=-1,gameSamples;
    string GameGpuSummary(){
        return gameSamples==0?"No matching game GPU samples.":"Game 3D engine peak "+gamePeak+"% in "+gameSamples+" samples.";
    }
    static readonly CultureInfo inv=CultureInfo.InvariantCulture;
    void BuildPerformance(){
        var p=pages[3];string[] titles={"GPU 3D","APU TEMPERATURE","CPU","SYSTEM RAM","DXGI PRESENT RATE","MEAN FRAME TIME","GPU CLOCK","MEMORY CLOCK","DEDICATED VRAM"};
        Caption(p,"Performance",0,0,270,46,18,white,true);
        ActionButton(p,"HUD   Ctrl+Shift+O",524,6,191,ToggleHud);
        logging=ActionButton(p,"Record CSV   Ctrl+Shift+L",726,6,234,ToggleLogging,true);
        for(int n=0;n<9;n++){
            var card=Card(p,n%3*324,58+n/3*110,312,102);
            Caption(card,titles[n],16,6,282,22,9,muted,true);stats[n]=Caption(card,"—",14,25,285,38,16,white,true);
            graphs[n]=new Chart{Ink=charts[n%3].Ink,Bounds=new Rectangle(15,64,282,32)};card.Controls.Add(graphs[n]);
        }
        var bottom=Card(p,0,388,960,146);
        apiLabel=Caption(bottom,"",15,7,930,31,10,white,true);
        capture.SetBounds(16,45,322,33);capture.Text="Capture DXGI frames for launched games";bottom.Controls.Add(capture);
        capture.CheckedChanged+=delegate{if(!capture.Checked)StopTrace();else if(active!=null)StartTrace();};
        traceStatus=Caption(bottom,"Launch a game to capture. Windows may restrict ETW access.",346,40,599,43,9,muted);
        Caption(bottom,"60 samples per graph. Frame statistics use up to 2,048 intervals. 1% and 0.1% lows need 100 and 1,000 intervals.",16,87,921,45,9,muted);
    }
    void ClearSamples(){
        live=new Snapshot();records=cursor=0;previous=0;frames.Reset();foreach(var c in graphs)c.Clear();foreach(var c in charts)c.Clear();
    }
    void StartTrace(){
        if(trace!=IntPtr.Zero || active==null)return;
        previous=0;frames.Reset();uint error;trace=TraceFrames(active.Id,out error);
        traceStatus.Text=trace!=IntPtr.Zero?"Waiting for DXGI presents…":"ETW unavailable (Windows error "+error+"). Hardware sampling continues.";
    }
    void StopTrace(){if(trace!=IntPtr.Zero){EndFrames(trace);trace=IntPtr.Zero;}frames.Reset();previous=0;traceStatus.Text="Frame capture off";}
    void Tick(){
        try{
            if(active!=null && active.HasExited)FinishGame();
            if(WindowState==FormWindowState.Minimized && log==null && trace==IntPtr.Zero && (hud==null || !hud.Visible))return;
            CheckStartup();
            Poll();
        }catch(Exception e){StopLog();notice.Text=e.Message;}
    }
    static string Rate(double n,string unit){return n>0?n.ToString("0.0")+unit:"—";}
    static string Percent(int n){return n<0?"—":n+" %";}
    void UpdateGraph(int i,int value,string label){stats[i].Text=label;graphs[i].Push(value);}
    void SampleMetrics(int load,int temp,int cpu){
        var mem=new Memory{Length=64};ram=GlobalMemoryStatusEx(ref mem)?(int)mem.Load:-1;
        ReadExtras(monitor,out gpuClock,out memClock,out vram);
        uint previousCaps=live.Caps,previousPower=live.Power;
        Snapshot q;live=dev.Current && monitor!=IntPtr.Zero && ReadSnapshot(monitor,out q)!=0?q:new Snapshot();
        if(previousCaps!=live.Caps || previousPower!=live.Power)UpdateBootLabels();
        if((live.Caps&2)!=0 && live.Power!=1){temp=load=gpuClock=memClock=vram=-1;}
        if(active==null || active.HasExited || !HardwareReady(dev,live))gameGpu=-1;
        if(gameGpu>=0){gamePeak=Math.Max(gamePeak,gameGpu);gameSamples++;}
        bool display=dev.Id=="9924" && !dev.Pro3D;
        string temperature=temp<0?"—":(temp/10.0).ToString("0.0")+" °C";
        thermal.Text=temperature;
        UpdateGraph(0,load,Percent(load));UpdateGraph(1,temp<0?-1:temp/10,temperature);UpdateGraph(2,cpu,Percent(cpu));UpdateGraph(3,ram,Percent(ram));
        values[0].Text=display?(dev.StartFrames==""?"—":dev.StartFrames):stats[0].Text;
        values[1].Text=display?(dev.StartVolume==""?"—":dev.StartVolume):temperature;
        values[2].Text=stats[2].Text;charts[0].Push(load);charts[1].Push(temp<0?-1:temp/10);charts[2].Push(cpu);
        if(trace!=IntPtr.Zero){
            uint dropped;int n=ReadFrames(trace,times,times.Length,out dropped);
            if(dropped>0){frames.Reset();previous=0;traceStatus.Text="Capture overrun. Rebuilding frame window.";}
            for(int i=0;i<n;i++){
                double ms=(times[i]-previous)*1000.0/Stopwatch.Frequency;
                if(previous!=0 && ms>0 && ms<10000){frames.Push(ms);if(log!=null)WriteSample(times[i],ms,load,temp,cpu);}
                else frames.Reset();previous=times[i];
            }
            if(n>0)frames.Compute();else if(previous>0 && Stopwatch.GetTimestamp()-previous>3*Stopwatch.Frequency){frames.Reset();previous=0;}
            traceStatus.Text="1% low   "+Rate(frames.Low," FPS")+"       0.1% low   "+Rate(frames.VeryLow," FPS");
        }
        UpdateGraph(4,frames.Fps>0?(int)Math.Min(9999,frames.Fps):-1,Rate(frames.Fps," FPS"));
        UpdateGraph(5,frames.Ms>0?(int)frames.Ms:-1,Rate(frames.Ms," ms"));
        UpdateGraph(6,gpuClock,gpuClock<0?"\u2014":gpuClock+" MHz");UpdateGraph(7,memClock,memClock<0?"\u2014":memClock+" MHz");
        UpdateGraph(8,vram,(vram<0?"\u2014":vram.ToString())+((live.Caps&32)!=0?" / "+(live.Vram>>20):"")+" MiB");
        apiLabel.Text=(active==null?"":"Game 3D   "+Percent(gameGpu)+"    /    ")+LiveText();if(page==5)health.Text=HealthText();
        if(hud!=null && hud.Visible)PaintHud();
        if(log!=null){WriteSample(Stopwatch.GetTimestamp(),0,load,temp,cpu);log.Flush();}
        RememberSample(load,temp,cpu);
    }
    string LiveText(){
        if(live.Caps==0)return "Driver telemetry unavailable     /     Missing readings appear as dashes";
        return ((live.Caps&4)!=0?"WDDM":"Display only")+"     /     "+live.Presents+" adapter presents     /     "+((live.Caps&32)!=0?(live.Vram>>20)+" MiB VRAM":"VRAM unknown")+"     /     "+(live.Interrupt==2?"MSI":live.Interrupt==1?"Line IRQ":"IRQ unknown")+"     /     "+(live.Power>0?"D"+(live.Power-1):"Power unknown");
    }
    void WriteSample(long time,double ms,int gpu,int temp,int cpu){
        log.WriteLine(String.Format(inv,"{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11}",time,Stopwatch.Frequency,ms==0?"":ms.ToString("F4",inv),gpu,temp,cpu,ram,live.Caps==0?"":live.Presents.ToString(inv),gpuClock,memClock,vram,gameGpu));
    }
    void StopLog(){if(log==null)return;var output=log;log=null;logging.Text="Record CSV   Ctrl+Shift+L";output.Dispose();}
    void ToggleLogging(){
        if(log!=null){StopLog();notice.Text="CSV recording stopped.";return;}
        var dir=Path.Combine(Path.GetDirectoryName(db),"Metrics");Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".csv");
        log=new StreamWriter(path,false,Encoding.ASCII);log.WriteLine("qpc,qpc_hz,frame_ms,gpu_pct,apu_deci_c,cpu_pct,ram_pct,adapter_presents,gpu_mhz,memory_mhz,dedicated_mib,game_gpu_pct");
        notice.Text="Recording   /   "+path;logging.Text="Stop CSV   Ctrl+Shift+L";
    }
}
