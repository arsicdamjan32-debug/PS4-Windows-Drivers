// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// Mirror driver/contract/bc250_desktop_route.h at amdgpu-wddm 8e638741.
// Only the compositor's account can publish this decision. A registry
// preference by itself never establishes active GPU composition.
internal struct DesktopRoute {
    const string Router=@"SOFTWARE\amdgpu-wddm\DesktopRouter";
    const string Setting="DwmForceCpu";
    internal int Decision;
    internal uint Error;
    internal int? Preference;
    internal string Live {get{
        switch(Decision){
            case 1:return "GPU  /  RadeonSI";
            case 2:return "CPU  /  selected";
            case 3:return "CPU  /  driver switches closed";
            case 4:return "CPU  /  GPU open failed 0x"+Error.ToString("X8");
            case -1:return "Unverified session record";
            default:return "No compositor record";
        }
    }}
    internal string Summary {get{
        return "Desktop    "+Live+"     /     Saved    "+(Preference==1?"CPU":Preference==0?"Prefer GPU":"Unconfirmed")+
            ((Preference==1 && Decision==1) || (Preference==0 && Decision==2)?"    /    Restart pending":"");
    }}
    internal static DesktopRoute Decode(int session,string owner,uint[] record){
        var invalid=new DesktopRoute{Decision=-1};
        if(session<=0 || !String.Equals(owner,"S-1-5-90-0-"+session.ToString(System.Globalization.CultureInfo.InvariantCulture),StringComparison.Ordinal) ||
           record==null || record.Length!=8 || record[0]!=0x52443242 || record[1]!=1 || record[2]!=32 ||
           record[3]<1 || record[3]>4 || record[4]==0 || record[6]==0 || record[7]!=0)return invalid;
        return new DesktopRoute{Decision=(int)record[3],Error=record[5]};
    }
    static DesktopRoute Session(){
        try{
            using(var process=Process.GetCurrentProcess())
            using(var map=MemoryMappedFile.OpenExisting(@"Local\bc250-desktop-route",MemoryMappedFileRights.Read|MemoryMappedFileRights.ReadPermissions)){
                int session=process.SessionId;
                var owner=(SecurityIdentifier)map.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
                if(owner==null || session<=0 || owner.Value!="S-1-5-90-0-"+session.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    return new DesktopRoute{Decision=-1};
                using(var view=map.CreateViewAccessor(0,32,MemoryMappedFileAccess.Read)){
                    uint[] words=new uint[8];
                    if(view.ReadArray<uint>(0,words,0,8)!=8 || view.ReadUInt32(12)!=words[3] || view.ReadUInt32(24)!=words[6])
                        return new DesktopRoute{Decision=-1};
                    return Decode(session,owner.Value,words);
                }
            }
        }catch(FileNotFoundException){return new DesktopRoute();}
        catch(Exception){return new DesktopRoute{Decision=-1};}
    }
    internal static int? KnownPolicy(object force,object require,object front,bool overrides){
        if(overrides || !Object.Equals(require,0) || !Object.Equals(front,0))return null;
        return Object.Equals(force,0)?0:Object.Equals(force,1)?(int?)1:null;
    }
    static int? Current(RegistryKey key){
        if(key==null)return null;
        foreach(string name in new[]{"CpuUmdPath","HostedUmdPath","HostedClients"})
            if(key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null)return null;
        return KnownPolicy(key.GetValue(Setting),key.GetValue("RequireKmdSwitches"),key.GetValue("DirectFlipFront"),false);
    }
    internal static DesktopRoute Read(Device device){
        if(device==null || !device.Edk || !device.HasRecoveryRecords)return new DesktopRoute();
        var result=Session();
        try{using(var key=Registry.LocalMachine.OpenSubKey(Router))result.Preference=Current(key);}
        catch(Exception){result.Preference=null;}
        return result;
    }
    // Only change the existing kit's machine-wide desktop switch, never its
    // client list, loader paths, KMD switches or application routing policy.
    internal static void Write(int original,int target){
        if((uint)target>1 || original!=1-target)throw new InvalidDataException("Invalid desktop selection.");
        using(var key=Registry.LocalMachine.OpenSubKey(Router,true)){
            if(Current(key)!=original)throw new IOException("Desktop preferences changed. Refresh before continuing.");
            key.SetValue(Setting,target,RegistryValueKind.DWord);key.Flush();
            if(Current(key)!=target)throw new IOException("Cannot confirm the desktop preference. Check Display before restarting.");
        }
    }
}

partial class Dashboard {
    DesktopRoute compositor;
    Label compositorStatus;
    Button desktopGpu,desktopCpu;
    internal static bool DesktopTarget(Device d,Snapshot s,DesktopRoute route,bool gpu){
        if(!d.Edk || !(gpu?d.LatestRender:d.HasRecoveryRecords) || !Install.DisplayKey(d.DriverKey) || route.Preference!=(gpu?1:0))return false;
        if(!gpu)return true; // allow rollback even with the engine stopped
        return route.Decision==2 && d.CanArm && d.Healthy && HardwareReady(d,s) && d.FullConfirmed && d.CurrentStart &&
            d.CurrentEngine && d.EngineUtc<=d.StartUtc && d.StageRead && d.GuardClear && d.ArmMatches && !d.AttemptHeld &&
            !d.InvalidReceipt && !d.StartupProblem && !d.EngineProblem;
    }
    void UpdateDesktopRoute(bool read){
        if(dev==null || compositorStatus==null)return;
        if(read)compositor=DesktopRoute.Read(dev);
        compositorStatus.Text=compositor.Summary;
        bool idle=!probing && !installing && !drawing && active==null && !preview;
        desktopGpu.Enabled=idle && DesktopTarget(dev,live,compositor,true);
        desktopGpu.BackColor=desktopGpu.Enabled?hot:control;
        desktopCpu.Enabled=idle && DesktopTarget(dev,live,compositor,false);
    }
    static bool ReadyToSwitch(Device d,bool gpu){
        var route=DesktopRoute.Read(d);
        if(!gpu)return DesktopTarget(d,new Snapshot(),route,false);
        if(!d.LatestRender || !d.CanArm || !d.FullConfirmed)return false;
        IntPtr handle=Gpu.OpenMonitor(0);
        if(handle==IntPtr.Zero)return false;
        try{
            Diagnostics current;int error;
            return ReadDiagnostics(handle,out current,256,out error)!=0 && DesktopTarget(d,current.Base,route,true);
        }finally{Gpu.CloseMonitor(handle);}
    }
    internal static int DesktopElevated(bool gpu){
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 1;
        Device before=Device.Scan();
        if(!ReadyToSwitch(before,gpu))throw new IOException("The driver or desktop route changed. Refresh first.");
        string choice=gpu?"Prefer experimental GPU composition for every Windows session?\n\nThis can cause a black screen or a startup hang. Keep a recovery USB ready. In Safe Mode use Liverpool --desktop-cpu or restore DwmForceCpu to 1.":
            "Select CPU desktop composition for every Windows session? Game rendering settings stay in place.";
        if(MessageBox.Show(before.Name+"    /    "+before.Version+"\n\n"+choice+"\n\nThis preference persists. Restart Windows to apply it.","Liverpool desktop",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
        using(var guard=new System.Threading.Mutex(false,@"Global\LiverpoolPs4GpuStageRequest")){
            if(!guard.WaitOne(0))throw new IOException("Another graphics startup change is in progress.");
            try{
                Device now=Device.Scan();
                if(before.Instance!=now.Instance || before.DriverKey!=now.DriverKey || before.Version!=now.Version ||
                   before.Generation!=now.Generation || before.StartUtc!=now.StartUtc || !ReadyToSwitch(now,gpu))
                    throw new IOException("Driver state changed. Check Display before continuing.");
                DesktopRoute.Write(gpu?1:0,gpu?0:1);
            }finally{guard.ReleaseMutex();}
        }
        return 0;
    }
    internal static void CheckDesktop(Action<bool,string> check){
        var words=new uint[]{0x52443242,1,32,2,100,1,3,0};const string owner="S-1-5-90-0-2";
        var route=DesktopRoute.Decode(2,owner,words);route.Preference=1;
        check(route.Decision==2 && route.Live.StartsWith("CPU"),"Desktop CPU switch with verified session owner");
        check(DesktopRoute.Decode(1,owner,words).Decision<0 && DesktopRoute.Decode(2,"S-1-5-18",words).Decision<0 &&
            DesktopRoute.Decode(2,owner,new uint[7]).Decision<0,"Reject foreign desktop owner, session and truncated record");
        foreach(int i in new[]{0,1,2,3,4,6,7}){
            uint save=words[i];words[i]=(uint)(i==7?1:0);
            check(DesktopRoute.Decode(2,owner,words).Decision<0,"Invalid desktop field "+i);words[i]=save;
        }
        words[3]=4;words[5]=0x80004005;
        check(DesktopRoute.Decode(2,owner,words).Live.Contains("0x80004005"),"Preserve hosted adapter fallback status");
        check(DesktopRoute.KnownPolicy(1,0,0,false)==1 && DesktopRoute.KnownPolicy(0,0,0,false)==0 &&
            DesktopRoute.KnownPolicy(1,0,1,false)==null && DesktopRoute.KnownPolicy(0,1,0,false)==null &&
            DesktopRoute.KnownPolicy("0",0,0,false)==null && DesktopRoute.KnownPolicy(1,0,0,true)==null &&
            DesktopRoute.KnownPolicy(2,0,0,false)==null,"Refuse unknown policies, value types and overrides");
        var d=new Device{Id="9924",Marker="MCFG",Service="ps4gpu",Version=Device.ProVersion,Stage="8",Healthy=true,Bound=true,
            DriverKey=@"{4d36e968-e325-11ce-bfc1-08002be10318}\0001",Firmware=true,TestMode=true,SupportedOS=true,
            FullConfirmed=true,StageRead=true,GuardClear=true,ArmMatches=true,EngineUtc=DateTime.UtcNow,StartUtc=DateTime.UtcNow};
        var s=new Snapshot{Caps=7,Power=1,Pci=0x99241002};
        check(DesktopTarget(d,s,route,true),"Eligible Stage 8 desktop");
        d.AttemptHeld=true;check(!DesktopTarget(d,s,route,true),"Block desktop switch under crash guard");d.AttemptHeld=false;
        d.FullConfirmed=false;check(!DesktopTarget(d,s,route,true),"Refuse saved or unconfirmed Stage 8");d.FullConfirmed=true;
        s.Power=4;check(!DesktopTarget(d,s,route,true),"Refuse desktop switch in D3");s.Power=1;
        route.Decision=4;check(!DesktopTarget(d,s,route,true),"Do not re-enable a failed desktop UMD");
        route.Preference=0;d.Stage="0";d.AttemptHeld=true;d.Bound=false;d.Healthy=false;
        check(DesktopTarget(d,new Snapshot(),route,false),"CPU recovery in Safe Mode with an inactive GPU");
        d.Ambiguous=true;check(!DesktopTarget(d,s,route,false),"Never edit another adapter's route");
    }
    async void SwitchDesktop(bool gpu){
        if(preview || active!=null || probing || drawing || installing)return;
        try{
            RefreshDevice();
            if(!ReadyToSwitch(dev,gpu)){notice.Text="Wait for a confirmed Stage 8 desktop and select Refresh.";return;}
            if(gpu){
                // Test GPU engines in separate normal-user clients. The elevated
                // helper checks the driver again and never starts game code.
                if(MessageBox.Show(this,"Run x64 OpenGL and D3D11 checks before requesting GPU composition? A pass cannot guarantee DWM compatibility.","Test desktop prerequisites",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
                SetTesting(true);int generation=deviceGeneration;
                foreach(int index in new[]{0,2}){
                    var result=await ProbeOne(index,generation);
                    if(IsDisposed || Disposing)return;
                    if(result==null || !ProbeSucceeded(index,result)){
                        notice.Text=apiNames[index]+" check failed. Desktop unchanged. See Graphics tests.";return;
                    }
                }
            }
            installing=true;SetTesting(false);UpdateDesktopRoute(false);
            int exit=await Task.Run(()=>{
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,gpu?"--desktop-gpu":"--desktop-cpu"){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                    p.WaitForExit();return p.ExitCode;
                }
            });
            if(IsDisposed || Disposing)return;
            UpdateDesktopRoute(true);
            notice.Text=exit==2?"Desktop setting canceled.":exit==0 && compositor.Preference==(gpu?0:1)?
                "Preference saved. Restart Windows, then check the active desktop route here.":"Could not confirm the desktop preference. Refresh before restarting.";
        }catch(Exception e){if(!IsDisposed)Error(e);}
        finally{installing=false;SetTesting(false);if(!IsDisposed && !Disposing)UpdateDesktopRoute(true);}
    }
}
