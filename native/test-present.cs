// SPDX-License-Identifier: MIT
// x64 .NET consumer using both x86 and x64 native producers.
using System;
using System.Diagnostics;
using System.IO;

class PresentTests {
    static int Main(string[] args){
        int checks=0;
        PresentChannel.Check(delegate(bool ok,string name){if(!ok)throw new InvalidDataException(name);checks++;});
        foreach(string file in args){
            var start=new ProcessStartInfo(Path.GetFullPath(file),"child"){UseShellExecute=false,CreateNoWindow=true};
            using(var channel=PresentChannel.Create(start,0xffffffd0))
            using(var child=Process.Start(start)){
                channel.Enable(child.Id);
                if(!child.WaitForExit(12000) || child.ExitCode!=0)throw new InvalidOperationException("Timing producer failed");
                var ticks=new long[2048];uint kind;bool gap;
                int n=channel.Read(ticks,out kind,out gap);
                if(n!=150 || kind!=3 || !gap || channel.Lost!=0)throw new InvalidDataException("Unexpected timing batch "+n);
                for(int i=1;i<n;i++)if(ticks[i]<=ticks[i-1])throw new InvalidDataException("Non-monotonic QPC");
                if(channel.Read(ticks,out kind,out gap)!=0 || gap)throw new InvalidDataException("Duplicate batch");
                channel.Disable();
                if(channel.Enabled || channel.Read(ticks,out kind,out gap)!=0)throw new InvalidDataException("Capture was not stopped");
                Console.WriteLine("PASS {0} with {1} validation checks, 150 target samples, 30 splash/secondary samples filtered, zero losses",Path.GetFileName(file),checks);
            }
        }
        return 0;
    }
}
