using System;
using System.Collections.Generic;

partial class Dashboard {
    // Store just the execution-speed bits. Unrelated policy changes, including
    // timer-resolution flags, must survive both application and restoration.
    static uint ExecutionBits(CpuPower p){return (p.Control&executionSpeed)|((p.State&executionSpeed)<<1);}
    static CpuPower ExecutionPolicy(CpuPower p,uint bits){
        p.Control=(p.Control&~executionSpeed)|(bits&executionSpeed);
        p.State=(p.State&~executionSpeed)|((bits>>1)&executionSpeed);
        return p;
    }
    sealed class ChildCpuChanges {
        readonly Func<bool> sameProcess;
        sealed class Entry {
            internal string Name,Summary;
            internal bool Done;
            internal Action<CpuResult> Undo;
        }
        readonly List<Entry> undo=new List<Entry>(4);
        internal ChildCpuChanges(Func<bool> current){sameProcess=current;}
        internal int Pending {get{return undo.Count;}}
        internal string[] Names {get{return undo.ConvertAll(row=>row.Name).ToArray();}}
        internal string Ledger {get{return String.Join(Environment.NewLine,undo.ConvertAll(row=>row.Summary).ToArray());}}
        static string Value<T>(string name,T data){
            if(name=="Affinity" && data is ulong)return "CPUs "+CpuList((ulong)(object)data);
            if(name=="Execution speed" && data is uint){
                uint bits=(uint)(object)data;
                return (bits&1)==0?"Windows policy":(bits&2)==0?"High QoS":"Eco QoS";
            }
            return Convert.ToString(data,System.Globalization.CultureInfo.InvariantCulture);
        }
        internal void Apply<T>(CpuResult result,string name,Func<T> read,Action<T> write,Func<T,T> target){
            if(result.Failed!=0)return;
            string detail="";
            result.Inspect(name,delegate{
                if(!sameProcess())return "child exited or changed";
                T original=read(),requested=target(original);
                var equal=EqualityComparer<T>.Default;
                detail="Before "+Value(name,original)+"    /    Requested "+Value(name,requested);
                if(equal.Equals(original,requested)){detail+="    /    Already active";return null;}
                if(!sameProcess() || !equal.Equals(read(),original))return "baseline changed";
                write(requested);
                // Persist the inverse in memory before readback. Failed reads or
                // denied writes stay retryable only while this child is alive.
                var step=new Entry{Name=name,Summary=DateTime.Now.ToString("HH:mm:ss")+"    "+name+"    /    "+detail};
                step.Undo=report=>report.Inspect("Restore "+name,delegate{
                    if(!sameProcess()){step.Done=true;return "child exited or changed";}
                    T observed=read();
                    if(equal.Equals(observed,original)){step.Done=true;return null;}
                    if(!equal.Equals(observed,requested)){step.Done=true;return "kept external change";}
                    if(!sameProcess()){step.Done=true;return "child exited or changed";}
                    if(!equal.Equals(read(),requested)){step.Done=true;return "kept external change";}
                    write(original);
                    if(!sameProcess()){step.Done=true;return "child exited or changed";}
                    step.Done=equal.Equals(read(),original);
                    return step.Done?null:"restore incomplete";
                });
                undo.Add(step);
                if(!sameProcess())return "child exited or changed";
                T actual=read();
                string observedValue="    /    Read back "+Value(name,actual);
                detail+=observedValue;step.Summary+=observedValue;
                return equal.Equals(actual,requested)?null:"requested value unconfirmed";
            });
            if(detail.Length!=0)result.Note(detail);
        }
        internal void Restore(CpuResult result,string only=null){
            var report=new CpuResult();
            for(int i=undo.Count-1;i>=0;i--){
                var step=undo[i];
                if(only!=null && step.Name!=only)continue;
                step.Undo(report);
                if(step.Done)undo.RemoveAt(i);
            }
            result.RecordRestore(report);
        }
    }
}
