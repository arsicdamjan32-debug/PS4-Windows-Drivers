using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

internal static class PowerChecks {
    // No real scheme writes in --self-test. Exercise the same Begin, Restore,
    // Recover and marker I/O that the launch path uses.
    sealed class Model : IPowerPlans {
        internal readonly Guid original=Guid.NewGuid(),copy=Guid.NewGuid(),other=Guid.NewGuid();
        internal Guid current;
        internal string label="Game plan";
        internal int actions,fail;
        internal bool exists=true,offline,loseAc,denyRestore,wrongRestore,denied,originalGone;
        internal int activated;
        internal readonly Dictionary<Guid,uint> settings=new Dictionary<Guid,uint>();
        internal Model(){current=original;settings[GamePower.Min]=95;settings[GamePower.Max]=100;settings[GamePower.Frequency]=0;}
        void Step(){if(++actions==fail)throw new IOException("Mock power API failure");}
        public bool OnAc(){Step();return !offline;}
        public Guid Active(){Step();return current;}
        public bool CanSwitch(){Step();return !denied;}
        public string Name(Guid id){
            Step();if(id==original && !originalGone)return "Original";
            if(id!=copy || !exists)throw new System.ComponentModel.Win32Exception(2);
            return label;
        }
        public uint Read(Guid id,Guid key){Step();return settings[key];}
        internal PowerChoice Choice(){return new PowerChoice(this,original,copy);}
        public void Activate(Guid id){
            Step();if(id==other || current==other)throw new Exception("Overrode a manual change");
            if(id==original && denyRestore)throw new System.ComponentModel.Win32Exception(5);
            activated++;current=id==original && wrongRestore?other:id;
            if(id==copy && loseAc)offline=true;
        }
        public void Remove(Guid id){Step();if(id!=copy || id==current || !exists)throw new Exception("Removed unrelated plan");exists=false;}
    }
    static bool Blocked(Action act){
        try{act();return false;}
        catch(IOException){return true;}catch(InvalidOperationException){return true;}catch(InvalidDataException){return true;}
    }
    static void CheckHistory(Action<bool,string> check){
        var trace=new CpuHistory(2,1000);
        var prior=new CpuClocks.Times{Idle=10,Kernel=30,User=20};
        var next=new CpuClocks.Times{Idle=35,Kernel=80,User=70};
        var busy=CpuHistory.Measure(prior,next,1600,true);
        check(busy.Busy==75 && busy.User==50 && busy.Kernel==25 && busy.Mhz==1600,"CPU split excludes idle time from kernel work");
        check(CpuHistory.Measure(next,prior,0,true).Busy<0 && CpuHistory.Measure(next,next,0,true).User<0 &&
            CpuHistory.Measure(prior,next,0,false).Kernel<0,"Ignore reset, zero-length, and missing CPU intervals");
        next.Idle=100;
        check(CpuHistory.Measure(prior,next,1600,true).Busy<0,"Reject busy deltas inconsistent with kernel idle time");
        for(int n=1;n<=65;n++){
            bool continuous=trace.Begin(n*1000);
            trace.Set(0,busy);trace.Set(1,new CpuHistory.Point{Mhz=n==65?0u:(uint)(1000+n),Busy=continuous?40:-1});
        }
        var snapshot=trace.Freeze();
        check(snapshot.Size==60 && snapshot.Tick(0)==6000 && snapshot.Tick(59)==65000 && snapshot.At(59,0).Busy==75,
            "Rolling CPU history retains exactly the last sixty shared timestamps");
        check(snapshot.Spread(1)=="1006 / 1035 / 1064 MHz" && snapshot.Spread(0)=="1600 / 1600 / 1600 MHz","CPU min, median and maximum ignore missing clocks");
        check(!trace.Begin(72000) && trace.Size==1 && snapshot.Size==60 && trace.At(0,0).Busy<0,"Resume starts a fresh CPU series and preserves a frozen view");
        check(!trace.Begin(71000) && trace.Size==1 && trace.Spread(0)=="Unavailable","Reversed counter starts a clean window");
        using(var file=new StringWriter()){
            snapshot.Export(file);string data=file.ToString();
            check(data.Contains("65000,1000,1,40,") && data.Split('\n').Length==122,"Core history CSV preserves CPU index, QPC and frequency");
        }
    }
    internal static void Run(string root,Action<bool,string> check){
        string file=Path.Combine(root,"power-test.pending");
        var cpu=new CpuClocks.Cpu[8];uint min,max,available;
        for(uint i=0;i<cpu.Length;i++)cpu[i]=new CpuClocks.Cpu{Number=i,Max=2133,Limit=2100,Current=(i+1)*250};
        check(Marshal.SizeOf(typeof(CpuClocks.Cpu))==24 && CpuClocks.Decode(cpu,out min,out max,out available) && min==250 && max==2000 && available==2100,"Decode eight CPU power records");
        cpu[7].Limit=1700;
        check(CpuClocks.Decode(cpu,out min,out max,out available) && available==1700,"A lower Windows ceiling stays visible");
        cpu[7].Number=0;
        check(!CpuClocks.Decode(cpu,out min,out max,out available),"Reject duplicate logical CPU records");
        var untouched=new Model();
        check(GamePower.Begin(untouched,file,null)==null && untouched.actions==0 && !File.Exists(file),"No plan request leaves Windows alone");
        var mock=new Model();var choice=mock.Choice();mock.actions=0;
        var lease=GamePower.Begin(mock,file,choice);int calls=mock.actions;
        check(mock.current==mock.copy && mock.exists && mock.activated==1 && File.Exists(file) && mock.settings[GamePower.Frequency]==0,
            "Switch to an existing plan without writing any settings");
        check(Blocked(()=>GamePower.Recover(mock,file)) && Blocked(()=>GamePower.Begin(mock,file,choice)) && mock.current==mock.copy,
            "An active panel exclusively owns its power trial");
        lease.LeaveForRecovery();GamePower.Recover(mock,file);
        check(mock.current==mock.original && mock.exists && mock.activated==2 && !File.Exists(file) && GamePower.Recover(mock,file)=="",
            "Restart restores the previous plan once and retains both plans");
        int failures=0;
        for(int i=1;i<=calls;i++){
            var broken=new Model();var selected=broken.Choice();broken.actions=0;broken.fail=i;
            if(!Blocked(()=>GamePower.Begin(broken,file,selected)) || broken.current!=broken.original || !broken.exists || File.Exists(file))failures++;
        }
        check(failures==0,"Rollback after each of "+calls+" simulated plan API failures");
        var offline=new Model{offline=true};var blocked=new Model{denied=true};
        check(Blocked(()=>GamePower.Begin(offline,file,offline.Choice())) && Blocked(()=>GamePower.Begin(blocked,file,blocked.Choice())) &&
            offline.activated+blocked.activated==0 && !File.Exists(file),"Require AC and a policy that allows plan switching");
        var stale=new Model();choice=stale.Choice();stale.settings[GamePower.Max]=99;
        check(Blocked(()=>GamePower.Begin(stale,file,choice)) && stale.activated==0,"Reject a policy changed after preview");
        var unplugged=new Model{loseAc=true};
        check(Blocked(()=>GamePower.Begin(unplugged,file,unplugged.Choice())) && unplugged.current==unplugged.original && !File.Exists(file),"Roll back after AC loss during activation");
        var lost=new Model();var liveLease=GamePower.Begin(lost,file,lost.Choice());
        bool onAc=liveLease.TrialActive();lost.offline=true;
        check(onAc && !liveLease.TrialActive(),"End running trial when AC power is no longer confirmed");liveLease.Restore();
        var denied=new Model{denyRestore=true};var deniedLease=GamePower.Begin(denied,file,denied.Choice());
        check(Blocked(()=>deniedLease.Restore()) && denied.current==denied.copy && denied.exists && File.Exists(file),"Preserve recovery evidence when restoration is denied");
        deniedLease.LeaveForRecovery();denied.current=denied.other;GamePower.Recover(denied,file);
        check(denied.exists && denied.current==denied.other && GamePower.Recover(denied,file)=="","Retry safely after a manual plan selection");
        var wrong=new Model{wrongRestore=true};var wrongLease=GamePower.Begin(wrong,file,wrong.Choice());
        check(Blocked(()=>wrongLease.Restore()) && wrong.current==wrong.other && wrong.exists && File.Exists(file),"Require the exact original scheme on readback");
        wrongLease.Restore();
        var deleted=new Model();GamePower.Begin(deleted,file,deleted.Choice()).LeaveForRecovery();deleted.originalGone=true;
        check(Blocked(()=>GamePower.Recover(deleted,file)) && File.Exists(file) && deleted.current==deleted.copy,"Previous scheme missing keeps recovery pending");
        deleted.current=deleted.other;GamePower.Recover(deleted,file);
        var changed=new Model();var session=GamePower.Begin(changed,file,changed.Choice());changed.current=changed.other;
        check(!session.TrialActive(),"Detect manual plan selection during a running trial");session.Restore();
        check(changed.exists && changed.current==changed.other && !File.Exists(file),"Honor external power plan changes");
        var early=new Model();File.WriteAllText(file,"v3|"+early.original.ToString("N")+"|"+early.copy.ToString("N"));
        GamePower.Recover(early,file);check(early.activated==0 && !File.Exists(file),"Recover interruption before activation or after restore");
        var bad=new Model();GamePower.Begin(bad,file,bad.Choice()).LeaveForRecovery();
        var record=File.ReadAllText(file);File.WriteAllText(file,"v9|"+record.Substring(3));int prior=bad.actions;
        check(Blocked(()=>GamePower.Recover(bad,file)) && bad.actions==prior && File.Exists(file),"Reject malformed power markers before touching Windows");
        File.WriteAllText(file,record);GamePower.Recover(bad,file);
        foreach(bool old in new[]{false,true}){
            var legacy=new Model();legacy.current=legacy.copy;
            legacy.label="Liverpool session "+legacy.copy.ToString("N")+" from "+legacy.original.ToString("N");
            string ids=legacy.original.ToString("N")+"|"+legacy.copy.ToString("N");
            File.WriteAllText(file,old?ids:"v2|"+ids+"|3|095");GamePower.Recover(legacy,file);
            check(!legacy.exists && legacy.current==legacy.original && !File.Exists(file),"Recover a legacy plan journal v"+(old?1:2));
        }
        var edited=new Model();edited.current=edited.copy;
        edited.label="Liverpool session "+edited.copy.ToString("N")+" from "+edited.original.ToString("N");
        File.WriteAllText(file,"v2|"+edited.original.ToString("N")+"|"+edited.copy.ToString("N")+"|4|095");
        edited.settings[GamePower.Frequency]=1900;
        check(GamePower.Recover(edited,file).Contains("edited") && edited.exists && edited.current==edited.copy && !File.Exists(file),"Leave externally edited legacy plan intact");
        File.WriteAllText(file,edited.original.ToString("N")+"|"+edited.copy.ToString("N"));edited.label="Unrelated";
        check(Blocked(()=>GamePower.Recover(edited,file)) && edited.exists && File.Exists(file),"Never delete an unrecognized temporary scheme");
        edited.exists=false;edited.current=edited.other;
        check(GamePower.Recover(edited,file).Contains("already removed") && !File.Exists(file) && edited.current==edited.other,"Recover interrupted marker cleanup");
        File.WriteAllText(file,changed.other.ToString("N")+"|"+changed.other.ToString("N"));
        check(Blocked(()=>GamePower.Recover(changed,file)) && changed.current==changed.other,"Reject matching original and temporary plan IDs");File.Delete(file);
        CheckHistory(check);
        var host=new CpuClocks();host.Read();host.Read();
        check(host.Count<=64 && Array.TrueForAll(host.Loads,x=>x>=-1 && x<=100),"Read-only Windows processor sample    "+host.Summary);
        try{
            var windows=new WindowsPlans();var plan=windows.Active();
            var installed=WindowsPlans.Available();
            check(Array.IndexOf(installed,plan)>=0 && windows.Name(plan).Length!=0,"Read-only enumeration includes the active plan    "+installed.Length+" plans    /    switch allowed "+windows.CanSwitch());
            check(windows.Read(plan,GamePower.Max)<=100 && windows.Read(plan,GamePower.Min)<=100,"Read-only Windows power policy");
        }catch(System.ComponentModel.Win32Exception){check(true,"Windows power policy unavailable on this image");}
        catch(DllNotFoundException){check(true,"Power management library unavailable");}
        catch(EntryPointNotFoundException){check(true,"Power management settings unavailable");}
    }
}
