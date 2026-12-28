using System;
using System.Globalization;
using System.IO;

internal sealed partial class CpuTrial {
    const string CsvHeader="kind,qpc,qpc_hz,target_hz,source,interval_ticks,game_cpu_100ns,panel_cpu_100ns,system_pct,hottest_logical_pct,gaps,overflow,provider_discarded,status";
    internal bool Imported {get;private set;}
    internal const int MaxReplayBytes=8*1024*1024;
    static void Require(bool ok){if(!ok)throw new InvalidDataException("Incomplete or invalid Liverpool CPU recording.");}
    static long Number(string text,long min,long max){
        long x;
        Require(Int64.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out x) && x>=min && x<=max);
        return x;
    }
    static void Blank(string[] fields,int begin,int end){for(int i=begin;i<=end;i++)Require(fields[i].Length==0);}
    // Only the panel's own bounded numeric format is accepted. No live
    // Dashboard state, profile, device or command is available to this parser.
    internal static CpuTrial Replay(TextReader file){
        Require(file.ReadLine()==CsvHeader);
        CpuTrial run=null;int phase=0;long frameEnd=-1,limit=0;int rows=0;
        string line;
        while((line=file.ReadLine())!=null){
            Require(line.Length<=256 && ++rows<=66000);
            var fields=line.Split(',');Require(fields.Length==14);
            long tick=Number(fields[1],0,long.MaxValue),hz=Number(fields[2],1,10000000000L);
            int target=(int)Number(fields[3],1,1000);
            if(run==null){
                Require(fields[0]=="start" && (target==30 || target==60 || target==120));Blank(fields,4,12);
                int seconds=fields[13]=="v1-20"?20:fields[13]=="v1-60"?60:fields[13]=="v1-180"?180:0;
                Require(seconds!=0 && tick<=long.MaxValue-hz*seconds);
                run=new CpuTrial(hz,target,tick,seconds){Imported=true};limit=tick+seconds*hz;
                continue;
            }
            Require(hz==run.Hz && target==run.Target && tick>=run.Start && tick<=limit);
            if(fields[0]=="frame"){
                Require(phase==0 && run.Count<run.interval.Length);
                uint source=(uint)Number(fields[4],1,7);
                long length=Number(fields[5],1,tick-run.Start);Blank(fields,6,13);
                long previous=tick-length;Require(previous>=frameEnd);
                if(previous!=frameEnd || source!=run.Source){
                    if(frameEnd>=0){run.Gap();Require(previous>frameEnd);}
                    run.Frame(previous,source);
                }
                run.Frame(tick,source);frameEnd=tick;
            }else if(fields[0]=="cpu"){
                Require(phase<=1 && run.Samples<run.points.Length && (run.Samples==0 || tick>run.points[run.Samples-1].Stamp));phase=1;
                Blank(fields,4,5);Blank(fields,10,13);
                run.Sample(tick,Number(fields[6],-1,long.MaxValue),Number(fields[7],-1,long.MaxValue),
                    (int)Number(fields[8],-1,100),(int)Number(fields[9],-1,100));
            }else if(fields[0]=="marker"){
                Blank(fields,4,13);phase=2;Require(run.Mark(tick));
            }else{
                Require(fields[0]=="end" && file.ReadLine()==null && tick>=frameEnd && (run.Marks==0 || run.markers[run.Marks-1]<=tick)
                    && (run.Samples==0 || run.points[run.Samples-1].Stamp<=tick));Blank(fields,4,9);
                run.Gaps=(int)Number(fields[10],run.Gaps,int.MaxValue);run.Lost=(int)Number(fields[11],0,int.MaxValue);
                ulong discarded;Require(UInt64.TryParse(fields[12],NumberStyles.None,CultureInfo.InvariantCulture,out discarded));run.ProviderLost=discarded;
                string status=fields[13];Require(status.Length>0 && status.Length<=96 && status[0]>='A' && status[0]<='Z');
                foreach(char ch in status)Require((ch>='a' && ch<='z') || (ch>='A' && ch<='Z') || (ch>='0' && ch<='9') || " ()-".IndexOf(ch)>=0);
                if(status=="Mixed timing sources")run.mixed=true;
                run.Complete(tick,status=="Complete"?"":status);
                if(status=="Complete")Require(run.Problem=="" && discarded==0 && tick==limit);
                return run;
            }
        }
        throw new InvalidDataException("Missing end of Liverpool CPU recording.");
    }
}
