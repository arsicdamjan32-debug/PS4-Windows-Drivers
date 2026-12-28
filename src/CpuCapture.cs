using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

partial class Dashboard {
    // Read only the exact Process started by the launcher. A bootstrapper
    // exiting or another app taking focus ends the sample. No process scans.
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    sealed class CpuRecord {
        internal CpuTrial Trial;
        internal int Launch,Id,Scene,Cache;
        internal DateTime Began;
        internal string Game,Device;
        internal bool OnAc;
        public override string ToString(){return "#"+Id+"    /    "+Began.ToString("HH:mm:ss")+"    /    "+Game+"    /    "+Device+"    /    "+Trial.Seconds+" s    /    "+(Trial.Problem==""?"Recorded":"Partial");}
        internal uint Stream;
        internal string Context,Mode,Profile;
        internal bool Overlay;
    }
    readonly CpuRecord[] cpuRuns=new CpuRecord[2];
    readonly System.Collections.Generic.List<CpuRecord> cpuArchive=new System.Collections.Generic.List<CpuRecord>(6);
    CpuRecord cpuRecording;
    int cpuDuration=20,cpuScene,cpuCache,cpuNextId;
    static readonly string[] cpuScenes={"Gameplay","Loading","Menu","Benchmark"};
    static readonly string[] cpuCaches={"Unknown cache","First pass","Warm replay"};
    Process cpuGame,cpuPanel;
    int cpuSlot,cpuSerial,cpuTarget;
    long cpuTimeout,cpuWarm,cpuDeadline;
    bool cpuKey;
    string cpuMessage="";
    bool CpuWatching {get{return cpuGame!=null;}}
    bool CpuTracing {get{return CpuWatching && cpuWarm!=0;}}
    bool CpuFocused(){
        int pid;IntPtr window=GetForegroundWindow();
        return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out pid)!=0 && pid==cpuGame.Id;
    }
    static long CpuTime(Process p){
        try{return p.TotalProcessorTime.Ticks;}
        catch(Win32Exception){}catch(InvalidOperationException){}catch(NotSupportedException){}
        return -1;
    }
    static int Busiest(int[] loads){
        int result=-1;
        foreach(int n in loads)if(n>=0 && n<=100 && n>result)result=n;
        return result;
    }
    void CpuSample(long tick){
        if(skipCpuPaint){
            // Share the same counter baseline as Poll. Do not poll graphics,
            // memory and temperature or repaint hidden charts to sample CPU.
            long idleNow,kernel,user;recentCpu=-1;
            if(Gpu.GetSystemTimes(out idleNow,out kernel,out user)){
                long delta=kernel+user-total,unused=idleNow-idle;
                if(total!=0 && delta>0 && unused>=0 && unused<=delta)recentCpu=(int)(100.0*(delta-unused)/delta);
                total=kernel+user;idle=idleNow;
            }
        }
        if(skipCpuPaint)clocks.Read();
        cpuRecording.Trial.Sample(tick,CpuTime(cpuGame),CpuTime(cpuPanel),recentCpu,Busiest(clocks.Loads));
    }
    // Metadata is sampled at both endpoints, never on the present path. The
    // matching key is private and deliberately excludes paths and arguments.
    CpuRecord CpuContext(){
        var result=new CpuRecord{Launch=cpuSerial,Overlay=HudActive,Mode="Mode unavailable",Profile="Policy unavailable"};
        try{
            Mode m;
            if(skipCpuPaint)SampleDriver();
            if(dev==null || !CanEditCpu(dev) || PrimaryMode(out m)==0 || m.Width==0 || m.Height==0)return result;
            result.Mode=m.Width+" x "+m.Height+"  /  "+RateLabel(m);
            cpuGame.Refresh();
            long mask=cpuGame.ProcessorAffinity.ToInt64();
            if(mask==0)return result;
            result.Profile=cpuGame.PriorityClass+"  /  CPUs "+CpuList(unchecked((ulong)mask));
            result.OnAc=plans.OnAc();
            Guid plan=plans.Active();
            if(plan==Guid.Empty)return result;
            result.Context=String.Join("|",dev.Id,dev.Stage,dev.Service,dev.Version,live.Caps,live.Power,
                m.Width,m.Height,m.N,m.D,m.Bpp,m.Source,plan,plans.Read(plan,GamePower.Min),plans.Read(plan,GamePower.Max),
                result.Profile,cpuGame.StartTime.ToUniversalTime().Ticks,log!=null,result.OnAc,
                cpuGame.PriorityBoostEnabled,clocks.Count,launchType);
        }catch(Win32Exception){}catch(InvalidOperationException){}catch(NotSupportedException){}
        catch(EntryPointNotFoundException){}catch(DllNotFoundException){}catch(System.IO.IOException){}
        return result;
    }
    internal static string CompareCpuPair(CpuTrial a,CpuTrial b,bool sameLaunch,bool sameContext,bool sceneConfirmed){
        if(a==null || b==null)return "Record the same warmed-up scene twice in one launch.";
        if(!sameLaunch)return "Repeat A and B in the same game process.";
        if(!sameContext)return "Repeat with a verified, unchanged Windows mode, power plan, process policy and driver.";
        if(!sceneConfirmed)return "Confirm the same scene and game settings before comparing.";
        return CpuTrial.Compare(a,b);
    }
    string CpuComparison(bool confirmed){
        var a=cpuRuns[0];var b=cpuRuns[1];
        if(a==null || b==null)return "Record the same warmed-up scene twice in one launch.";
        string conflict=CpuMismatch(a,b);
        if(conflict!="")return conflict;
        if(a.Stream!=b.Stream)return "Repeat using the same game window and timing source.";
        return CompareCpuPair(a.Trial,b.Trial,a.Launch==b.Launch,a.Context!=null && a.Context==b.Context,confirmed);
    }
    static string CpuMismatch(CpuRecord a,CpuRecord b){
        if(a==null || b==null || a.Launch!=b.Launch)return "Repeat in the same game process.";
        if(a.Scene!=b.Scene)return "Scene changed. Repeat the same scene.";
        if(a.Cache!=b.Cache)return "Cache label changed. Repeat with the same cache state.";
        if(a.Trial.Target!=b.Trial.Target || a.Trial.Seconds!=b.Trial.Seconds)return "Match target FPS and recording duration to run A.";
        if(a.Mode!=b.Mode)return "Resolution or refresh changed. Repeat with the same display mode.";
        if(a.Profile!=b.Profile)return "Process priority or CPU affinity changed. Repeat with the same policy.";
        if(a.OnAc!=b.OnAc)return "Power source changed. Repeat both runs on AC.";
        return "";
    }
    void StartCpuCapture(int slot,int target){
        if(preview || CpuWatching || !CanEditCpu(dev) || active==null || active.HasExited || plain){
            notice.Text="Use a profiled game launched from Liverpool to record a CPU test.";return;
        }
        cpuGame=active;cpuSerial=launchSerial;cpuSlot=slot;cpuTarget=target;
        if(slot==1){
            var expected=cpuRuns[0];
            if(expected==null || expected.Launch!=launchSerial || expected.Trial.Seconds!=cpuDuration || expected.Trial.Target!=target || expected.Scene!=cpuScene || expected.Cache!=cpuCache){
                cpuGame=null;cpuMessage="Match A's game, duration, scene, cache label and target before recording B.";return;
            }
        }
        cpuTimeout=Stopwatch.GetTimestamp()+30*Stopwatch.Frequency;
        cpuMessage="Return to the game within 30 seconds. Stay in the same scene for "+(cpuDuration+3)+" seconds.";
        try{
            cpuPanel=Process.GetCurrentProcess();
            cpuKey=RegisterHotKey(Handle,4,0x4006,0x4B); // Ctrl+Shift+K, suppress auto-repeat
        }catch{FinishCpuCapture("Unable to arm recording");throw;}
        notice.Text=cpuKey?"Return to your game. Press Ctrl+Shift+K during a slowdown.":"Ctrl+Shift+K unavailable. Recording without markers.";
    }
    void MarkCpuCapture(){
        if(cpuRecording==null || !cpuKey || !CpuFocused())return;
        long tick=Stopwatch.GetTimestamp();
        if(tick<=cpuDeadline)cpuRecording.Trial.Mark(tick);
    }
    void CpuFrames(int count,uint source,bool gap,ulong dropped=0){
        if(cpuRecording==null)return;
        var run=cpuRecording.Trial;
        if(gap)run.Gap(dropped);
        if(count>0 && source>=3 && present!=null && cpuRecording.Stream==0)cpuRecording.Stream=present.Stream;
        for(int i=0;i<count;i++)if(times[i]<=cpuDeadline)run.Frame(times[i],source);
    }
    void TickCpuCapture(){
        if(!CpuWatching)return;
        long now=Stopwatch.GetTimestamp(),hz=Stopwatch.Frequency;
        if(cpuGame!=active || launchSerial!=cpuSerial || cpuGame.HasExited){FinishCpuCapture("Game ended");return;}
        if(cpuWarm==0 && now>=cpuTimeout){FinishCpuCapture("Focus timeout");return;}
        if(!CpuFocused()){
            if(cpuWarm!=0)FinishCpuCapture("Game lost focus");
            return;
        }
        if(cpuWarm==0){
            cpuWarm=now+3*hz;SyncFrameCapture();
            cpuMessage="Warming up for 3 seconds";return;
        }
        if(now<cpuWarm)return;
        if(cpuRecording==null){
            var context=CpuContext();
            now=Stopwatch.GetTimestamp();
            context.Scene=cpuScene;context.Cache=cpuCache;
            context.Began=DateTime.Now;context.Id=++cpuNextId;
            context.Game=playing==null?"Game":System.IO.Path.GetFileName(playing.Exe);
            context.Device=dev==null?"Device unavailable":dev.Id;
            context.Trial=new CpuTrial(hz,cpuTarget,now,cpuDuration);
            if(cpuSlot==1){
                string conflict=CpuMismatch(cpuRuns[0],context);
                if(conflict!=""){FinishCpuCapture(conflict);return;}
            }
            cpuRecording=context;cpuDeadline=now+cpuDuration*hz;
        }
        if(HudActive!=cpuRecording.Overlay){FinishCpuCapture("HUD changed during recording");return;}
        if(cpuRecording.Context!=null && plans.OnAc()!=cpuRecording.OnAc){FinishCpuCapture("Power source changed");return;}
        if(now<=cpuDeadline)CpuSample(now);
        if(now>=cpuDeadline){
            var after=CpuContext();
            string cpuWhy="";
            if(cpuRecording.Context!=after.Context)cpuWhy="System or game policy changed";
            if(now-cpuDeadline>2*hz)cpuWhy="Sampling interrupted";
            FinishCpuCapture(cpuWhy);return;
        }
        cpuMessage="Recording "+(cpuSlot==0?"A":"B")+"    /    "+((cpuDeadline-now+hz-1)/hz)+" s left    /    "+cpuRecording.Trial.Marks+" markers";
    }
    void FinishCpuCapture(string reason){
        if(!CpuWatching)return;
        bool traceEnabled=CpuTracing;
        var entry=cpuRecording;
        cpuGame=null;cpuRecording=null;cpuWarm=0;
        if(cpuKey && IsHandleCreated)UnregisterHotKey(Handle,4);
        cpuKey=false;
        if(cpuPanel!=null){cpuPanel.Dispose();cpuPanel=null;}
        cpuMessage=reason;
        if(entry!=null){
            long now=Stopwatch.GetTimestamp();
            var trial=entry.Trial;
            if(reason=="" && trial.Count==0 && traceError!=0)reason="ETW unavailable ("+traceError+")";
            trial.Complete(Math.Min(now,cpuDeadline),reason);
            if(cpuArchive.Count==6)cpuArchive.RemoveAt(0);
            cpuArchive.Add(entry);cpuRuns[cpuSlot]=entry;
            if(cpuSlot==0)cpuRuns[1]=null;
            cpuMessage="Run "+(cpuSlot==0?"A":"B")+"    /    "+(trial.Problem==""?"Recorded":trial.Problem);
        }
        // Retain existing HUD/CSV subscriptions. Never start another trace on
        // game exit, panel shutdown or a failed provider initialization.
        if(traceEnabled && !HudActive && !capture.Checked && log==null)StopTrace();
    }
}
