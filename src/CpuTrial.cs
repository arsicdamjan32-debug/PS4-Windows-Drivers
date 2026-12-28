using System;
using System.IO;
using System.Globalization;

// UI-thread consumer of the panel's existing QPC stream. No per-present
// allocations or worker thread. Sort only once, after the timed section.
internal sealed partial class CpuTrial {
    internal const int Capacity=8192;
    internal readonly long Hz,Start;
    internal readonly int Target,Seconds;
    internal long End;
    internal uint Source;
    internal ulong ProviderLost;
    internal int Count,Over,Twice,Thrice,Streak,Gaps,Lost,Marks,Samples;
    internal double Fps,Median,P95,P99,Max,Coverage,Low,VeryLow;
    internal string Problem="";
    internal double GameCpu=-1,PanelCpu=-1;
    readonly long[] stamps,interval,markers=new long[16];
    readonly uint[] sources;
    struct SamplePoint {internal long Stamp,Game,Panel; internal int System,Hot;}
    readonly SamplePoint[] points;
    long last,elapsed,latest=-1;
    int streak,worst;
    bool closed,mixed;

    internal CpuTrial(long hz,int target,long start,int seconds=20){
        if(hz<=0 || target<=0 || start<0 || (seconds!=20 && seconds!=60 && seconds!=180))throw new ArgumentOutOfRangeException();
        Hz=hz;Target=target;Start=start;last=-1;Seconds=seconds;
        int limit=FrameLimit(seconds);
        stamps=new long[limit];interval=new long[limit];sources=new uint[limit];points=new SamplePoint[seconds+12];
    }
    internal void Gap(ulong discarded=0){
        // A provider can reset when it first opens before recording begins.
        if(closed || (last<0 && discarded==0))return;
        ProviderLost+=discarded;
        last=-1;streak=0;Gaps++;
    }
    internal void Frame(long tick,uint source){
        if(closed || tick<Start)return;
        if(source==0 || source>7){Gap();return;}
        if(tick<=latest){Gap();return;}
        latest=tick;
        if(source==7 || (Source!=0 && source!=Source))mixed=true;
        if(last>=0 && source!=Source)Gap();
        Source=source;
        if(last>=0){
            if(Count==interval.Length){Lost++;return;}
            long dt=tick-last;
            stamps[Count]=tick;interval[Count]=dt;sources[Count]=source;
            if(dt>interval[worst])worst=Count;
            Count++;elapsed+=dt;
            double budgets=dt*(double)Target/Hz;
            if(budgets>1){Over++;Streak=Math.Max(Streak,++streak);}else streak=0;
            if(budgets>2)Twice++;
            if(budgets>3)Thrice++;
        }
        last=tick;
    }
    internal bool Mark(long tick){
        if(closed || Marks==markers.Length || tick<Start || (Marks>0 && tick<=markers[Marks-1]))return false;
        markers[Marks++]=tick;return true;
    }
    internal static double Processors(long first,long next,long ticks,long hz){
        return first<0 || next<first || ticks<=0 || hz<=0 ? -1 : (next-first)*(double)hz/(ticks*(double)TimeSpan.TicksPerSecond);
    }
    internal void Sample(long tick,long game,long panel,int system,int hot){
        if(closed || Samples==points.Length || tick<Start || (Samples>0 && tick<=points[Samples-1].Stamp))return;
        points[Samples++]=new SamplePoint{Stamp=tick,Game=game,Panel=panel,System=system,Hot=hot};
        long delta=tick-points[0].Stamp;
        GameCpu=Processors(points[0].Game,game,delta,Hz);
        PanelCpu=Processors(points[0].Panel,panel,delta,Hz);
    }
    internal void Complete(long end,string reason=""){
        if(closed)return;
        closed=true;End=end;
        // A one-second Windows timer can wake after the frame deadline. Never
        // charge the extra time to this run or its final comparison window.
        while(Samples>0 && points[Samples-1].Stamp>end)Samples--;
        while(Marks>0 && markers[Marks-1]>end)Marks--;
        GameCpu=PanelCpu=-1;
        if(Samples>1){
            var a=points[0];var b=points[Samples-1];
            GameCpu=Processors(a.Game,b.Game,b.Stamp-a.Stamp,Hz);
            PanelCpu=Processors(a.Panel,b.Panel,b.Stamp-a.Stamp,Hz);
        }
        if(end>Start)Coverage=elapsed/(double)(end-Start);
        if(mixed)Source=7;
        if(Count>0 && !mixed){
            Fps=Count*(double)Hz/elapsed;
            var order=new long[Count];Array.Copy(interval,order,Count);Array.Sort(order);
            Median=(order[(Count-1)/2]+(double)order[Count/2])*500/Hz;
            if(Count>=20)P95=order[Count-1-Count/20]*1000.0/Hz;
            if(Count>=100)P99=order[Count-1-Count/100]*1000.0/Hz;
            Low=TailRate(order,100);VeryLow=TailRate(order,1000);
            Max=order[Count-1]*1000.0/Hz;
        }
        Problem=reason!=""?reason:Lost>0?"Frame buffer full":mixed?"Mixed timing sources":Gaps>0?"Timing discontinuity":
            Count==0?"No complete timing interval":Count<100?"Under 100 intervals":
            Coverage<0.90 || Coverage>1 || last>end?"Incomplete timing coverage":"";
    }
    internal static string Compare(CpuTrial a,CpuTrial b){
        if(a==null || b==null || a.Imported || b.Imported || !a.closed || !b.closed || a.Seconds!=b.Seconds || a.Problem!="" || b.Problem!="" || a.Source!=b.Source || a.Target!=b.Target)
            return "Repeat both runs with consistent timing.";
        double throughput=b.Fps/a.Fps,tail=b.P99/a.P99,median=b.Median/a.Median;
        // A descriptive deadband, not a statistical test or a causal claim.
        bool faster=throughput>1.03 || median<0.97 || tail<0.97;
        bool slower=throughput<0.97 || median>1.03 || tail>1.03;
        string note=faster && slower?"mixed tradeoff":faster || slower?"repeat to confirm":"inconclusive";
        return String.Format("B vs A    Rate {0:+0.0%;-0.0%;0%}    Median {1:+0.0%;-0.0%;0%}    P99 {2:+0.0%;-0.0%;0%}    /    {3}",throughput-1,median-1,tail-1,note);
    }
    string Ms(int index){return index<0 || index>=Count?"-":(interval[index]*1000.0/Hz).ToString("0.0");}
    bool Adjacent(int index){return index>0 && index<Count && sources[index]==sources[index-1] && stamps[index]-interval[index]==stamps[index-1];}
    int At(long marker){
        for(int i=0;i<Count;i++)if(stamps[i]>=marker && stamps[i]-interval[i]<=marker)return i;
        return -1;
    }
    string Neighbors(int i){
        return (Adjacent(i)?Ms(i-1):"-")+"   ["+Ms(i)+"]   "+(Adjacent(i+1)?Ms(i+1):"-")+" ms";
    }
    internal string Around(bool marker){
        if(Count==0)return "No intervals recorded.";
        int i=worst;
        if(marker){
            if(Marks==0)return "No slowdown markers.";
            i=At(markers[Marks-1]);
            if(i<0)return "Last marker is outside the timed intervals.";
        }
        return (marker?"Last marker":"Longest interval")+"    "+((stamps[i]-Start)/(double)Hz).ToString("0.00")+" s    /    "+Neighbors(i);
    }
    static string Load(int n){return n<0 || n>100?"unavailable":n+"%";}
    string Evidence(long tick,int index){
        string timing=index<0?"No interval covers this time.":"Interval "+(index+1)+"    /    "+Neighbors(index);
        for(int i=1;i<Samples;i++){
            var before=points[i-1];var after=points[i];
            if(before.Stamp>tick || tick>after.Stamp)continue;
            long elapsedTicks=after.Stamp-before.Stamp;
            double game=Processors(before.Game,after.Game,elapsedTicks,Hz);
            double panel=Processors(before.Panel,after.Panel,elapsedTicks,Hz);
            return timing+"\n"+String.Format("{0:0.00} s sample    /    System {1}    /    Busiest CPU {2}\nGame {3}    /    Panel {4}",elapsedTicks/(double)Hz,
                Load(after.System),Load(after.Hot),game<0?"unavailable":game.ToString("0.00")+" CPUs",panel<0?"unavailable":panel.ToString("0.000")+" CPUs");
        }
        return timing+"\nNo CPU interval covers this time.";
    }
    // Build the text only on demand. Match markers to bracketing samples,
    // never to the nearest surviving frame on the far side of a loss gap.
    internal string Inspect(){
        var report=new System.Text.StringBuilder();
        report.AppendLine(Problem.Length>0?"Partial coverage    /    "+Problem:"Recording complete");
        report.AppendLine("Previous, [selected] and next present intervals are shown in milliseconds. The one-second CPU samples include other system work and cannot establish a frame's cause.");
        if(Count>0){
            report.AppendLine().AppendLine(Around(false));
            report.AppendLine(Evidence(stamps[worst],worst));
        }
        for(int n=0;n<Marks;n++){
            report.AppendLine().AppendLine("Marker "+(n+1)+"    /    "+((markers[n]-Start)/(double)Hz).ToString("0.00")+" s");
            report.AppendLine(Evidence(markers[n],At(markers[n])));
        }
        if(Marks==0)report.AppendLine("No user markers in this run.");
        return report.ToString();
    }
    internal void Export(TextWriter output){
        output.WriteLine(CsvHeader);
        output.WriteLine("start,"+Start+","+Hz+","+Target+",,,,,,,,,,v1-"+Seconds);
        for(int i=0;i<Count;i++)output.WriteLine(String.Format(CultureInfo.InvariantCulture,"frame,{0},{1},{2},{3},{4},,,,,,,,",stamps[i],Hz,Target,sources[i],interval[i]));
        for(int i=0;i<Samples;i++){
            var p=points[i];
            output.WriteLine(String.Format(CultureInfo.InvariantCulture,"cpu,{0},{1},{2},,,{3},{4},{5},{6},,,,",p.Stamp,Hz,Target,p.Game,p.Panel,p.System,p.Hot));
        }
        for(int i=0;i<Marks;i++)output.WriteLine("marker,"+markers[i]+","+Hz+","+Target+",,,,,,,,,,");
        output.WriteLine("end,"+End+","+Hz+","+Target+",,,,,,,"+Gaps+","+Lost+","+ProviderLost+","+(Problem==""?"Complete":Problem));
    }
}
