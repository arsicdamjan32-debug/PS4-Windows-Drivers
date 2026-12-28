// Synthetic timing only. No game, performance session or system settings are touched.
using System;
using System.IO;

internal static class CpuTrialChecks {
    static CpuTrial RunOf(int frameMs,int count,int tail=0,int tailMs=0){
        var run=new CpuTrial(1000,60,1000);
        int t=1000;run.Frame(t,3);
        for(int i=0;i<count;i++)run.Frame(t+=i<count-tail?frameMs:tailMs,3);
        run.Complete(t);
        return run;
    }
    static void LongSession(Action<bool,string> check){
        var test=new CpuTrial(1000,60,0,180);test.Frame(0,1);
        for(int n=1;n<=12000;n++)test.Frame(n*10,1);
        for(int n=1;n<=3000;n++)test.Frame(120000+n*20,1);
        for(int n=0;n<=180;n++)test.Sample(n*1000,n*10000000L,n*100000L,25,75);
        test.Mark(120500);test.Complete(180000);
        var spans=test.Windows();
        check(test.Problem=="" && test.Count==15000 && test.Samples==181 && spans[0].Fps==100 && spans[1].Fps==100 && spans[2].Fps==50,
            "Extended recording compares equal early, middle and late windows without crossing boundaries");
        check(spans[0].P99==10 && spans[2].P99==20 && spans[2].Missed==3000 && spans[2].CpuMs==20 && spans[0].CpuMs==10,
            "Per-window deadline misses and CPU milliseconds per present use the covered time");
        check(test.Low==50 && test.VeryLow==50 && test.MarkerIndex(0)==12024 && test.MarkerIndex(1)==-1,"Extended low tails and marker selection");
        var mixed=RunOf(10,101,1,100);check(Math.Abs(mixed.Low-2000.0/110)<0.001 && mixed.VeryLow==0,"Trial and HUD use the same slowest-tail policy");
        var partial=new CpuTrial(1000,60,0,60);
        for(int n=0;n<=600;n++)partial.Frame(n*10,1);
        partial.Complete(6000,"Game ended");
        check(partial.Windows().Length==0 && CpuTrial.Compare(test,partial).Contains("Repeat"),"Partial recordings do not qualify as sustained performance");
        check(test.Detail(12024).Contains("Interval 12025") && test.Detail(-1).Contains("No interval"),"Cursor shows adjacent intervals only for valid indices");
        var data=new StringWriter();test.Export(data);
        var replay=CpuTrial.Replay(new StringReader(data.ToString()));
        check(replay.Imported && replay.Count==test.Count && replay.Fps==test.Fps && replay.Over==test.Over && replay.Samples==181 &&
            replay.MarkerIndex(0)==test.MarkerIndex(0) && replay.Windows()[2].CpuMs==20 && CpuTrial.Compare(replay,test).Contains("Repeat"),
            "Redacted CSV replays stats without promoting recorded evidence into a live comparison");
        string raw=data.ToString();
        foreach(var corrupt in new[]{raw.Substring(0,raw.LastIndexOf("end,")),raw.Replace("frame,10,1000,60,1,10,","frame,10,1000,60,1,11,"),
            raw.Replace("frame,20,1000,60,1,10,","frame,10,1000,60,1,10,"),raw.Replace("marker,120500,","marker,9999999,"),
            raw.Replace("Complete","=NOW()"),raw+"ignored",raw.Replace("frame,10,1000,60,1,10,","frame,10,99,60,1,10,")}){
            bool blocked=false;try{CpuTrial.Replay(new StringReader(corrupt));}catch(InvalidDataException){blocked=true;}
            check(blocked,"Reject malformed, inconsistent or truncated offline CPU data");
        }
    }
    internal static void Run(Action<bool,string> check){
        var a=new CpuTrial(1000,60,1000);
        a.Frame(999,3);a.Frame(1000,3);a.Complete(1001);
        check(a.Count==0 && a.Fps==0 && a.Problem!="","One timestamp supplies no interval");
        a=new CpuTrial(1000,60,1000);
        a.Frame(1000,3);a.Frame(1010,3);a.Frame(1030,3);a.Frame(1060,3);a.Complete(1060);
        check(a.Count==3 && a.Fps==50 && a.Median==20 && a.P95==0 && a.P99==0,"Time-weighted throughput and short-run percentile suppression");
        a=new CpuTrial(1000,60,1000);
        for(int i=0;i<=95;i++)a.Frame(1000+i*10,5);
        for(int i=1;i<=4;i++)a.Frame(1950+i*20,5);
        a.Frame(2130,5);a.Complete(2130);
        check(a.Count==100 && a.P95==10 && a.P99==20 && a.Max==100 && Math.Abs(a.Fps-88.495575)<0.001,"Nearest-rank tails preserve isolated stall");
        check(a.Over==5 && a.Streak==5 && a.Twice==1 && a.Thrice==1,"Strict deadline misses and longest streak");
        a=new CpuTrial(6000,60,1000);a.Frame(1000,3);a.Frame(1100,3);a.Frame(1200,3);
        a.Gap();a.Frame(4200,3);a.Frame(4300,3);a.Complete(4300);
        check(a.Count==3 && a.Over==0 && a.Gaps==1 && a.Coverage<0.1 && a.Problem!="","Ignore loss gap and accept exact deadline");
        a=new CpuTrial(1000,60,1000);a.Frame(1000,3);a.Frame(1100,3);a.Frame(1100,3);a.Frame(1110,3);
        a.Frame(1109,3);a.Frame(1120,3);a.Frame(6000,3);a.Complete(6000);
        check(a.Gaps>0 && a.Max==4880 && a.Problem!="","Detect duplicate and out-of-order stamps but preserve continuous long stalls");
        a=new CpuTrial(1000,60,1000);a.Frame(1000,3);a.Frame(1010,3);a.Frame(1011,5);a.Frame(1031,5);a.Complete(1031);
        check(a.Count==2 && a.Gaps==1 && a.Problem!="" && a.Fps==0 && a.Median==0,"Never join different present sources");
        a=new CpuTrial(1000,60,0);a.Frame(0,3);a.Frame(10,3);a.Frame(30,3);a.Frame(60,3);a.Complete(60);
        check(a.Count==3 && a.Fps==50 && a.Median==20 && a.Coverage==1,"Time zero can be a valid first timestamp");
        var baseline=RunOf(16,100);var candidate=RunOf(12,100,2,80);
        check(candidate.Fps>baseline.Fps && candidate.P99>baseline.P99 && CpuTrial.Compare(baseline,candidate).Contains("tradeoff"),"Faster mean with worse P99 is mixed");
        check(CpuTrial.Compare(baseline,RunOf(16,100)).Contains("inconclusive"),"Equal pairs stay inconclusive");
        check(CpuTrial.Compare(baseline,a).Contains("Repeat"),"Reject incomplete comparison");
        check(Math.Abs(CpuTrial.Processors(0,20000000,1000,1000)-2)<0.001 && CpuTrial.Processors(10,0,1000,1000)<0 && CpuTrial.Processors(0,1,0,1000)<0,"Normalize game CPU time and reject rollbacks");
        a=new CpuTrial(1000,60,1000);for(int i=0;i<50000;i++)a.Frame(1000+i,5);
        a.Mark(1200);a.Complete(51000);
        check(a.Count==CpuTrial.Capacity && a.Problem!="" && a.Lost>0,"Bound overfull capture and reject comparisons");
        var text=new StringWriter();a.Export(text);
        check(text.ToString().Contains("marker,1200,") && text.ToString().Contains("frame,1001,1000"),"Raw export retains markers and QPC");
        a=new CpuTrial(1000,60,1000);
        a.Sample(1000,10,100,-1,60);a.Sample(2000,20000010,500100,34,80);
        check(a.Samples==2 && a.GameCpu==2 && Math.Abs(a.PanelCpu-0.05)<0.0001,"Separate game and panel CPU costs");
        check(a.Mark(1500) && !a.Mark(1499),"Reject marker timestamps out of order");
        a.Complete(2100,"Game ended");a.Frame(2200,1);a.Sample(2200,0,0,0,0);a.Complete(2300);
        check(!a.Mark(2100) && a.Samples==2 && a.Count==0 && a.End==2100 && a.Problem=="Game ended","Preserve partial CPU-only runs after cancellation or exit");
        text=new StringWriter();a.Export(text);
        string[] records=text.ToString().Trim().Split('\n');
        bool valid=records.Length==6;
        foreach(var line in records)valid&=line.Split(',').Length==records[0].Split(',').Length;
        check(valid && text.ToString().Contains("Game ended") && text.ToString().Contains("cpu,2000,1000,60,,,20000010,500100,34,80"),"CSV contains cancellation status and raw samples in stable columns");
        a=new CpuTrial(1000,60,1000);
        for(int i=0;i<=100;i++)a.Frame(1000+i*15,7);
        a.Complete(2500);check(a.Problem!="" && a.Fps==0 && a.Median==0,"Mixed providers cannot qualify as a matched run");
        a=new CpuTrial(1000,60,1000);
        for(int i=0;i<=100;i++)a.Frame(1000+i*15,1);
        a.Complete(3000);check(a.Problem!="","Sparse coverage cannot qualify as a matched run");
        a=new CpuTrial(1000,60,1000);a.Frame(1000,1);a.Frame(1010,1);a.Gap();a.Frame(1020,1);a.Frame(1050,1);a.Mark(1015);a.Complete(1050);
        check(a.Around(true).Contains("outside"),"Markers inside gaps do not attach to an unrelated interval");
        a=new CpuTrial(1000,60,1000);
        for(int i=0;i<=30;i++)a.Frame(1000+i*10,5);
        a.Frame(1400,5);a.Frame(1410,5);a.Mark(1410);a.Sample(1000,10,10,12,16);a.Sample(1500,5000010,50010,50,72);a.Complete(1500);
        string inspect=a.Inspect();
        check(inspect.Contains("Interval 31") && inspect.Contains("Marker 1") && inspect.Contains("72%") && inspect.Contains("one-second"),"Tie longest interval and user marker to coarse CPU evidence");
        a=new CpuTrial(1000,60,1000);a.Frame(1000,5);a.Frame(1020,5);a.Gap();a.Frame(1800,5);a.Frame(1820,5);a.Complete(1820);
        check(a.Around(false).EndsWith("]   - ms"),"Do not show neighboring frames across a lost sequence");
        a=new CpuTrial(1000,60,0);a.Gap(9);
        for(int i=0;i<=100;i++)a.Frame(i*15,1);
        a.Gap(3);a.Complete(1500);text=new StringWriter();a.Export(text);
        check(a.Problem!="" && a.ProviderLost==12 && a.Gaps==2 && text.ToString().Contains(",2,0,12,Timing discontinuity"),"Keep provider discard counts separate from local buffer overflow");
        a=new CpuTrial(1000,60,0);a.Frame(0,3);a.Frame(20,3);a.Sample(0,0,0,20,32);
        a.Sample(1000,10000000,0,20,32);a.Sample(2100,42000000,0,20,32);a.Complete(2000);
        check(a.GameCpu==1 && a.Samples==2,"Late timer callbacks cannot bias CPU cost beyond the recording end");
        LongSession(check);
        a=new CpuTrial(1000,60,0);
        for(int i=1;i<=16;i++)check(a.Mark(i*5),"Capture marker "+i);
        check(!a.Mark(120) && a.Marks==16,"Bound hotkey markers");
    }
}
