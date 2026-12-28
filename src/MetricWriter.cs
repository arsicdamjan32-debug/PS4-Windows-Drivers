using System;
using System.IO;
using System.Text;
using System.Threading;

// Single UI producer, one optional worker per active CSV. A slow file system
// never holds the queue lock. Admit a complete row or count it as discarded.
internal sealed class MetricWriter:TextWriter {
    const int Batch=8192;
    readonly object gate=new object();
    readonly char[] queue=new char[131072];
    readonly Func<TextWriter> open;
    readonly Thread worker;
    int head,used;
    bool closing,flush;
    long dropped;
    Exception failure;
    public override Encoding Encoding {get{return Encoding.ASCII;}}
    internal long Dropped {get{lock(gate)return dropped;}}
    internal Exception Failure {get{lock(gate)return failure;}}
    internal bool Wait(int ms){return worker.Join(ms);}
    internal MetricWriter(Func<TextWriter> create){
        open=create;worker=new Thread(Drain){IsBackground=true,Name="Liverpool CSV"};worker.Start();
    }
    void Drain(){
        try{
            using(var file=open()){
                var block=new char[Batch];
                for(;;){
                    int count;bool sync;
                    lock(gate){
                        while(!closing && !flush && used<Batch)Monitor.Wait(gate);
                        if(closing && used==0)break;
                        count=Math.Min(Batch,used);int first=Math.Min(queue.Length-head,count);
                        Array.Copy(queue,head,block,0,first);
                        if(first<count)Array.Copy(queue,0,block,first,count-first);
                        head=(head+count)%queue.Length;used-=count;
                        sync=flush && used==0;if(sync)flush=false;
                    }
                    if(count>0)file.Write(block,0,count);
                    if(sync)file.Flush();
                }
            }
        }catch(Exception ex){lock(gate){failure=ex;closing=true;}}
    }
    void Enqueue(char[] row,int offset,int count,string line){
        lock(gate){
            int length=line==null?count:count+2;
            if(closing || length>queue.Length-used){dropped++;return;}
            int tail=(head+used)%queue.Length,first=Math.Min(queue.Length-tail,count);
            if(line==null){
                Array.Copy(row,offset,queue,tail,first);
                if(first<count)Array.Copy(row,offset+first,queue,0,count-first);
            }else{
                line.CopyTo(0,queue,tail,first);
                if(first<count)line.CopyTo(first,queue,0,count-first);
                queue[(tail+count)%queue.Length]='\r';queue[(tail+count+1)%queue.Length]='\n';
            }
            used+=length;
            if(used>=Batch && used-length<Batch)Monitor.Pulse(gate);
        }
    }
    public override void Write(char[] row,int offset,int count){Enqueue(row,offset,count,null);}
    public override void WriteLine(string line){Enqueue(null,0,line.Length,line);}
    public override void Flush(){lock(gate){flush=true;Monitor.Pulse(gate);}}
    protected override void Dispose(bool disposing){
        if(disposing)lock(gate){closing=true;Monitor.Pulse(gate);}
        base.Dispose(disposing);
    }
}
