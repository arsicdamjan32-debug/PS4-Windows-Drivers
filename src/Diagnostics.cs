// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal partial class Device {
    internal string Handoff="";
    internal DateTime HandoffUtc;
    internal bool HandoffTiming;
    internal static bool KnownTiming(uint flags,uint w,uint h,uint pitch,uint ht,uint vt,uint stride){
        // PS4-EDK2 AtomDisplay.c and native/ps4_model.h. This is the nominal
        // firmware timing. Neither the pixel clock nor HDMI is sampled here.
        return (flags&0x7f)==0x7f && (flags&0x880)!=0 && w==1920 && h==1080 && ht==2200 && vt==1125 &&
            pitch==stride && pitch>=7680 && pitch<=8192 && (pitch&3)==0;
    }
    internal static string ProbeSummary(uint flags){
        if((flags&~0x1fffu)!=0)return "Unknown handoff flags";
        string[] names={"BAR","mapping","VRAM","origin","layout","scanout","timing","POST","MSI","RAM exclusion","WC"};
        var missing=new StringBuilder();
        for(int i=0;i<names.Length;i++){
            if((flags&(1u<<i))!=0 || (i==7 && (flags&0x800)!=0))continue;
            if(missing.Length>0)missing.Append(", ");missing.Append(names[i]);
        }
        return (missing.Length==0?"All handoff checks passed":"Unconfirmed    "+missing)+
            ((flags&0x800)!=0?"    /    GOP surface adopted":"")+((flags&0x1000)!=0?"    /    Mixed interrupts":"");
    }
    internal void ReadHandoff(byte[] data){
        Handoff="";HandoffUtc=DateTime.MinValue;HandoffTiming=false;
        if(!Found || data==null || data.Length!=64 || BitConverter.ToUInt32(data,0)!=0x50534801u ||
           BitConverter.ToUInt32(data,4)!=((Convert.ToUInt32(Id,16)<<16)|0x1002u))return;
        uint flags=BitConverter.ToUInt32(data,8),bar=BitConverter.ToUInt32(data,12),vram=BitConverter.ToUInt32(data,16);
        uint ht=BitConverter.ToUInt32(data,20),vt=BitConverter.ToUInt32(data,24),stride=BitConverter.ToUInt32(data,28);
        uint probe=BitConverter.ToUInt32(data,32),irq=BitConverter.ToUInt32(data,36),w=BitConverter.ToUInt32(data,40),h=BitConverter.ToUInt32(data,44);
        long stamp=BitConverter.ToInt64(data,48);uint pitch=BitConverter.ToUInt32(data,56),start=BitConverter.ToUInt32(data,60);
        if(stamp<=0 || (flags&~0x1fffu)!=0 || irq>3 || (flags&4)!=0 && (vram<256 || vram>4096 || (vram&(vram-1))!=0))return;
        DateTime when;try{when=DateTime.FromFileTimeUtc(stamp);}catch(ArgumentOutOfRangeException){return;}
        if(when>DateTime.UtcNow)return;
        HandoffUtc=when;
        HandoffTiming=ThisBoot(when) && probe==0 && start==0 && KnownTiming(flags,w,h,pitch,ht,vt,stride);
        Handoff="Handoff    "+when.ToString("u")+"    /    flags 0x"+flags.ToString("X4")+"    /    "+ProbeSummary(flags)+
            "\r\nBAR    "+bar+" bytes    /    VRAM reservation    "+vram+" MiB    /    IRQ    "+new[]{"none","line","MSI","mixed"}[irq]+
            "\r\nPOST    "+w+" x "+h+"    /    pitch    "+pitch+"    /    scanout    "+stride+"    /    totals    "+ht+" x "+vt+
            "\r\nProbe    0x"+probe.ToString("X8")+"    /    StartDevice    0x"+start.ToString("X8");
    }
}

partial class Dashboard {
    [StructLayout(LayoutKind.Sequential,Pack=1)] internal struct Diagnostics {
        public Snapshot Base;
        public uint Flags,Checks,BarBytes,Reservation,HTotal,VTotal,Stride,ProbeStatus;
        public ulong Start,Sample,VBlank,TimerTicks,PageFlips,FlipSkips,SdmaBlits,CopyBatches,CopyWaitUs,Sleeps,Signals,Timeouts;
        public ulong CpuBlits,Recoveries,DamageRects,CopyRects,CopyBytes,GfxSubmits,SdmaSubmits,PagingSubmits;
    }
    [DllImport("LiverpoolGpu.dll")] static extern int ReadDiagnostics(IntPtr monitor,out Diagnostics data,uint bytes,out int status);
    Diagnostics detail;
    int diagStatus;
    double vblankRate=-1,flipRate=-1,waitUs=-1,desktopMiB=-1;
    Label scanStatus;
    internal static double Delta(ulong before,ulong after,double seconds){
        return seconds>=0.25 && seconds<=5 && after>=before?(after-before)/seconds:-1;
    }
    internal static double Interval(Diagnostics before,Diagnostics now){
        if(now.Base.Pci!=before.Base.Pci || before.Start==0 || now.Start!=before.Start || now.Sample<=before.Sample ||
           now.Base.Power!=1 || before.Base.Power!=1 || now.Base.Caps==0 || before.Base.Caps==0 || now.Flags!=before.Flags)return -1;
        return (now.Sample-before.Sample)/10000000.0;
    }
    internal static double CopyWait(Diagnostics before,Diagnostics now){
        var seconds=Interval(before,now);
        if(seconds<0.25 || seconds>5 || now.CopyBatches<=before.CopyBatches || now.CopyWaitUs<before.CopyWaitUs)return -1;
        return (now.CopyWaitUs-before.CopyWaitUs)/(double)(now.CopyBatches-before.CopyBatches);
    }
    void SampleDriver(){
        Diagnostics next=new Diagnostics();diagStatus=0;
        if(dev.Current && monitor!=IntPtr.Zero && ReadDiagnostics(monitor,out next,256,out diagStatus)==0)next=new Diagnostics();
        double interval=Interval(detail,next);
        bool full=(next.Flags&4)!=0;
        vblankRate=full?Delta(detail.VBlank,next.VBlank,interval):-1;
        flipRate=full?Delta(detail.PageFlips,next.PageFlips,interval):-1;
        waitUs=full?CopyWait(detail,next):-1;
        desktopMiB=(next.Flags&2)!=0?Delta(detail.CopyBytes,next.CopyBytes,interval):-1;
        if(desktopMiB>=0)desktopMiB/=1048576;
        detail=next;live=next.Base;
        if(scanStatus!=null && page==6)scanStatus.Text=ScanoutText();
    }
    static string Reading(double value,string unit){return value>=0?value.ToString("0.0",inv)+unit:"\u2014";}
    string ScanoutText(){
        string firmware=dev.HandoffTiming?"EDK2    1080p, nominal 60 Hz":"EDK2 timing unconfirmed";
        string rates=(detail.Flags&4)!=0?"V_UPDATE    "+Reading(vblankRate,"/s")+"     /     Flips    "+Reading(flipRate,"/s")+
            "     /     SDMA fence wait    "+Reading(waitUs," \u00b5s"):
            (detail.Flags&2)!=0?"Desktop copies    "+Reading(desktopMiB," MiB/s"):"Driver counters unavailable";
        return firmware+"\r\n"+rates+"\r\n"+desktopRate;
    }
    string DriverReport(){
        var d=detail;
        var line=new StringBuilder();
        line.AppendLine(dev.Handoff==""?"Firmware handoff record unavailable":dev.Handoff);
        line.AppendLine(ScanoutText());
        if(d.Base.Version==0)return line.AppendLine(diagStatus==0?"Driver telemetry unavailable":"Driver query failed    0x"+diagStatus.ToString("X8")).ToString();
        line.AppendLine("Driver telemetry ABI "+d.Base.Version+"    /    "+d.Base.Presents+" adapter presents");
        if(d.Base.Version!=2)return line.ToString();
        line.AppendLine("Capabilities 0x"+d.Flags.ToString("X2")+"    /    Start and sample (100 ns)    "+d.Start+"    "+d.Sample);
        line.AppendLine("Live probe 0x"+d.ProbeStatus.ToString("X8")+"    /    "+Device.ProbeSummary(d.Checks));
        if((d.Flags&2)!=0)line.AppendLine("Desktop damage    "+d.DamageRects+" rectangles    /    "+d.CopyRects+" copies    /    "+d.CopyBytes+" bytes");
        if((d.Flags&4)!=0){
            line.AppendLine("V_UPDATE    "+d.VBlank+"    /    timer ticks    "+d.TimerTicks+"    /    page flips    "+d.PageFlips+"    /    skips    "+d.FlipSkips);
            line.AppendLine("Submissions    GFX "+d.GfxSubmits+"    /    SDMA "+d.SdmaSubmits+"    /    paging "+d.PagingSubmits);
            line.AppendLine("Blits    SDMA "+d.SdmaBlits+"    /    CPU "+d.CpuBlits+"    /    adapter restarts "+d.Recoveries);
            line.AppendLine("Copy batches    "+d.CopyBatches+"    /    total wait "+d.CopyWaitUs+" us    /    sleeps "+d.Sleeps+"    /    wakes "+d.Signals+"    /    timeouts "+d.Timeouts);
            if((d.Flags&32)!=0)line.AppendLine("SDMA frame copy closed after a fault. Save this report before returning to Stage 0.");
        }
        return line.ToString();
    }
    const string DriverColumns=",driver_abi,v_update_s,page_flips_s,sdma_wait_us,desktop_copy_mib_s,gfx_submits,sdma_submits,sdma_blits,cpu_blits,flip_skips,copy_timeouts,adapter_restarts";
    string DriverCsv(){
        // One sample per poll, never duplicate an adapter rate for every game frame.
        string row=","+(live.Version==0?"":live.Version.ToString(inv))+","+CsvValue(vblankRate)+","+CsvValue(flipRate)+","+CsvValue(waitUs)+","+CsvValue(desktopMiB);
        return row+((detail.Flags&4)!=0?String.Format(inv,",{0},{1},{2},{3},{4},{5},{6}",detail.GfxSubmits,detail.SdmaSubmits,detail.SdmaBlits,
            detail.CpuBlits,detail.FlipSkips,detail.Timeouts,detail.Recoveries):",,,,,,,");
    }
    static string CsvValue(double value){return value<0?"":value.ToString("0.###",inv);}
}
