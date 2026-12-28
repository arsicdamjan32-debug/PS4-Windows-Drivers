using System;
using System.IO;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

internal static class Install {
    [DllImport("newdev.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr parent,string hardwareId,string inf,uint flags,out bool reboot);
    static string Resource(string name){
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))return r.ReadToEnd();
    }
    internal static void Verify(Device d,string dest=null){
        string dir=d.PackageDirectory();bool sys=false,inf=false;
        foreach(string line in Resource("payload.sha256").Split('\n')){
            var part=line.Trim().Split(' ');if(part[0]!=d.Payload)continue;
            string file=Path.Combine(dir,part[1]);
            if(dest!=null){string copy=Path.Combine(dest,part[1]);File.Copy(file,copy,false);file=copy;}
            if(!Gpu.Digest(file).Equals(part[2],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Wrong or changed package file: "+part[1]+". Run Liverpool Setup again or extract a fresh copy of the complete ZIP.");
            if(part[1]==d.Target+".sys")sys=true;
            if(part[1]==d.Target+".inf")inf=true;
        }
        if(!sys || !inf)throw new InvalidDataException("Missing package definition.");
    }
    internal static void RequireMatch(Device d,string id){
        if(d.Reason!="")throw new InvalidOperationException(d.Reason);
        if(!d.Edk || d.Id!=id)throw new InvalidOperationException("The detected adapter changed. Refresh and try again.");
    }
    internal static string SigningHost(){
        string path=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        if(!File.Exists(path))throw new InvalidOperationException("Driver setup needs Windows PowerShell 5.1. Restore it with the Windows signing and catalog components, then try again.");
        return path;
    }
    static void Sign(string dir,string service,bool pro3D){
        string path=SigningHost();
        var start=new ProcessStartInfo(path,"-NoProfile -NonInteractive -Command \"& ([scriptblock]::Create([Console]::In.ReadToEnd()))\""){
            UseShellExecute=false,WorkingDirectory=dir,RedirectStandardInput=true,RedirectStandardError=true,CreateNoWindow=true};
        start.EnvironmentVariables["LIVERPOOL_SERVICE"]=service;
        start.EnvironmentVariables["LIVERPOOL_RENDER"]=pro3D?"1":"0";
        start.EnvironmentVariables["PSModulePath"]=Path.Combine(Path.GetDirectoryName(path),"Modules");
        using(var p=Process.Start(start)){
            p.StandardInput.Write(Resource("Sign.ps1"));p.StandardInput.Close();
            string err=p.StandardError.ReadToEnd();p.WaitForExit();
            if(p.ExitCode!=0 || !File.Exists(Path.Combine(dir,service+".cat")))throw new InvalidOperationException("Package signing failed. "+err);
        }
    }
    // A stale full-table request is service-wide and can survive a prior installation.
    static void DisarmPreviousRequest(){
        using(var generations=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2\Generations")){
            if(generations==null)return;
            foreach(string name in generations.GetSubKeyNames()){
                string path=name+@"\Data";
                using(var read=generations.OpenSubKey(path)){
                    if(read==null || read.GetValue("Ps4GpuFullTableArm")==null)continue;
                }
                using(var data=generations.OpenSubKey(path,true)){
                    if(data==null)throw new IOException("Driver state changed. Restart before installing.");
                    data.DeleteValue("Ps4GpuFullTableArm",false);
                    FlushStage(data);
                    if(data.GetValue("Ps4GpuFullTableArm")!=null)throw new IOException("Cannot verify Stage 0. Save a report before restarting.");
                }
            }
        }
    }
    [DllImport("advapi32.dll",ExactSpelling=true)]
    static extern int RegFlushKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key);
    static void FlushStage(RegistryKey key){
        // Readback alone only confirms the in-memory write. Surface the native
        // flush result before advising anyone to restart Windows.
        int error=RegFlushKey(key.Handle);
        if(error!=0)throw new System.ComponentModel.Win32Exception(error);
    }
    static void WriteStage(RegistryKey key,string name,object value){
        key.SetValue(name,value,value is long?RegistryValueKind.QWord:RegistryValueKind.DWord);
        if(!Object.Equals(key.GetValue(name),value))throw new IOException("Could not verify "+name+". Save a report before restarting.");
    }
    internal static bool StageTarget(Device d,bool enable){
        return DisplayKey(d.DriverKey) && d.CanResetStage && (!enable || (d.CanRequest8 && d.Generation.Length==32));
    }
    // No existing generation is a valid first-install case only. The usual
    // stage button still requires a confirmed desktop. Never publish a full
    // table arm from Windows. It belongs to the kernel after its first boot.
    internal const int InstalledRequest=8;
    static bool EmptyBeforeInstall(){
        using(var state=Registry.LocalMachine.OpenSubKey(Device.StatePath))
            return state==null || (state.ValueCount==0 && state.SubKeyCount==0);
    }
    internal static bool InitialTarget(Device before,Device now,DateTime began){
        if(!before.CanInstallFresh3D && !before.CanInstall3D)return false;
        if(!now.LatestRender || now.Id!=before.Id || !now.SupportedOS || !now.Edk || !now.Firmware || !now.TestMode ||
           now.Hardware!=before.Hardware || now.Instance!=before.Instance || now.Stage!="0" || !now.CleanStart ||
           now.FullStart || now.StartupProblem || now.EngineProblem || now.ArmPresent || now.AttemptHeld || now.QueuePending || now.Queued ||
           !DisplayKey(now.DriverKey))return false;
        // Newdev can require a reboot without starting the new binary in this session.
        if(now.NoState)return now.StartUtc==DateTime.MinValue && now.EngineUtc==DateTime.MinValue &&
            (now.DeviceProblem==14 || (now.Bound && now.Healthy && now.DeviceProblem==0));
        // Or PnP may already be running the Stage 0 confirmation timer. Saving a
        // request here is safe. The UI waits for count zero before a restart.
        return now.Bound && now.StageRead && now.Generation.Length==32 && now.CurrentEngine && now.EngineUtc>=began &&
            now.CurrentStart && now.StartUtc>=began && now.EngineUtc<=now.StartUtc && now.StartLevel==0 && now.EngineIdle &&
            (now.ReadyDesktop || (now.StartCount==1 && !now.DesktopConfirmed));
    }
    internal static bool DisplayKey(string key){
        return key!=null && System.Text.RegularExpressions.Regex.IsMatch(key,@"\A\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}\z",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    static void PublishRequest(RegistryKey key,Device d,Device before,DateTime began,ref InstallResult.Step phase){
        phase=InstallResult.Step.Publish;
        bool first=before!=null;
        if(!Object.Equals(key.GetValue("Ps4GpuStage"),0) || !Object.Equals(key.GetValue("DriverVersion"),d.Version))
            throw new IOException("Display binding or stage changed. Refresh before continuing.");
        int token;
        do{token=BitConverter.ToInt32(Guid.NewGuid().ToByteArray(),0)&Int32.MaxValue;}
        while(token==0 || Object.Equals(key.GetValue("Ps4GpuStageArm"),token) || Object.Equals(key.GetValue("Ps4GpuInstallArm"),token));
        long stamp=DateTime.UtcNow.ToFileTimeUtc();
        // Snapshot only the class-key values that we own. A manual request
        // must leave the existing install marker and all kernel guards intact.
        string[] names={"Ps4GpuStageArm","Ps4GpuRequestTime","Ps4GpuRequestArm","Ps4GpuRecoverArm","Ps4GpuInstallArm"};
        object[] next={token,stamp,token,null,token};
        int count=first?names.Length:names.Length-1;
        var previous=new object[count];
        for(int i=0;i<count;i++){
            previous[i]=key.GetValue(names[i]);
            if(previous[i]!=null && (first || !(names[i]=="Ps4GpuRequestTime"?previous[i] is long:previous[i] is int)))
                throw new IOException("Previous request data changed. Save a report before restarting.");
        }
        int touched=0;
        try{
            for(int i=0;i<count;i++){
                if(!Object.Equals(key.GetValue(names[i]),previous[i]))throw new IOException("Request changed during setup.");
                touched=i+1;
                if(next[i]!=null)WriteStage(key,names[i],next[i]);
                else if(previous[i]!=null)key.DeleteValue(names[i],true);
            }
            FlushStage(key);
            phase=InstallResult.Step.Verify;
            var final=Device.Scan();
            if(!(first?InitialTarget(before,final,began):StageTarget(final,true)) || final.Instance!=d.Instance || final.DriverKey!=d.DriverKey ||
               final.Version!=d.Version || final.Generation!=d.Generation || final.RequestUtc!=DateTime.FromFileTimeUtc(stamp) ||
               final.Hardware!=d.Hardware || final.InstallReceipt!=first || final.InvalidReceipt || final.NoState!=d.NoState ||
               (d.NoState && d.DeviceProblem!=final.DeviceProblem))
                throw new IOException("Request or guard changed. Verify Stage 0 before restarting.");
            VerifyReceipt(key,names,next,count,d.Version,0);
            phase=InstallResult.Step.Commit;
            WriteStage(key,"Ps4GpuStage",8);FlushStage(key);
            VerifyReceipt(key,names,next,count,d.Version,8);
        }catch{
            // Reverse only this writer's values, with the ownership token last.
            // A different token can belong to another operation. Never disarm it.
            var failed=phase;
            phase=InstallResult.Step.Restore;
            if(touched>0 && Object.Equals(key.GetValue(names[0]),token) && Object.Equals(key.GetValue("DriverVersion"),d.Version)){
                if(failed==InstallResult.Step.Commit && Object.Equals(key.GetValue("Ps4GpuStage"),8)){
                    WriteStage(key,"Ps4GpuStage",0);FlushStage(key);
                }
                if(!Object.Equals(key.GetValue("Ps4GpuStage"),0))throw new IOException("Stage 0 could not be verified. Save a report before restarting.");
                for(int i=touched-1;i>=0;i--){
                    if(!Object.Equals(key.GetValue(names[i]),next[i]) || Object.Equals(previous[i],next[i]))continue;
                    if(previous[i]==null){
                        key.DeleteValue(names[i],true);
                        if(key.GetValue(names[i])!=null)throw new IOException("Could not remove the incomplete Stage 8 receipt.");
                    }else WriteStage(key,names[i],previous[i]);
                }
                FlushStage(key);
            }else if(failed==InstallResult.Step.Commit)throw new IOException("Request changed during commit. Save a report before restarting.");
            phase=failed;
            throw;
        }
    }
    static void VerifyReceipt(RegistryKey key,string[] names,object[] expected,int count,string version,int stage){
        for(int i=0;i<count;i++)if(!Object.Equals(key.GetValue(names[i]),expected[i]))
            throw new IOException("Driver request verification failed. Save a report before restarting.");
        if(!Object.Equals(key.GetValue("DriverVersion"),version) || !Object.Equals(key.GetValue("Ps4GpuStage"),stage))
            throw new IOException("Display binding or stage changed. Save a report before restarting.");
    }
    // The device can disappear briefly during a display restart. Only retry
    // reads, never Newdev, a write, a changed device or a held startup guard.
    internal static Device ReadBinding(Device prior,Func<Device> scan,Action<int> pause,bool waitForState=false){
        var d=scan();
        foreach(int ms in new[]{100,200,400,800,1000}){
            if(d.Ambiguous || d.Excluded || d.AttemptHeld || d.ArmPresent || !d.CleanStart ||
               d.EngineProblem || d.StartupProblem || d.Stage=="8" || d.FullStart || d.Queued || d.QueuePending ||
               (d.Found && !String.Equals(prior.Instance,d.Instance,StringComparison.OrdinalIgnoreCase)) ||
               (d.DeviceProblem.HasValue && d.DeviceProblem!=0 && d.DeviceProblem!=28))break;
            bool old=d.Service==prior.Service && d.Version==prior.Version;
            bool selected=d.Service.Equals(prior.Target,StringComparison.OrdinalIgnoreCase) &&
                d.Version==(prior.Target=="ps4gpu"?prior.RenderVersion:Device.DisplayVersion);
            // A healthy device may show up before its first state generation.
            // Give that generation time to appear *before* writing a receipt.
            bool starting=waitForState && d.LatestRender && d.Stage=="0" && (d.NoState ||
                (d.Generation.Length==32 && (d.StartUtc==DateTime.MinValue || d.EngineUtc==DateTime.MinValue)));
            if(d.Found && ((selected && d.Healthy && d.Bound && !starting) || (!old && !selected && d.Service.Length!=0)))break;
            pause(ms);d=scan();
        }
        return d;
    }
    static int RequestOnFirstInstall(Device prior,DateTime began,ref InstallResult.Step phase,bool restart=false){
        var d=ReadBinding(prior,Device.Scan,System.Threading.Thread.Sleep,true);
        // A healthy device with neither a state generation nor startup records
        // is ambiguous unless Windows explicitly deferred loading to a reboot.
        if(!InitialTarget(prior,d,began) || (d.NoState && !restart && d.DeviceProblem!=14))return InstallResult.NotReady;
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+d.DriverKey,true)){
            if(key==null || !Object.Equals(key.GetValue("DriverVersion"),d.Version) || !Object.Equals(key.GetValue("Ps4GpuStage"),0))return InstallResult.NotReady;
            foreach(string field in new[]{"Ps4GpuStageArm","Ps4GpuRequestArm","Ps4GpuInstallArm","Ps4GpuRequestTime","Ps4GpuResetTime","Ps4GpuRecoverArm"})
                if(key.GetValue(field)!=null)return InstallResult.ExistingRequest;
            PublishRequest(key,d,prior,began,ref phase);
            return InstalledRequest;
        }
    }
    // Use the same Configuration Manager scan as the panel on minimal Windows.
    // Stage 8 only requests a new start. The kernel owns the full-table token.
    internal static int Stage(bool enable){
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 1;
        var d=Device.Scan();
        if(!StageTarget(d,enable))throw new InvalidOperationException("Driver or startup guard changed. Refresh and check Startup details.");
        string question=enable?"Request experimental Stage 8? A failed start can hang Windows or leave HDMI blank. Save your work and prepare Safe Mode recovery.\n\nRestart once. After two minutes, open Startup details. Only restart again if the queue is confirmed.":"Return to display-only Stage 0? Save work and restart Windows once after the panel confirms the change.";
        bool resetDesktop=!enable && d.Pro3D && d.HasRecoveryRecords && DesktopRoute.Read(d).Preference==0;
        if(resetDesktop)question+="\n\nThis will also restore the Pro CPU desktop preference for future Stage 8 starts.";
        if(MessageBox.Show(d.Name+"   /   "+d.Version+"\n\n"+question,"Liverpool graphics startup",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
        using(var mutex=new System.Threading.Mutex(false,@"Global\LiverpoolPs4GpuStageRequest")){
            try{if(!mutex.WaitOne(0))throw new IOException("A stage change is already in progress.");}
            catch(System.Threading.AbandonedMutexException){mutex.ReleaseMutex();throw new IOException("A previous stage change was interrupted. Refresh driver health.");}
            try{
                var now=Device.Scan();
                if(!StageTarget(now,enable) || now.DriverKey!=d.DriverKey || now.Instance!=d.Instance || now.Version!=d.Version ||
                    now.Hardware!=d.Hardware || now.Service!=d.Service || now.Stage!=d.Stage || now.Generation!=d.Generation)throw new IOException("Driver state changed. Refresh first.");
                using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+d.DriverKey,true)){
                    if(key==null || !Object.Equals(key.GetValue("DriverVersion"),d.Version))throw new IOException("Driver binding changed.");
                    if(!enable){
                        WriteStage(key,"Ps4GpuStage",0);FlushStage(key);
                        DisarmPreviousRequest();
                        key.DeleteValue("Ps4GpuRecoverArm",false);
                        WriteStage(key,"Ps4GpuResetTime",DateTime.UtcNow.ToFileTimeUtc());FlushStage(key);
                        // Never remove the crash guard here. Nominate only the same pair
                        // that survived the reset, disarm and a fresh adapter scan.
                        if(now.RecoveryToken.HasValue){
                            var latest=Device.Scan();
                            if(StageTarget(latest,false) && latest.Hardware==now.Hardware && latest.Service==now.Service &&
                               latest.Stage=="0" && !latest.ArmPresent && latest.Generation==now.Generation &&
                               latest.Instance==now.Instance && latest.DriverKey==now.DriverKey && latest.Version==now.Version &&
                               latest.RecoveryToken==now.RecoveryToken && Object.Equals(key.GetValue("Ps4GpuStageArm"),now.RecoveryToken.Value)){
                                WriteStage(key,"Ps4GpuRecoverArm",now.RecoveryToken.Value);FlushStage(key);
                            }
                        }
                        // Always disarm the full table before attempting the optional router reset.
                        if(resetDesktop && DesktopRoute.Read(now).Preference==0)DesktopRoute.Write(0,1);
                    }else{
                        var phase=InstallResult.Step.Publish;
                        PublishRequest(key,d,null,DateTime.MinValue,ref phase);
                    }
                }
            }finally{mutex.ReleaseMutex();}
        }
        return 0;
    }
    internal static int CopyTest(bool enable){
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 1;
        var d=Device.Scan();
        if(d.Pro3D || (!d.Current && !d.CancelOldCopy) || !d.Edk || d.Id!="9924" || (enable?!d.CanCopy:!d.PendingCopy))return 1;
        if(!System.Text.RegularExpressions.Regex.IsMatch(d.DriverKey,@"^\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return 1;
        if(enable && MessageBox.Show("Run the experimental PS4 Pro SDMA0 engine on the next driver start?\n\nThis can hang Windows or interrupt HDMI. Back up your work and prepare Safe Mode recovery. This tests desktop moves and solid fills only. No 3D acceleration or automatic restart.","PS4 Pro 2D test",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
        var now=Device.Scan();
        if(now.Pro3D || now.Instance!=d.Instance || now.DriverKey!=d.DriverKey || (!now.Current && !now.CancelOldCopy) || !now.Edk || (enable?!now.CanCopy:!now.PendingCopy))return 1;
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+d.DriverKey,true)){
            if(key==null || !Object.Equals(key.GetValue("DriverVersion"),d.Version))return 1;
            if(enable)key.SetValue("GladiusCopyOnce",Device.CopyOnce,RegistryValueKind.DWord);
            else key.DeleteValue("GladiusCopyOnce",false);
            key.Flush();
        }
        return 0;
    }
    // Re-evaluate the optional first-install choice on each side of elevation
    // and again immediately before Plug and Play. A stale choice must never
    // silently switch a display-only install to the renderer or vice versa.
    internal static void SelectPayload(Device d,string id,bool freshRender){
        RequireMatch(d,id);
        if(!freshRender)return;
        if(!d.CanInstallFresh3D)throw new InvalidOperationException("3D setup requires an eligible display device with matching firmware. Refresh first.");
        if(d.Liverpool)return; // The base family already uses ps4gpu at Stage 0.
        d.ExplicitRender=true;
        RequireMatch(d,id);
        if(d.Payload!="9924-render")throw new InvalidOperationException("Unexpected 3D package selection.");
    }
    internal static int Elevated(string id,bool freshRender,bool withRequest){
        var phase=InstallResult.Step.Prepare;
        bool restart=false;
        try{
            int result=InstallPackage(id,freshRender,withRequest,ref phase,ref restart);
            return InstallResult.WithRestart(result,restart);
        }
        catch(Exception ex){
            // Keep specific preflight messages, e.g. missing components on
            // minimal images. The parent handles all post-install recovery.
            if(phase<InstallResult.Step.Windows)MessageBox.Show(ex.Message,"Liverpool driver setup");
            return InstallResult.WithRestart(InstallResult.Failure(phase,ex),restart);
        }
    }
    static int InstallPackage(string id,bool freshRender,bool withRequest,ref InstallResult.Step phase,ref bool restart){
        var principal=new WindowsPrincipal(WindowsIdentity.GetCurrent());
        if(!principal.IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("Administrator rights required.");
        var d=Device.Scan(); SelectPayload(d,id,freshRender);
        if(withRequest && ((!d.Liverpool && !d.Select3D) || !(d.CanInstallFresh3D || d.CanInstall3D)))throw new IOException("A guarded first install requires a clean display binding.");
        if(MessageBox.Show("Install the experimental "+(withRequest?"3D driver with a guarded Stage 8 request":d.Select3D?"Gladius x64 3D test driver (Stage 0 first, Stage 8 optional, untested on hardware)":d.Liverpool?"Liverpool WDDM driver (starts in display-only mode)":"1080p display-only driver (no 3D acceleration)")+" on "+d.Name+" (1002:"+d.Id+")?\n\n"+(withRequest?"The first start checks the desktop before the GPU test can be queued. If a clean first install cannot be verified, continue from Stage 0.\n\n":"")+"This replaces the active display driver and uses the console's PS4 UEFI Test certificate. If missing, a new test certificate is created and trusted on this console. Save work and keep a recovery USB ready. A display failure can require Safe Mode. No automatic restart.","Confirm PS4 display driver",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
        foreach(var sid in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid,null),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Liverpool-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir,acl);
        try{
            Verify(d,dir);
            phase=InstallResult.Step.Signing;
            Sign(dir,d.Target,d.Select3D);
            phase=InstallResult.Step.Check;
            var current=Device.Scan();SelectPayload(current,id,freshRender);
            if(current.Service!=d.Service || current.Version!=d.Version || current.Hardware!=d.Hardware || !String.Equals(current.Instance,d.Instance,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Display instance changed during preparation.");
            if(current.Payload!=d.Payload)throw new InvalidOperationException("Package selection changed.");
            using(var mutex=new System.Threading.Mutex(false,@"Global\LiverpoolPs4GpuStageRequest")){
                try{if(!mutex.WaitOne(0))throw new IOException("A driver change is already in progress.");}
                catch(System.Threading.AbandonedMutexException){mutex.ReleaseMutex();throw new IOException("Driver change interrupted. Check startup details.");}
                try{
                    var locked=Device.Scan();SelectPayload(locked,id,freshRender);
                    if(locked.Instance!=current.Instance || locked.DriverKey!=current.DriverKey || locked.Version!=current.Version ||
                       locked.Service!=current.Service || locked.Hardware!=current.Hardware || locked.Payload!=current.Payload)
                        throw new IOException("Display device changed before installation. Refresh first.");
                    bool initial=withRequest && EmptyBeforeInstall();
                    if(current.RecoveryUpgrade!=locked.RecoveryUpgrade || (locked.RecoveryUpgrade &&
                       (locked.Generation!=current.Generation || locked.RecoveryToken!=current.RecoveryToken || withRequest)))
                        throw new IOException("The recovery record changed. Refresh before updating.");
                    if((locked.Liverpool || locked.Select3D) && (locked.ArmPresent || (locked.AttemptHeld && !locked.RecoveryUpgrade)))
                        throw new IOException("A previous GPU test is still armed. Return to Stage 0 and confirm the desktop before updating.");
                    if(current.Liverpool || current.Select3D)DisarmPreviousRequest();
                    bool reboot;
                    phase=InstallResult.Step.Windows;
                    DateTime began=DateTime.UtcNow;
                    if(!UpdateDriverForPlugAndPlayDevices(IntPtr.Zero,current.Hardware,Path.Combine(dir,d.Target+".inf"),1,out reboot)){
                        return InstallResult.Failure(phase,Marshal.GetLastWin32Error());
                    }
                    // The Windows install is complete. A failure in the optional
                    // request must not turn it into a generic install failure.
                    restart=reboot;
                    phase=InstallResult.Step.Inspect;
                    int result=initial?RequestOnFirstInstall(locked,began,ref phase,reboot):
                        withRequest?InstallResult.PreviousState:0;
                    phase=InstallResult.Step.Finish;
                    return result;
                }finally{mutex.ReleaseMutex();}
            }
        }finally{
            try{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
