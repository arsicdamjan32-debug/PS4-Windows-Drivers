using System;
using System.IO;
using System.Threading;

internal static class MetricWriterChecks {
    sealed class SlowDisk:StringWriter {
        internal readonly ManualResetEvent Entered=new ManualResetEvent(false),Release=new ManualResetEvent(false);
        public override void Write(char[] buffer,int offset,int count){
            Entered.Set();if(!Release.WaitOne(5000))throw new IOException("Test write stalled");
            base.Write(buffer,offset,count);
        }
    }
    internal static void Run(Action<bool,string> check){
        var sink=new StringWriter();var writer=new MetricWriter(()=>sink);
        writer.WriteLine("header");var sample="row".ToCharArray();writer.Write(sample,0,3);sample[0]='x';
        writer.Flush();writer.Dispose();writer.Dispose();
        check(writer.Wait(2000) && sink.ToString()=="header\r\nrow" && writer.Failure==null && writer.Dropped==0,"CSV writer copies reused frame buffers and drains on close");
        var fake=new SlowDisk();
        using(fake.Entered)using(fake.Release){
            writer=new MetricWriter(()=>fake);
            try{
                writer.WriteLine("first");writer.Flush();
                check(fake.Entered.WaitOne(2000),"Delayed CSV sink reached");
                var row=new char[128];for(int i=0;i<row.Length;i++)row[i]='x';
                for(int n=0;n<5000;n++)writer.Write(row,0,row.Length);
                writer.Dispose();check(writer.Dropped>0 && !writer.Wait(0),"A stalled disk cannot block the producer or grow the CSV queue");
            }finally{fake.Release.Set();}
            check(writer.Wait(2000) && writer.Failure==null && fake.ToString().Length==7+(5000-writer.Dropped)*128,"Report complete rows lost on queue exhaustion");
        }
        var denied=new MetricWriter(()=>{throw new IOException("Disk full");});
        denied.WriteLine("header");denied.Dispose();
        check(denied.Wait(2000) && denied.Failure!=null,"Surface CSV storage failure without throwing on the game sampler");
    }
}
