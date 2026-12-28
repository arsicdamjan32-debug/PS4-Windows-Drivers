// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

// native/ps4_frame_channel.h. A random local section is created before the
// profiled child starts. Only the launcher publishes a PID and starts capture.
// Counters and measurements from the child are untrusted diagnostic data.
internal sealed class PresentChannel:IDisposable {
    internal const string Variable="PS4_PRESENT_CHANNEL";
    const int Capacity=2048,Size=64+Capacity*16;
    const uint Magic=0x3143504c;
    readonly long[] raw=new long[Capacity*2];
    readonly uint[] windows=new uint[16];
    readonly int[] counts=new int[16];
    MemoryMappedFile map;
    MemoryMappedViewAccessor view;
    uint consumed,dropped,stream;
    long since;
    int pid;
    internal bool Enabled {get;private set;}
    internal ulong Lost {get;private set;}
    internal uint Stream {get{return Enabled?stream:0;}}
    internal static PresentChannel Create(ProcessStartInfo game,uint initial=0){
        game.EnvironmentVariables.Remove(Variable);
        var c=new PresentChannel();
        try{
            string token=Guid.NewGuid().ToString("N");
            var access=new MemoryMappedFileSecurity();
            using(var user=WindowsIdentity.GetCurrent())
                access.AddAccessRule(new AccessRule<MemoryMappedFileRights>(user.User,MemoryMappedFileRights.FullControl,AccessControlType.Allow));
            c.map=MemoryMappedFile.CreateNew(@"Local\Liverpool.Present."+token,Size,MemoryMappedFileAccess.ReadWrite,
                MemoryMappedFileOptions.None,access,HandleInheritability.None);
            var a=c.view=c.map.CreateViewAccessor(0,Size,MemoryMappedFileAccess.ReadWrite);
            a.Write(4,1);a.Write(8,Size);a.Write(12,Capacity);
            a.Write(28,initial);a.Write(32,initial);a.Write(40,Stopwatch.Frequency);
            Thread.MemoryBarrier();a.Write(0,Magic);
            game.EnvironmentVariables[Variable]=token;
            return c;
        }catch(Exception){c.Dispose();return null;} // ETW remains available
    }
    internal void Enable(int child){
        if(child<=0 || view==null || Enabled)return;
        pid=child;since=Stopwatch.GetTimestamp();stream=0;
        consumed=view.ReadUInt32(28);dropped=view.ReadUInt32(36);
        view.Write(32,consumed);view.Write(16,pid);
        Thread.MemoryBarrier();view.Write(20,1);Enabled=true;
    }
    internal void Disable(){
        if(view==null)return;
        view.Write(20,0);Thread.MemoryBarrier();view.Write(16,0);Enabled=false;
    }
    public void Dispose(){
        Disable();
        if(view!=null){view.Dispose();view=null;}
        if(map!=null){map.Dispose();map=null;}
    }
    bool Header(){
        return view.ReadUInt32(0)==Magic && view.ReadInt32(4)==1 && view.ReadInt32(8)==Size &&
            view.ReadInt32(12)==Capacity && view.ReadInt32(16)==pid && view.ReadInt32(20)==1 &&
            view.ReadInt64(40)==Stopwatch.Frequency;
    }
    void Consume(uint end){
        Thread.MemoryBarrier();view.Write(32,end);consumed=end;
    }
    // Select the most active window in this batch. Keep an existing window on
    // a tie. Never join a splash interval to a frame on the game window.
    int Select(long[] ticks,int n,long now,out uint source,ref bool gap){
        source=0;int used=0,best=0;
        for(int i=0;i<n;i++){
            long time=raw[i*2],tag=raw[i*2+1];
            uint kind=(uint)tag,window=(uint)((ulong)tag>>32);
            if(time<since || time>now || kind<3 || kind>6 || window==0){gap=true;return 0;}
            int j=0;while(j<used && windows[j]!=window)j++;
            if(j==used){
                if(used==windows.Length){gap=true;return 0;}
                windows[j]=window;counts[j]=0;used++;
            }
            counts[j]++;
            if(counts[j]>counts[best] || (counts[j]==counts[best] && window==stream))best=j;
        }
        if(used==0)return 0;
        if(stream!=windows[best]){stream=windows[best];gap=true;}
        int count=0;
        for(int i=0;i<n;i++){
            long tag=raw[2*i+1];if((uint)((ulong)tag>>32)!=stream)continue;
            uint kind=(uint)tag;
            if(count>0 && ticks[count-1]>=raw[2*i]){gap=true;return 0;}
            if(source==0)source=kind;
            else if(source!=kind)source=7; // mixed transport on the same window
            ticks[count++]=raw[2*i];
        }
        return count;
    }
    internal int Read(long[] ticks,out uint source,out bool gap){
        gap=false;source=0;
        if(!Enabled || ticks==null || ticks.Length<Capacity)return 0;
        if(!Header()){Disable();gap=true;return 0;}
        uint end=view.ReadUInt32(28);Thread.MemoryBarrier();
        uint n=unchecked(end-consumed),lost=view.ReadUInt32(36);
        if(n>Capacity || lost!=dropped){
            // A missed frame is a discontinuity, never a multi-frame interval.
            Lost+=unchecked(lost-dropped)+ (ulong)n;dropped=lost;
            Consume(end);gap=true;stream=0;return 0;
        }
        if(n==0)return 0;
        int index=(int)(consumed%Capacity),first=Math.Min((int)n,Capacity-index);
        if(view.ReadArray<long>(64+16*index,raw,0,first*2)!=first*2 ||
           (n>first && view.ReadArray<long>(64,raw,first*2,((int)n-first)*2)!=((int)n-first)*2)){
            Disable();gap=true;return 0;
        }
        Consume(end);
        return Select(ticks,(int)n,Stopwatch.GetTimestamp(),out source,ref gap);
    }
    internal static void Check(Action<bool,string> check){
        var info=new ProcessStartInfo("test.exe"){UseShellExecute=false};
        using(var c=Create(info,0xfffffffeu)){
            check(c!=null && info.EnvironmentVariables[Variable].Length==32,"Create an isolated per-launch present channel");
            if(c==null)return;
            c.Enable(101);
            var v=c.view;uint source;bool gap;var ticks=new long[Capacity];
            for(int i=0;i<6;i++){
                int at=64+16*((Capacity-2+i)%Capacity);
                v.Write(at,c.since+i);v.Write(at+8,i==4?4:3);v.Write(at+12,i==0?123:456);
            }
            v.Write(28,4);Thread.SpinWait(100);
            int n=c.Read(ticks,out source,out gap);
            check(n==5 && ticks[0]==c.since+1 && ticks[4]==c.since+5 && source==7 && gap && v.ReadInt32(32)==4,"Ignore splash, flag mixed transport and consume across cursor wrap");
            check(c.Stream==456,"Expose the selected game window to paired runs");
            v.Write(28,5);v.Write(36,1);
            check(c.Read(ticks,out source,out gap)==0 && gap && c.Lost==2,"Discard a discontinuous presentation batch");
            check(c.Stream==0,"Clear the selected window on event loss");
            v.Write(28,Int32.MaxValue);
            check(c.Read(ticks,out source,out gap)==0 && gap,"Ignore oversized producer delta without indexing it");
            v.Write(4,2);
            check(c.Read(ticks,out source,out gap)==0 && gap && !c.Enabled && v.ReadInt32(16)==0,"Stop on channel ABI drift");
            var sample=new PresentChannel();sample.since=100;sample.raw[0]=100;sample.raw[1]=(1L<<32)|5;
            for(int i=0;i<4;i++){
                sample.raw[0]=i==0?99:i==1?201:100;
                sample.raw[1]=i==2?5:(1L<<32)|(i==3?8L:5L);gap=false;
                check(sample.Select(ticks,1,200,out source,ref gap)==0 && gap,"Reject invalid present record "+i);
            }
        }
    }
}
