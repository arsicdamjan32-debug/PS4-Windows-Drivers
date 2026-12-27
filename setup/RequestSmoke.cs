// Compiled only by test-request.py. All state lives in this process.
using System;
using System.Collections.Generic;
using System.IO;
using Step = InstallResult.Step;

internal enum MockKind { DWord, QWord }
internal static class MockRegistry { internal static MockKey LocalMachine; }
internal sealed class MockKey : IDisposable {
    internal readonly Dictionary<string,object> Values=new Dictionary<string,object>();
    readonly Dictionary<string,MockKey> children=new Dictionary<string,MockKey>();
    internal int ValueCount {get{return Values.Count;}}
    internal int SubKeyCount {get{return children.Count;}}
    internal int Commits,Restores;
    public void Dispose(){}
    internal MockKey Child(string path){return children[path]=new MockKey();}
    internal MockKey OpenSubKey(string path,bool writable=false){
        if(writable && RequestSmoke.Mode=="denyOpen")throw new UnauthorizedAccessException();
        MockKey result;children.TryGetValue(path,out result);return result;
    }
    internal object GetValue(string name){object result;Values.TryGetValue(name,out result);return result;}
    internal void DeleteValue(string name,bool required){
        if(!Values.Remove(name) && required)throw new ArgumentException(name);
    }
    internal void SetValue(string name,object value,MockKind kind){
        if(RequestSmoke.Mode=="denyWrite" && name=="Ps4GpuRequestArm")throw new UnauthorizedAccessException();
        if(kind==MockKind.DWord?!(value is int):!(value is long))throw new Exception("Wrong registry type for "+name);
        if(name=="Ps4GpuFullTableArm")throw new Exception("Only the kernel may arm the full table");
        if(name=="Ps4GpuStage"){
            if(Object.Equals(value,8))Commits++;
            else if(Object.Equals(value,0))Restores++;
            else throw new Exception("Unexpected requested stage");
        }
        Values[name]=value;
    }
    internal void Flush(){
        // A failed commit should invoke the Stage 0 rollback. If that flush
        // also fails, its own error must reach the caller.
        if((RequestSmoke.Mode=="commitFail" && Object.Equals(GetValue("Ps4GpuStage"),8)) ||
           (RequestSmoke.Mode=="restoreFail" && Commits>0))throw new IOException();
    }
}

internal partial class Device {
    internal static Device Scan(){return RequestSmoke.Scan();}
}

internal static class RequestSmoke {
    const string DriverKey=@"{4d36e968-e325-11ce-bfc1-08002be10318}\0000";
    internal static string Mode;
    static string id;
    static int scans;
    static MockKey driver;
    static Device ConsoleDevice(){
        string hardware=@"PCI\VEN_1002&DEV_"+id+"&SUBSYS_"+id+"1002&REV_12";
        var d=Device.Identify(hardware+@"\1");
        d.Hardware=hardware;d.Marker="PS4F";d.SupportedOS=d.TestMode=d.Firmware=d.Healthy=true;d.DeviceProblem=0;
        return d;
    }
    internal static Device Scan(){
        scans++;
        var d=ConsoleDevice();
        d.Bound=true;d.Version=d.RenderVersion;d.Service="ps4gpu";d.DriverKey=DriverKey;
        d.Stage=driver.GetValue("Ps4GpuStage").ToString();
        // Inject these races only after publishing the request fields.
        bool published=driver.GetValue("Ps4GpuInstallArm")!=null;
        if(Mode=="changedInstance" && published)d.Instance+="2";
        if(Mode=="lostReceipt" && published)driver.Values.Remove("Ps4GpuRequestArm");
        if(Mode=="restart"){
            d.Bound=d.Healthy=false;d.DeviceProblem=14;
        }else if(Mode!="arrive" || scans>1){
            var state=MockRegistry.LocalMachine.Child(Device.StatePath);
            string generation=new string(Mode=="generation" && published?'b':'a',32);
            state.Values["Active"]=generation;
            var node=state.Child(@"Generations\"+generation);node.Values["Ready"]=2;
            var data=node.Child("Data").Values;
            data["UnconfirmedStarts"]=Mode=="pending"?1:0;
            if(Mode=="held" || (Mode=="lateHold" && published)){
                data["Ps4GpuStageTrying"]=0x107;data["Ps4GpuStageTryingArm"]=23;
            }
            if(Mode=="lateFull" && published)data["Ps4GpuFullTableArm"]=87;
            if(Mode=="badType")data["Ps4GpuStageTrying"]=37L;
            d.StartLevel=0;d.EngineIdle=true;d.DesktopConfirmed=Mode!="pending";
            d.StartUtc=d.EngineUtc=DateTime.UtcNow.AddSeconds(-1);
        }
        d.ReadGuard(driver);
        return d;
    }
    static void Require(bool valid,string message){
        if(!valid)throw new Exception(id+" / "+Mode+" / "+message);
    }
    static void Run(string mode,int expected){
        Mode=mode;scans=0;
        MockRegistry.LocalMachine=new MockKey();
        driver=MockRegistry.LocalMachine.Child(@"SYSTEM\CurrentControlSet\Control\Class\"+DriverKey);
        var prior=ConsoleDevice();prior.Service="BasicDisplay";prior.ExplicitRender=id=="9924";
        driver.Values["DriverVersion"]=prior.RenderVersion;driver.Values["Ps4GpuStage"]=0;
        if(mode=="existing")driver.Values["Ps4GpuRequestArm"]=42;
        var phase=Step.Inspect;
        int status;
        try{status=Install.RequestOnFirstInstall(prior,DateTime.UtcNow.AddSeconds(-9),ref phase);}
        catch(UnauthorizedAccessException ex){status=InstallResult.Failure(phase,ex);}
        catch(IOException ex){status=InstallResult.Failure(phase,ex);}
        Require(status==expected,"Expected "+InstallResult.Detail(expected)+", got "+InstallResult.Detail(status));
        bool success=status==Install.InstalledRequest;
        bool rollback=mode=="commitFail" || mode=="restoreFail";
        Require(driver.Commits==(success || rollback?1:0) && driver.Restores==(rollback?1:0),"Unexpected stage writes");
        Require(Object.Equals(driver.GetValue("Ps4GpuStage"),success?8:0),"Unexpected final stage");
        if(mode=="existing")Require(Object.Equals(driver.GetValue("Ps4GpuRequestArm"),42),"Prior receipt overwritten");
        if(mode=="arrive")Require(scans>=3,"Request published before the first generation appeared");
        if(success){
            var now=Device.Scan();
            Require(now.InstallReceipt && !now.InvalidReceipt && now.NewRequest,"Missing fresh receipt");
            Require(now.InstallNeedsRestart==(mode=="restart"),"Incorrect restart indication");
            Require(now.WaitingForInstall==(mode=="pending"),"Incorrect desktop confirmation state");
        }
    }
    static void Main(){
        const int denied=unchecked((int)0x80070005);
        int io=new IOException().HResult;
        foreach(string model in new[]{"9920","9922","9923","9924"}){
            id=model;
            foreach(string mode in new[]{"clean","pending","restart","arrive"})Run(mode,Install.InstalledRequest);
            Run("denyOpen",InstallResult.Failure(Step.Inspect,denied));
            Run("denyWrite",InstallResult.Failure(Step.Publish,denied));
            Run("held",InstallResult.NotReady);
            Run("badType",InstallResult.NotReady);
            Run("existing",InstallResult.ExistingRequest);
            foreach(string mode in new[]{"lateHold","lateFull","changedInstance","generation","lostReceipt"})
                Run(mode,InstallResult.Failure(Step.Verify,io));
            Run("commitFail",InstallResult.Failure(Step.Commit,io));
            Run("restoreFail",InstallResult.Failure(Step.Restore,io));
            Console.WriteLine("PASS 1002:"+id+"   16 first-install request scenarios");
        }
    }
}
