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
    internal int Flush(){
        // A failed commit should invoke the Stage 0 rollback. If that flush
        // also fails, its own error must reach the caller.
        if((RequestSmoke.Mode=="commitFail" && Object.Equals(GetValue("Ps4GpuStage"),8)) ||
           (RequestSmoke.Mode=="restoreFail" && Commits>0))throw new IOException();
        if(RequestSmoke.Mode=="flushDenied" && Commits==1 && Restores==0)return 5;
        if(RequestSmoke.Mode=="metadataFlush" && Values.ContainsKey("Ps4GpuInstallArm"))return 5;
        if(RequestSmoke.Mode=="lateReceiptLoss" && Commits>0)Values.Remove("Ps4GpuRequestArm");
        return 0;
    }
}

internal partial class Device {
    internal static Device Scan(){return RequestSmoke.Scan();}
}

internal static class RequestSmoke {
    const string DriverKey=@"{4d36e968-e325-11ce-bfc1-08002be10318}\0000";
    internal static string Mode;
    static string id;
    static int scans,waited,cases;
    internal static void Pause(int milliseconds){waited+=milliseconds;}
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
        if(Mode=="foreign" && published)driver.Values["Ps4GpuStageArm"]=0;
        if(Mode=="restart"){
            d.Bound=d.Healthy=false;d.DeviceProblem=14;
        }else if(Mode!="empty" && Mode!="deferred" && (Mode!="arrive" || scans>1)){
            var state=MockRegistry.LocalMachine.Child(Device.StatePath);
            string generation=new string(Mode=="generation" && published?'b':'a',32);
            state.Values["Active"]=generation;
            var node=state.Child(@"Generations\"+generation);node.Values["Ready"]=2;
            var data=node.Child("Data").Values;
            data["UnconfirmedStarts"]=Mode=="pending" || Mode=="outOfOrder"?1:0;
            if(Mode=="held" || (Mode=="lateHold" && published)){
                data["Ps4GpuStageTrying"]=0x107;data["Ps4GpuStageTryingArm"]=23;
            }
            if(Mode=="lateFull" && published)data["Ps4GpuFullTableArm"]=87;
            if(Mode=="badType")data["Ps4GpuStageTrying"]=37L;
            d.StartLevel=0;d.EngineIdle=true;d.DesktopConfirmed=Mode!="pending" && Mode!="outOfOrder";
            d.StartUtc=d.EngineUtc=DateTime.UtcNow.AddSeconds(-1);
            if(Mode=="outOfOrder")d.StartUtc=d.EngineUtc.AddSeconds(-1);
            if(Mode=="slowStart" && scans==1)d.StartUtc=DateTime.MinValue;
        }
        d.ReadGuard(driver);
        return d;
    }
    static void Require(bool valid,string message){
        if(!valid)throw new Exception(id+" / "+Mode+" / "+message);
    }
    static void Run(string mode,int expected){
        Mode=mode;scans=waited=0;cases++;
        MockRegistry.LocalMachine=new MockKey();
        driver=MockRegistry.LocalMachine.Child(@"SYSTEM\CurrentControlSet\Control\Class\"+DriverKey);
        var prior=ConsoleDevice();prior.Service="BasicDisplay";prior.ExplicitRender=id=="9924";
        driver.Values["DriverVersion"]=prior.RenderVersion;driver.Values["Ps4GpuStage"]=0;
        if(mode=="existing")driver.Values["Ps4GpuRequestArm"]=42;
        var phase=Step.Inspect;
        int status;
        try{status=Install.RequestOnFirstInstall(prior,DateTime.UtcNow.AddSeconds(-9),ref phase,mode=="deferred");}
        catch(System.ComponentModel.Win32Exception ex){status=InstallResult.Failure(phase,ex);}
        catch(UnauthorizedAccessException ex){status=InstallResult.Failure(phase,ex);}
        catch(IOException ex){status=InstallResult.Failure(phase,ex);}
        Require(status==expected,"Expected "+InstallResult.Detail(expected)+", got "+InstallResult.Detail(status));
        bool success=status==Install.InstalledRequest;
        bool rollback=mode=="commitFail" || mode=="restoreFail" || mode=="flushDenied" || mode=="lateReceiptLoss";
        Require(driver.Commits==(success || rollback?1:0) && driver.Restores==(rollback?1:0),"Unexpected stage writes");
        Require(Object.Equals(driver.GetValue("Ps4GpuStage"),success?8:0),"Unexpected final stage");
        if(mode=="existing")Require(Object.Equals(driver.GetValue("Ps4GpuRequestArm"),42),"Prior receipt overwritten");
        if(mode=="arrive" || mode=="slowStart")Require(scans>=3 && waited==100,"Request published before the first generation appeared");
        if(mode=="empty" || mode=="deferred")Require(waited==2500,"No-state retry time");
        if(mode=="foreign")Require(Object.Equals(driver.GetValue("Ps4GpuStageArm"),0),"Foreign token removed");
        if(!success && mode!="existing" && mode!="restoreFail" && mode!="foreign")
            Require(driver.Values.Count==2,"Partial receipt survived a failed request");
        if(success){
            var now=Device.Scan();
            Require(now.InstallReceipt && !now.InvalidReceipt && now.NewRequest,"Missing fresh receipt");
            Require(now.InstallNeedsRestart==(mode=="restart" || mode=="deferred"),"Incorrect restart indication");
            Require(now.WaitingForInstall==(mode=="pending"),"Incorrect desktop confirmation state");
        }
    }
    static void Manual(string mode,Step failure){
        Mode=mode;scans=0;
        MockRegistry.LocalMachine=new MockKey();
        driver=MockRegistry.LocalMachine.Child(@"SYSTEM\CurrentControlSet\Control\Class\"+DriverKey);
        driver.Values["DriverVersion"]=ConsoleDevice().RenderVersion;
        driver.Values["Ps4GpuStage"]=0;
        driver.Values["Ps4GpuStageArm"]=driver.Values["Ps4GpuRequestArm"]=42;
        driver.Values["Ps4GpuRequestTime"]=DateTime.UtcNow.AddMinutes(-2).ToFileTimeUtc();
        driver.Values["Ps4GpuInstallArm"]=driver.Values["Ps4GpuRecoverArm"]=42;
        var original=new Dictionary<string,object>(driver.Values);
        var d=Device.Scan();
        Require(Install.StageTarget(d,true),"Manual request must start with a confirmed desktop");
        var phase=Step.Publish;
        try{Install.PublishRequest(driver,d,null,DateTime.MinValue,ref phase);}
        catch(Exception ex){
            if(failure==0 || (ex is IOException && mode!="commitFail") ||
               (ex is UnauthorizedAccessException && mode!="denyWrite") ||
               !(ex is IOException || ex is UnauthorizedAccessException))throw;
            Require(phase==failure,"Manual failure misclassified");
            foreach(var item in original)Require(Object.Equals(driver.GetValue(item.Key),item.Value),"Lost prior manual receipt");
            Require(driver.Values.Count==original.Count,"Unexpected metadata after manual rollback");
            return;
        }
        var now=Device.Scan();
        Require(failure==0 && now.Stage=="8" && now.FirstRestartReady && !now.InstallReceipt &&
            Object.Equals(driver.GetValue("Ps4GpuInstallArm"),42) && !driver.Values.ContainsKey("Ps4GpuRecoverArm"),
            "Manual request needs its own token and must retire a prior recovery receipt");
    }
    static void Recovery(){
        Mode="recovery";
        if(id=="9924"){
            var display=ConsoleDevice();display.Bound=true;display.Service="ps4dod";display.Version="1.0.0.12";
            Require(display.CanInstallFresh3D,"Released 0.9.3 display package can upgrade explicitly");
        }
        var d=ConsoleDevice();d.Service="ps4gpu";d.DriverKey=DriverKey;d.Stage="8";
        d.Healthy=d.Bound=false;
        string previous=id=="9924"?"1.1.0.8":"1.0.13.0";
        string released=id=="9924"?"1.1.0.9":"1.0.14.0";
        foreach(string version in new[]{previous,released,d.RenderVersion}){
            d.Version=version;
            foreach(uint code in new uint[]{10,31,39,43,52}){
                d.DeviceProblem=code;
                Require(Install.StageTarget(d,false),"No return to Stage 0 with Code "+code+" on "+version);
                Require(!d.CanRender && !d.CanArm && !d.Upgrade && !Install.StageTarget(d,true),"Unhealthy binding cannot enable the GPU");
            }
        }
        foreach(uint? code in new uint?[]{null,14,22,28,45}){
            d.DeviceProblem=code;Require(!Install.StageTarget(d,false),"Unknown, absent or pending restart device");
        }
        d.DeviceProblem=10;
        d.Version=id=="9924"?"1.0.14.0":"1.1.0.9";
        Require(!Install.StageTarget(d,false),"Wrong driver family");
        d.Version="9.9.9.9";Require(!Install.StageTarget(d,false),"Unknown version");
        d.Version=previous;d.Ambiguous=true;Require(!Install.StageTarget(d,false),"Ambiguous adapter");d.Ambiguous=false;
        d.Marker="";Require(!Install.StageTarget(d,false),"Missing ACPI");d.Marker="PS4F";
        d.Service="BasicDisplay";Require(!Install.StageTarget(d,false),"Foreign service");d.Service="ps4gpu";
        string hardware=d.Hardware;d.Hardware=hardware.Replace(id,"9999");
        Require(!Install.StageTarget(d,false),"Foreign hardware");d.Hardware=hardware;
        d.DeviceProblem=0;d.Healthy=d.Bound=true;
        Require(!d.Upgrade && !Install.StageTarget(d,true),"Upgrade blocked until Stage 0");
        d.Stage="0";d.Generation=new string('a',32);d.EngineIdle=d.DesktopConfirmed=true;d.StartLevel=0;
        d.StartUtc=d.EngineUtc=DateTime.UtcNow.AddMinutes(-1);d.ObserveArm(null,null,null,null,0);
        Require(d.Upgrade && !Install.StageTarget(d,true),"Previous driver can only upgrade from stable Stage 0");
        d.Version=released;
        Require(d.Upgrade && !Install.StageTarget(d,true),"Released 0.9.3 driver can upgrade from stable Stage 0");
        d.Version=d.RenderVersion;
        Require(!d.Upgrade && Install.StageTarget(d,true),"Current renderer");
        d.EngineIdle=false;
        Require(!Install.StageTarget(d,true),"A completed diagnostic is not an idle desktop");d.EngineIdle=true;
        Mode="reset checks";MockRegistry.LocalMachine=new MockKey();
        driver=MockRegistry.LocalMachine.Child(@"SYSTEM\CurrentControlSet\Control\Class\"+DriverKey);
        driver.Values["DriverVersion"]=d.Version;driver.Values["Ps4GpuStage"]=0;
        foreach(object bad in new object[]{0L,1,"yesterday",-1L,Int64.MaxValue,DateTime.UtcNow.AddDays(1).ToFileTimeUtc()}){
            driver.Values["Ps4GpuResetTime"]=bad;var invalid=Device.Scan();
            Require(!Install.StageTarget(invalid,true) && Install.StageTarget(invalid,false) && invalid.StageAdvice.Contains("reset"),"Invalid reset must only allow recovery");
        }
        driver.Values["Ps4GpuResetTime"]=DateTime.UtcNow.AddSeconds(-20).ToFileTimeUtc();
        Require(!Install.StageTarget(Device.Scan(),true),"Reset and re-arm in the same boot");
        driver.Values["Ps4GpuResetTime"]=DateTime.UtcNow.AddHours(-1).ToFileTimeUtc();
        Require(Install.StageTarget(Device.Scan(),true),"Re-arm after confirmed recovery");
    }
    static int Main(){
        try{TestAll();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void TestAll(){
        const int denied=unchecked((int)0x80070005);
        int io=new IOException().HResult;
        foreach(string model in new[]{"9920","9922","9923","9924"}){
            id=model;cases=0;Recovery();
            foreach(string mode in new[]{"clean","pending","restart","arrive","slowStart","deferred"})Run(mode,Install.InstalledRequest);
            Run("denyOpen",InstallResult.Failure(Step.Inspect,denied));
            Run("denyWrite",InstallResult.Failure(Step.Publish,denied));
            Run("held",InstallResult.NotReady);
            Run("empty",InstallResult.NotReady);
            Run("outOfOrder",InstallResult.NotReady);
            Run("metadataFlush",InstallResult.Failure(Step.Publish,5));
            Run("flushDenied",InstallResult.Failure(Step.Commit,5));
            Run("lateReceiptLoss",InstallResult.Failure(Step.Commit,io));
            Run("foreign",InstallResult.Failure(Step.Verify,io));
            Run("badType",InstallResult.NotReady);
            Run("existing",InstallResult.ExistingRequest);
            foreach(string mode in new[]{"lateHold","lateFull","changedInstance","generation","lostReceipt"})
                Run(mode,InstallResult.Failure(Step.Verify,io));
            Run("commitFail",InstallResult.Failure(Step.Commit,io));
            Run("restoreFail",InstallResult.Failure(Step.Restore,io));
            Manual("clean",0);Manual("denyWrite",Step.Publish);Manual("commitFail",Step.Commit);
            Console.WriteLine("PASS 1002:"+id+"   "+cases+" first-install and 3 manual request scenarios + PnP recovery and upgrade checks");
        }
    }
}
