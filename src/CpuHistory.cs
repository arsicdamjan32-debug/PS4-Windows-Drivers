using System;
using System.Globalization;
using System.IO;

// One timestamp for a complete OS sample. Missing time is a discontinuity,
// never an idle period. The hot path only mutates preallocated arrays.
internal sealed class CpuHistory {
    internal struct Point {
        internal int Busy,User,Kernel;
        internal uint Mhz;
    }
    internal const int Capacity=60;
    internal readonly int Processors;
    internal readonly long Frequency;
    readonly long[] ticks=new long[Capacity];
    readonly Point[,] points;
    int head;
    internal int Size {get;private set;}
    internal CpuHistory(int processors,long frequency){
        if(processors<0 || processors>64 || frequency<=0)throw new ArgumentOutOfRangeException();
        Processors=processors;Frequency=frequency;points=new Point[Capacity,processors];
    }
    internal static Point Measure(CpuClocks.Times prior,CpuClocks.Times now,uint mhz,bool valid){
        var missing=new Point{Busy=-1,User=-1,Kernel=-1,Mhz=mhz};
        if(!valid || prior.Idle<0 || prior.Kernel<0 || prior.User<0 || now.Idle<prior.Idle || now.Kernel<prior.Kernel || now.User<prior.User)return missing;
        long idle=now.Idle-prior.Idle,kernel=now.Kernel-prior.Kernel,user=now.User-prior.User;
        long total=kernel+user;
        if(total<=0 || kernel<idle)return missing;
        return new Point{Busy=(int)Math.Round((total-idle)*100.0/total),User=(int)Math.Round(user*100.0/total),
            Kernel=(int)Math.Round((kernel-idle)*100.0/total),Mhz=mhz};
    }
    internal void Clear(){head=Size=0;}
    internal bool Begin(long tick){
        long last=Size==0?tick:Tick(Size-1);
        bool continuous=tick>last && tick-last<=3.0*Frequency;
        if(!continuous)Clear();
        ticks[head]=tick;
        for(int i=0;i<Processors;i++)points[head,i]=new Point{Busy=-1,User=-1,Kernel=-1};
        head=(head+1)%Capacity;Size=Math.Min(Capacity,Size+1);
        return continuous;
    }
    int Index(int index){
        if(index<0 || index>=Size)throw new ArgumentOutOfRangeException("index");
        return (head+Capacity-Size+index)%Capacity;
    }
    internal long Tick(int index){return ticks[Index(index)];}
    internal Point At(int index,int cpu){return points[Index(index),cpu];}
    internal void Set(int cpu,Point p){points[Index(Size-1),cpu]=p;}
    internal CpuHistory Freeze(){
        var copy=new CpuHistory(Processors,Frequency){head=head,Size=Size};
        Array.Copy(points,copy.points,points.Length);Array.Copy(ticks,copy.ticks,ticks.Length);
        return copy;
    }
    internal string Spread(int cpu){
        uint[] valid=new uint[Size];int n=0;
        for(int i=0;i<Size;i++){
            uint value=At(i,cpu).Mhz;
            if(value>0)valid[n++]=value;
        }
        if(n==0)return "Unavailable";
        Array.Sort(valid,0,n);
        double median=(valid[n/2]+valid[(n-1)/2])/2.0;
        return valid[0]+" / "+median.ToString("0.#")+" / "+valid[n-1]+" MHz";
    }
    internal void Export(TextWriter output){
        output.WriteLine("qpc,qpc_hz,logical_cpu,busy_pct,user_pct,kernel_busy_pct,os_mhz");
        for(int i=0;i<Size;i++)for(int j=0;j<Processors;j++){
            var p=At(i,j);
            output.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6}",
                Tick(i),Frequency,j,p.Busy,p.User,p.Kernel,p.Mhz==0?-1L:p.Mhz));
        }
    }
}
