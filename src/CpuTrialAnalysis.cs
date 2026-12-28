using System;

internal sealed partial class CpuTrial {
    // Hard bounds also apply to replay. Even a fast source cannot grow a
    // capture queue while the game runs. Long tests allocate only on request.
    static int FrameLimit(int seconds){return seconds==20?Capacity:seconds==60?24576:65536;}
    internal static int StorageKb(int seconds){return (FrameLimit(seconds)*20+(seconds+12)*32+1023)/1024;}
    double TailRate(long[] order,int divisor){
        if(order.Length<divisor)return 0;
        int n=(order.Length+divisor-1)/divisor;
        long sum=0;for(int i=0;i<n;i++)sum+=order[order.Length-i-1];
        return n*(double)Hz/sum;
    }
    internal int WorstIndex {get{return Count==0?-1:worst;}}
    internal int MarkerIndex(int index){return index>=0 && index<Marks?At(markers[index]):-1;}
    internal long FrameTime(int i){return stamps[i];}
    internal double FrameMs(int i){return interval[i]*1000.0/Hz;}
    internal string Detail(int index){
        if(index<0 || index>=Count)return "No interval selected.";
        return Evidence(stamps[index],index);
    }
    internal struct SpanResult {
        internal int Count,Missed;
        internal double Fps,Coverage,P99,Max,CpuMs;
    }
    // CPU time per present is the mean over complete CPU periods only.
    // Never interpolate a one-second CPU measurement onto an individual frame.
    double Cost(long start,long end){
        int first=0,lastSample=Samples-1;
        while(first<Samples && points[first].Stamp<start)first++;
        while(lastSample>=0 && points[lastSample].Stamp>end)lastSample--;
        if(lastSample<=first)return -1;
        for(int i=first;i<=lastSample;i++)if(points[i].Game<0 || (i>first &&
            (points[i].Game<points[i-1].Game || points[i].Stamp-points[i-1].Stamp>2.0*Hz)))return -1;
        var low=points[first];var high=points[lastSample];
        if((high.Stamp-low.Stamp)<(end-start)*0.75)return -1;
        int count=0;
        for(int i=0;i<Count;i++)if(stamps[i]>low.Stamp && stamps[i]<=high.Stamp)count++;
        return count==0?-1:(high.Game-low.Game)/(double)TimeSpan.TicksPerMillisecond/count;
    }
    internal SpanResult[] Windows(){
        if(!closed || Problem!="" || End<=Start || End-Start<3)return new SpanResult[0];
        var windows=new SpanResult[3];
        long width=(End-Start)/3;
        var sorted=new long[Count];
        for(int part=0;part<3;part++){
            // Equal duration. Exclude intervals crossing a boundary entirely.
            long start=Start+part*width,end=start+width,sum=0;
            var result=new SpanResult{CpuMs=-1};
            for(int i=0;i<Count;i++){
                if(stamps[i]-interval[i]<start || stamps[i]>end)continue;
                long dt=interval[i];sum+=dt;
                sorted[result.Count++]=dt;
                if(dt*(double)Target>Hz)result.Missed++;
            }
            result.Coverage=sum/(double)width;
            if(result.Count>0){
                Array.Sort(sorted,0,result.Count);
                result.Fps=result.Count*(double)Hz/sum;
                result.Max=sorted[result.Count-1]*1000.0/Hz;
                if(result.Count>=100)result.P99=sorted[result.Count-1-result.Count/100]*1000.0/Hz;
                if(result.Coverage>=0.9)result.CpuMs=Cost(start,end);
            }
            windows[part]=result;
        }
        return windows;
    }
}
