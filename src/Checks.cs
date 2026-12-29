using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
internal static class Checks {
    static void Word(byte[] a,int pos,int value){Array.Copy(BitConverter.GetBytes(value),0,a,pos,4);}
    static void FixChecksum(byte[] a){a[9]=0;int sum=0;foreach(byte v in a)sum+=v;a[9]=unchecked((byte)-sum);}
    // Synthetic v1 descriptors with zero-filled bodies. These never leave the host test.
    static byte[] Store(bool pro){
        int[] sizes={16768,16768,8576,16768,16768,pro?8192:6144,4200,4200};
        int total=116;foreach(int size in sizes)total+=size+256;
        var a=new byte[total];Array.Copy(Encoding.ASCII.GetBytes("PS4F"),a,4);Word(a,4,total);a[8]=1;
        Array.Copy(Encoding.ASCII.GetBytes("PS4UEFPS4GPUFW"),0,a,10,14);Array.Copy(a,16,a,36,8);
        Word(a,44,1);Word(a,48,total-36);
        int offset=116;
        for(int i=0;i<8;i++){
            Word(a,52+i*8,offset-36);Word(a,56+i*8,sizes[i]+256);
            Word(a,offset,sizes[i]+256);Word(a,offset+4,i<5?44:i==5?52:48);Word(a,offset+8,1);
            Word(a,offset+12,i<6?0x20007:0x10002);Word(a,offset+20,sizes[i]);Word(a,offset+24,256);
            offset+=sizes[i]+256;
        }
        FixChecksum(a);return a;
    }
    static byte[] StartRecord(string did,int level){
        var data=new byte[72];Word(data,0,0x50533401);Word(data,4,(Convert.ToInt32(did,16)<<16)|0x1002);
        Word(data,8,3);Word(data,16,level);Word(data,20,1920);Word(data,24,1080);Word(data,28,7680);
        Array.Copy(BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()),0,data,32,8);
        if(level!=8){Word(data,40,581);Word(data,48,1020);Word(data,56,724);Word(data,64,123*1024*1024);}
        return data;
    }
    internal static void CheckStartupFailures(Action<bool,string> check){
        foreach(string did in new[]{"9920","9922","9923","9924"}){
            var d=Device.Identify(@"PCI\VEN_1002&DEV_"+did+@"\1");
            if(d.Excluded)continue;
            d.Service="ps4gpu";d.Version=d.RenderVersion;d.Stage="8";d.Marker="PS4F";
            d.Bound=d.Healthy=d.Firmware=d.SupportedOS=d.TestMode=true;
            foreach(int state in new[]{4,6}){
                var failed=StartRecord(did,8);Word(failed,8,state);Word(failed,12,unchecked((int)0xc0000185));
                d.ReadStart(failed);d.EngineUtc=d.StartUtc.AddMilliseconds(-1);
                check(d.CurrentStart && d.StartupProblem,"Current failed startup fixture "+did);
                string advice=d.StartupAdvice(7,1),status=d.BootStatus(7,1);
                check(advice.Contains("Save a report") && advice.Contains("Stage 0") && !advice.Contains("Run GPU tests"),
                    "Current startup failure overrides live test advice "+did+" / "+state);
                check(status.StartsWith("Live WDDM Stage 8") && status.Contains("Save a report") && !status.Contains("Verify with Draw test"),
                    "Retain live state and failed startup guidance "+did+" / "+state);
            }
            d.ReadStart(StartRecord(did,8));d.EngineUtc=d.StartUtc.AddMilliseconds(-1);d.EngineProblem=true;
            check(d.StartupAdvice(7,1).Contains("Save a report") && d.BootStatus(7,1).Contains("Stage 0") && !d.BootStatus(7,1).Contains("Verify with Draw test"),
                "Current engine failure overrides live test advice "+did);
            d.StartUtc=d.EngineUtc=DateTime.MinValue;
            check(d.StartupAdvice(7,1).Contains("Run GPU tests") && d.BootStatus(7,1).Contains("Verify with Draw test"),
                "Previous startup failure cannot override current live state "+did);
        }
    }
    static bool Has(Control root,string label,bool enabled=false){
        if(!root.Visible)return false;
        if(root.Text==label && (!enabled || root.Enabled))return true;
        foreach(Control c in root.Controls)if(Has(c,label,enabled))return true;
        return false;
    }
    static void Capture(Form form,Bitmap bmp,string path){
        Application.DoEvents();using(var g=Graphics.FromImage(bmp))g.Clear(form.BackColor);
        foreach(Control child in form.Controls)if(child.Visible)child.DrawToBitmap(bmp,child.Bounds);
        bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
    }
    static void CheckInstallRequest(Device current,Action<bool,string> check){
        var old=Device.Identify(current.Instance);
        old.Hardware=current.Hardware;old.Marker="PS4F";old.Firmware=old.SupportedOS=old.TestMode=true;
        old.DeviceProblem=28;
        check(old.CanInstallFresh3D && old.Reason=="","Eligible missing package before display class assignment");
        old.HasDriverKey=true;check(!old.CanInstallFresh3D && old.Reason!="","Reject failed install with a driver key");
        old.HasDriverKey=false;old.DeviceProblem=43;
        check(!old.CanInstallFresh3D && old.Reason!="","Reject problem 43 as a clean device");
        old.DeviceProblem=0;old.Service="BasicDisplay";old.Healthy=true;
        DateTime began=DateTime.UtcNow.AddSeconds(-5);
        var d=Device.Identify(current.Instance);d.Hardware=current.Hardware;d.Firmware=d.SupportedOS=d.TestMode=true;
        d.Marker="PS4F";d.Version=d.RenderVersion;d.Service="ps4gpu";d.Stage="0";d.DriverKey=current.DriverKey;
        d.DeviceProblem=14;d.NoState=true;
        check(Install.InitialTarget(old,d,began),"First PnP install can require a restart");
        d.ReadReceipt(17,17,DateTime.UtcNow.ToFileTimeUtc());d.InstallReceipt=true;d.Stage="8";
        check(d.InstallNeedsRestart && !d.SecondRestartReady && d.StageAdvice.Contains("Restart once"),"No previous generation, single restart to begin");
        d.Firmware=false;check(!d.InstallNeedsRestart,"First restart needs matching firmware");d.Firmware=true;
        d.ReadReceipt(17,18,DateTime.UtcNow.ToFileTimeUtc());check(!d.InstallNeedsRestart,"Reject mismatched first-install receipt");
        d.ReadReceipt(null,null,null);d.InstallReceipt=false;d.Stage="0";d.DeviceProblem=10;
        check(!Install.InitialTarget(old,d,began),"Do not arm a failed PnP start");
        d.NoState=false;d.DeviceProblem=0;d.Healthy=d.Bound=true;d.Generation=current.Generation;
        d.ReadStart(StartRecord(d.Id,0));d.EngineIdle=true;d.EngineUtc=d.StartUtc.AddMilliseconds(-20);
        d.ObserveArm(null,null,null,null,0);
        check(Install.InitialTarget(old,d,began),"Bind confirmed desktop to first-install request");
        check(!Install.InitialTarget(old,d,d.StartUtc.AddSeconds(1)),"Pre-install records cannot authorize setup");
        d.ObserveArm(null,null,263,23,0);check(!Install.InitialTarget(old,d,began),"Retain interrupted attempt guard");
        d.ObserveArm(null,17,null,null,0);check(!Install.InitialTarget(old,d,began),"Retain previous full-table arm");
        d.ObserveArm(null,null,null,null,1);d.DesktopConfirmed=false;
        d.DriverKey="invalid";check(!Install.InitialTarget(old,d,began),"Reject malformed display class path");d.DriverKey=current.DriverKey;
        d.Firmware=false;check(!Install.InitialTarget(old,d,began),"Require firmware after binding");d.Firmware=true;
        d.Version=d.Liverpool?"1.0.12.0":"1.1.0.7";check(!Install.InitialTarget(old,d,began),"Block direct request on prior version");d.Version=d.RenderVersion;
        check(Install.InitialTarget(old,d,began),"May save request while first desktop is confirming");
        d.Stage="8";d.ObserveArm(17,null,null,null,1);d.InstallReceipt=true;d.ReadReceipt(17,17,d.EngineUtc.ToFileTimeUtc());
        check(d.WaitingForInstall && !d.FirstRestartReady && !d.SecondRestartReady,"Same-tick request still waits for confirmation");
        d.DesktopConfirmed=true;d.ObserveArm(17,null,null,null,0);
        check(d.FirstRestartReady && !d.SecondRestartReady,"Same-tick receipt with confirmed idle desktop");
        d.EngineIdle=false;check(!d.FirstRestartReady,"Reject same-tick engine activity");d.EngineIdle=true;
        d.ReadReceipt(17,17,d.EngineUtc.AddMilliseconds(10).ToFileTimeUtc());
        check(d.FirstRestartReady,"Install receipt may precede desktop confirmation");
        d.InstallReceipt=false;check(!d.FirstRestartReady,"Ordinary request cannot predate confirmation");
        d.InstallReceipt=true;d.ReadReceipt(17,17,d.EngineUtc.AddMilliseconds(-10).ToFileTimeUtc());
        check(!d.FirstRestartReady && !d.SecondRestartReady,"Never repeat restart after unqueued install request");
    }
    static void CheckSetupDialog(Form dialog,string output,string label,Action<bool,string> check){
        using(dialog)using(var bitmap=new Bitmap(dialog.ClientSize.Width,dialog.ClientSize.Height)){
            dialog.StartPosition=FormStartPosition.Manual;dialog.Location=new Point(-10000,-10000);
            dialog.Opacity=0;dialog.ShowInTaskbar=false;dialog.Show();Capture(dialog,bitmap,output);
            check(Has(dialog,label,true),"Setup dialog   /   "+label);
        }
    }
    internal static int Run(string output){
        var log=new StringBuilder();
        Action<bool,string> check=(ok,name)=>{log.AppendLine((ok?"PASS  ":"FAIL  ")+name); File.WriteAllText(output,log.ToString());if(!ok)throw new Exception(name);};
        CheckStartupFailures(check);
        GraphicsEnvironmentChecks.Run(check);
        check(Dashboard.RateLabel(new Dashboard.Mode{N=1,D=1})=="Refresh unspecified" && Dashboard.RateLabel(new Dashboard.Mode{N=60,D=0})=="Refresh unspecified","Reject sentinel and invalid rates");
        check(Dashboard.RateLabel(new Dashboard.Mode{N=60000,D=1001})=="59.94 Hz","Preserve fractional target rate");
        check(Dashboard.GameType(Application.ExecutablePath)=="64-bit","Detect game process architecture");
        check(Dashboard.WowTestAvailable(0) && Dashboard.WowTestAvailable(1) && Dashboard.WowTestAvailable(2) &&
            Dashboard.WowTestAvailable(4) && !Dashboard.WowTestAvailable(3) && !Dashboard.WowTestAvailable(5),"Exercise x86 D3D9 while preserving x64-only D3D12 and optional CPU comparisons");
        check(Dashboard.ExitDetail(0,1).Contains("handoff") && Dashboard.ExitDetail(0,30).Contains("normally"),"Short-lived launchers");
        check(Dashboard.ExitDetail(unchecked((int)0xc0000135),0.5).Contains("0xC0000135") && Dashboard.ExitDetail(unchecked((int)0xc000007b),1).Contains("architecture"),"Missing and invalid DLL status");
        string fault="<Event><EventData><Data Name='AppName'>GeometryDash.exe</Data><Data Name='ModuleName'>ps4gpu_gl.dll</Data><Data Name='ExceptionCode'>c0000005</Data><Data Name='AppPath'>private</Data></EventData></Event>";
        string detail=Dashboard.FaultDetail(fault,"geometrydash.exe");
        check(detail.Contains("ps4gpu_gl.dll") && detail.Contains("0xC0000005") && !detail.Contains("private"),"Selected game event and redaction");
        check(Dashboard.FaultDetail(fault,"other.exe")=="" && !Dashboard.FaultDetail(fault.Replace("ps4gpu_gl.dll","private/module.dll"),"GeometryDash.exe").Contains("private"),"Reject unrelated events and paths");
        string filtered=fault.Replace("<Event>","<Event><System><Provider Name='Application Error'/><EventID>1000</EventID><TimeCreated SystemTime='2026-12-26T12:00:05Z'/></System>").Replace("</EventData>","<Data Name='ModuleVersion'>1.2.3.4</Data><Data Name='FaultingOffset'>000000000000babe</Data><Data Name='ProcessId'>0x2a</Data></EventData>");
        DateTime started=new DateTime(2026,12,26,12,0,0,DateTimeKind.Utc);
        check(Dashboard.FaultDetail(filtered,"GeometryDash.exe",42,started).Contains("0xBABE"),"Crash offset for this launch");
        check(Dashboard.FaultDetail(filtered,"GeometryDash.exe",41,started)=="" && Dashboard.FaultDetail(filtered,"GeometryDash.exe",42,started.AddSeconds(8))=="","Reject wrong process and earlier event");
        check(Device.Registration(null,"ps4gpu_gl.dll")=="no registration" && Device.Registration(new[]{@"D:\other\ps4gpu_gl.dll"},"ps4gpu_gl.dll")=="unexpected location","Check registration without loading files");
        string recordPath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)),"ps4-start.bin");
        if(File.Exists(recordPath)){
            var proDevice=Device.Identify(@"PCI\VEN_1002&DEV_9924&REV_01");
            proDevice.ReadStart(File.ReadAllBytes(recordPath));
            check(proDevice.StartFrames=="581" && proDevice.StartReport.Contains("724 regions copied") &&
                proDevice.StartVolume==4096.0.ToString("N1")+" MiB","Decode native startup record and 64-bit byte count");
        }
        const string adapterText="PS4 D3D11 needs full WDDM. Check D3D11 driver registration. / DXGI [D3D11 UMD";
        string dx12=GlProbe.AdapterFailure("dx12",adapterText);
        check(dx12.Contains("PS4 D3D12 needs") && dx12.Contains("D3D12 driver registration") && dx12.Contains("D3D11 UMD") &&
            dx12.EndsWith("(adapter list truncated)]") && GlProbe.AdapterFailure("dx12",dx12)==dx12,
            "Keep D3D11 inventory in D3D12 diagnostics and label truncation once");
        check(GlProbe.AdapterFailure("dx",adapterText+"]")==adapterText+"]","Preserve complete D3D11 adapter inventory");
        DriverProgress.Check(check);
        SetupLog.Check(check);
        CheckSetupDialog(DriverProgress.Preview(),output+".install-progress.png","Done",check);
        CheckSetupDialog(DriverProgress.Preview(true),output+".install-partial.png","Save report",check);
        check(SetupProbe.Describe(new Device())==100 && SetupProbe.Describe(new Device{Ambiguous=true})==101,"Offline and conflicting setup detection");
        var snapshot=new byte[28];Word(snapshot,0,unchecked((int)0x99240001u));Word(snapshot,4,2048);Word(snapshot,8,2048);
        Word(snapshot,12,1920);Word(snapshot,16,2);Word(snapshot,20,1);
        check(Device.ReadProReport(snapshot).Contains("consistent    IRQ MSI") && Device.ReadProReport(snapshot).Contains("POST missing"),"Decode Pro read-only snapshot");
        Word(snapshot,8,512);check(Device.ReadProReport(snapshot).Contains("check reservation"),"Detect conflicting Pro VRAM sizes");
        snapshot[0]=5;check(Device.ReadProReport(snapshot)=="","Refuse unknown Pro snapshot format");
        Array.Resize(ref snapshot,40);snapshot[0]=2;Word(snapshot,8,2048);Word(snapshot,28,1);
        Word(snapshot,32,2);Word(snapshot,36,1);
        check(Device.ReadProReport(snapshot).Contains("SDMA0 halted    SDMA1 HALT clear"),"Pro engine handoff states");
        Word(snapshot,36,0);Word(snapshot,28,0);
        check(Device.ReadProReport(snapshot).Contains("check mapping") && Device.ReadProReport(snapshot).Contains("SDMA1 unavailable"),"Unavailable Pro engine state");
        Word(snapshot,36,3);check(Device.ReadProReport(snapshot)=="","Reject invalid engine state");
        Array.Resize(ref snapshot,28);check(Device.ReadProReport(snapshot)=="","Reject truncated Pro snapshot");
        var acpi=new byte[60];
        Array.Copy(Encoding.ASCII.GetBytes("MCFG"),acpi,4);acpi[4]=60;
        Array.Copy(Encoding.ASCII.GetBytes("PS4EFIPS4MCFG "),0,acpi,10,14);
        int sum=0;foreach(byte v in acpi)sum+=v;acpi[9]=unchecked((byte)-sum);
        check(Device.MarkerOf(acpi)=="MCFG","42EDK II MCFG");
        acpi[11]++;check(Device.MarkerOf(acpi)=="","Invalid firmware checksum");
        acpi[9]--;check(Device.MarkerOf(acpi)=="","Wrong ACPI OEM");
        foreach(string invalid in new[]{"PCI\\VEN_1002&DEV_9921&REV_01","PCI\\VEN_1002&DEV_99230&REV_01","PCI\\VEN_8086&DEV_9924","USB\\VEN_1002&DEV_9922",""})
            check(!Device.Identify(invalid).Found,"Reject "+invalid);
        foreach(string did in new[]{"9920","9922","9923","9924"}){
            var unit=Device.Identify(@"pci\ven_1002&dev_"+did+@"&subsys_abcd1002\1");
            check(unit.Found && unit.Id==did && unit.Name.Contains(did=="9923"?"Slim":did=="9924"?"Pro":"Fat"),"Map "+did+" to "+unit.Name);
            unit.Healthy=true;unit.Service="BasicDisplay";unit.SupportedOS=true;unit.TestMode=true;
            check(unit.Reason!="","Block missing firmware "+did);
            unit.Marker="MCFG";unit.TestMode=false;
            check(unit.Reason!="","Block unsigned configuration "+did);
            unit.TestMode=true;check(unit.Reason!="","Reject missing hardware ID "+did);
            unit.Hardware=Device.HardwareId(did,new[]{@"PCI\VEN_1002&DEV_9921",@"PCI\VEN_1002&DEV_"+did+"&SUBSYS_00111002&REV_21"});
            if(Device.ProOnly && did!="9924"){
                bool blocked=false;
                try{Install.RequireMatch(unit,did);}catch(InvalidOperationException){blocked=true;}
                check(blocked && unit.Reason.Contains("PS4 Pro only"),"Pro-only installation guard "+did);
                unit.Bound=unit.Healthy=unit.Firmware=true;unit.Version="1.0.10.0";unit.Service="ps4gpu";
                check(!unit.Wddm && !unit.CanRender && !unit.CanArm,"Pro-only stage guard "+did);
                blocked=false;
                try{Install.Verify(unit);}catch(InvalidOperationException){blocked=true;}
                check(blocked,"Pro-only package guard "+did);
                continue;
            }
            check(SetupProbe.Describe(unit)==30000+int.Parse(did),"Setup identifies PCI, EDK and test mode for "+did);
            Install.RequireMatch(unit,did);
            bool mismatch=false;try{Install.RequireMatch(unit,did=="9923"?"9924":"9923");}catch(InvalidOperationException){mismatch=true;}
            check(mismatch,"Re-check selection "+did);
            Install.Verify(unit);
            check(unit.Target==(did!="9924"?"ps4gpu":"ps4dod"),"Verified package "+did);
            bool wrong=false;
            try{Install.SelectPayload(unit,did,true);}catch(InvalidOperationException){wrong=true;}
            check(wrong && !unit.ExplicitRender,"No first-install renderer without matching Pro firmware "+did);
            if(did=="9924"){
                unit.CheckStore(Store(true));
                Install.SelectPayload(unit,did,true);
                check(unit.ExplicitRender && unit.Payload=="9924-render" && unit.Target=="ps4gpu","First-install guided Pro render selection");
                Install.Verify(unit);
                unit.PendingCopy=true;check(unit.Reason!="" && !unit.Select3D,"Fresh install must recheck pending copy");
                unit.PendingCopy=false;unit.ExplicitRender=false;unit.CheckStore(null);
            }
            unit.Bound=true;check(unit.CanRender==(did!="9924") && unit.Reason!="","Stage and reinstall guard "+did);
            unit.Healthy=true;unit.Version="1.0.0.1";unit.Service="ps4dod";unit.Bound=!unit.Liverpool;
            if(did!="9923")check(unit.Upgrade && unit.Reason=="","Update earlier display package "+did);
            if(did=="9923"){
                unit.Service="ps4gpu";unit.Bound=true;unit.Version="1.0.2.1";unit.Stage="8";
                check(!unit.Upgrade && !unit.CanArm && unit.Reason!="","Require stage 0 before Slim update");
                unit.Stage="0";check(unit.Upgrade && unit.Reason=="","Allow stage 0 Slim update");
            }
            unit.Service=unit.Target;unit.Version=unit.Liverpool?"1.0.3.0":"1.0.0.2";unit.Bound=true;
            unit.Stage="8";unit.CheckStore(Store(!unit.Liverpool));
            check(!unit.CanArm && unit.Upgrade==!unit.Liverpool,"Previous release stage guard "+did);
            unit.Stage="0";
            check(unit.Upgrade && unit.Reason=="" && !unit.CanArm,"Upgrade from v0.1 "+did);
            unit.Version=unit.Liverpool?"1.0.4.0":"1.0.0.3";
            check(unit.Upgrade && !unit.CanArm && !unit.Current,"Upgrade Test 1 at stage 0 "+did);
            unit.Stage="8";check(unit.Upgrade==!unit.Liverpool,"Test 1 stage 8 guard "+did);
            unit.Version=unit.Liverpool?"1.0.5.0":"1.0.0.4";
            if(!unit.Liverpool){check(unit.Upgrade && !unit.CanCopy,"Upgrade Pro test 2");unit.Version="1.0.0.5";
                unit.PendingCopy=true;check(unit.CancelOldCopy && unit.Reason!="","Cancel older Pro 2D request before upgrade");
                unit.PendingCopy=false;check(unit.Upgrade && unit.Reason=="" && !unit.Offer3D,"Upgrade v0.4 Pro display first");
                unit.Version="1.0.0.6";unit.PendingCopy=true;check(unit.CancelOldCopy && !unit.Offer3D,"v0.5 Pro pending copy");
                unit.PendingCopy=false;check(unit.Upgrade && !unit.Offer3D,"v0.5 display upgrade first");
                unit.Version="1.0.0.7";unit.PendingCopy=true;check(unit.CancelOldCopy && unit.Reason!="","v0.6 pending copy");
                unit.PendingCopy=false;check(unit.Upgrade && !unit.Offer3D,"v0.6 display upgrade");unit.Version="1.0.0.8";
                unit.PendingCopy=true;check(unit.CancelOldCopy && !unit.CanInstall3D,"Cancel display .8 copy before upgrading");
                unit.PendingCopy=false;check(unit.Upgrade,"Display .8 upgrade");unit.Version=Device.DisplayVersion;
                unit.Firmware=true;
                check(unit.ProDisplayService && unit.Offer3D && unit.Target=="ps4gpu","Keep the Pro display service and probe while offering WDDM");
                check(SetupProbe.Describe(unit)==79924,"Setup shows a Pro with firmware, EDK and Test Mode");
                unit.Firmware=false;}
            if(unit.Liverpool){
                check(!unit.CanArm && !unit.Upgrade,"Old 1.0.5.0 driver cannot arm "+did);
                unit.Stage="0";check(unit.Upgrade,"Upgrade 1.0.5.0 at stage zero "+did);
                unit.Version="1.0.6.0";unit.Stage="8";
                check(!unit.CanArm && !unit.Upgrade && unit.Reason!="","Block active v0.4 stage "+did);
                unit.Stage="0";check(unit.Upgrade && unit.Reason=="","Upgrade v0.4 at Stage 0 "+did);
                unit.Version="1.0.7.0";unit.Stage="8";check(!unit.CanArm && !unit.Upgrade,"v0.5 active "+did);
                unit.Stage="0";check(unit.Upgrade,"v0.5 upgrade "+did);
                unit.Version="1.0.8.0";unit.Stage="8";check(!unit.CanArm && !unit.Upgrade,"v0.6 active "+did);
                unit.Stage="0";check(unit.Upgrade,"v0.6 upgrade "+did);
                unit.Version="1.0.9.0";unit.Stage="8";check(!unit.CanArm && !unit.Upgrade,"v0.7 active "+did);
                unit.Stage="0";check(unit.Upgrade,"v0.7 upgrade "+did);unit.Version="1.0.12.0";
            }
            var record=StartRecord(did,0);unit.ReadStart(record);
            check(unit.LastStart.Contains("display only") && unit.StartFrames=="581" && unit.StartReport.Contains("724 regions copied"),"Startup record despite stage 8 request "+did);
            unit.ReadStart(StartRecord(did,8));check(unit.Liverpool?unit.LastStart.Contains("WDDM stage 8") && unit.StartFrames=="":unit.LastStart=="","Full WDDM restricted "+did);
            unit.ReadStart(StartRecord(did=="9923"?"9924":"9923",0));check(unit.StartReport=="","Ignore mismatched startup ID "+did);
            Word(record,8,4);Word(record,12,unchecked((int)0xc0000018));unit.ReadStart(record);
            check(unit.LastStart.Contains("0xC0000018"),"Startup failure code "+did);
            Word(record,8,3);Word(record,36,-1);unit.ReadStart(record);check(unit.LastStart=="","Invalid timestamp "+did);
            Array.Resize(ref record,68);unit.ReadStart(record);check(unit.StartReport=="","Truncated startup record "+did);
            var table=Store(!unit.Liverpool);unit.CheckStore(table);
            check(unit.Firmware && unit.CanArm==unit.Liverpool && !unit.Upgrade,"Stage gate and model firmware "+did);
            if(!unit.Liverpool){
                check(unit.CanInstall3D && unit.Target=="ps4gpu" && unit.Reason=="" && !unit.CanArm,"Opt in from healthy Pro display driver");
                Install.Verify(unit);
                unit.PendingCopy=true;check(!unit.CanInstall3D && unit.Reason!="","Block competing SDMA test");unit.PendingCopy=false;
                unit.Service="ps4gpu";unit.Version="1.1.0.0";unit.Stage="8";
                check(unit.CanRender && !unit.CanArm && !unit.Upgrade && unit.Reason!="","Allow reset but block active v0.4 Pro WDDM upgrade");
                unit.Stage="0";check(unit.Upgrade && unit.Reason=="" && unit.Payload=="9924-render","Pro WDDM upgrade selects renderer");
                Install.Verify(unit);
                unit.Version="1.1.0.1";check(unit.Upgrade && !unit.CanArm,"v0.5 Pro upgrade");
                unit.Stage="8";check(!unit.Upgrade && unit.CanRender,"v0.5 Pro reset only");
                unit.Version="1.1.0.2";check(!unit.Upgrade && !unit.CanArm,"v0.6 Pro reset only");
                unit.Stage="0";check(unit.Upgrade && unit.Select3D,"v0.6 Pro upgrade");
                unit.Version="1.1.0.3";check(unit.Upgrade && !unit.CanArm,"v0.7 Pro upgrade");
                unit.Stage="8";check(!unit.Upgrade && unit.CanRender && !unit.CanArm,"v0.7 Pro reset only");
                unit.Version="1.1.0.4";unit.Stage="8";check(!unit.Upgrade && !unit.CanRequest8 && unit.StageAdvice.Contains("Stage 0"),"v0.8.1 Pro recovery");
                unit.Stage="0";check(unit.Upgrade,"Pro 1.1.0.4 update from Stage 0");
                unit.Version="1.1.0.5";unit.Stage="8";unit.ReadStart(StartRecord(did,8));
                check(unit.Current && unit.CanRender && unit.CanArm && !unit.CanCopy && unit.LastStart.Contains("WDDM stage 8"),"Pro WDDM 3D route");
            }
            {
                unit.Stage="8";
                byte[] step=new byte[24];Word(step,0,0x50534701);Word(step,4,(Convert.ToInt32(did,16)<<16)|0x1002);Word(step,8,4);
                BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(step,16);
                Word(step,12,unchecked((int)0xc0000001));unit.ReadEngine(step);check(unit.EngineReport.Contains("GFX ring    failed 0xC0000001"),"Preserve GFX failure after fallback");
                Word(step,12,259);unit.ReadEngine(step);check(unit.EngineReport.Contains("incomplete"),"Unfinished engine test");
                Word(step,8,10);unit.ReadEngine(step);check(unit.EngineProblem && unit.EngineReport.Contains("BAR5"),"BAR mapping diagnostic "+did);
                Word(step,8,11);Word(step,12,-1);unit.ReadEngine(step);check(unit.EngineReport.Contains("Display timing") && unit.StageAdvice.Contains("Stage 0"),"Timing rejection "+did);
                Word(step,8,9);Word(step,12,0);unit.ReadEngine(step);unit.ReadStart(StartRecord(did,0));
                check(!unit.MayQueue,"Never restart on a missing guard "+did);
                unit.ObserveArm(42,42,null,null,0);
                check(unit.SecondRestartReady && !unit.FirstRestartReady,"Only offer second restart after confirmation "+did);
                check(unit.MayQueue && !unit.CanRequest8 && unit.StageAdvice.Contains("restart once more"),"Confirmed and matched request "+did);
                unit.ObserveArm(42,null,null,null,0);Word(step,8,0);unit.ReadEngine(step);
                check(!unit.CanRequest8 && unit.StageAdvice.Contains("no queued start"),"Unqueued display-only report "+did);
                unit.ReadReceipt(42,42,DateTime.UtcNow.ToFileTimeUtc());unit.EngineUtc=unit.StartUtc.AddMilliseconds(-1);
                check(unit.FirstRestartReady && !unit.SecondRestartReady && !unit.BootStatus(0,0).Contains("Requested 8"),"Saved request on a display-only boot "+did);
                check(unit.StageAdvice.Contains("Step 1 of 2"),"First restart for a new verified request "+did);
                unit.ReadReceipt(42,42,unit.EngineUtc.AddSeconds(-1).ToFileTimeUtc());
                check(unit.StageAdvice.Contains("Stop restarting"),"No boot loop on stale request "+did);
                unit.ReadReceipt(42,43,DateTime.UtcNow.ToFileTimeUtc());check(unit.StageAdvice.Contains("inconsistent"),"Reject stale receipt "+did);
                unit.ReadReceipt(null,null,null);unit.ObserveArm(42,null,263,42,0);
                check(unit.AttemptHeld && unit.StageAdvice.Contains("Stage 0"),"Crash guard survives a missing full arm "+did);
                unit.Stage="0";unit.ObserveArm(42,null,null,null,0);check(unit.ReadyToUpgrade && !unit.CanRequest8,"Previous driver ready for update only "+did);
                unit.Generation=new string('a',32);unit.DriverKey=@"{4d36e968-e325-11ce-bfc1-08002be10318}\0001";
                check(!Install.StageTarget(unit,true),"Block outdated Stage 8 target "+did);
                if(did=="9924"){
                    check(unit.Upgrade,"Pro 1.1.0.5 update only after confirmed Stage 0");
                    unit.Version="1.1.0.6";check(unit.Upgrade && unit.Current,"Pro .6 upgrade from stable Stage 0");
                    unit.Version="1.1.0.7";
                    check(unit.Current && unit.Upgrade && !Install.StageTarget(unit,true),"Pro .7 upgrade from stable Stage 0");
                    unit.Version=Device.ProVersion;
                    unit.Stage="8";Word(step,8,9);Word(step,12,259);unit.ReadEngine(step);
                    unit.ObserveArm(42,null,null,null,1);
                    check(unit.QueuePending && !unit.EngineProblem && !unit.SecondRestartReady && !unit.FirstRestartReady && !unit.Queued,"Pro preflight pending never authorizes restart");
                    Word(step,12,0);unit.ReadEngine(step);unit.ObserveArm(42,42,null,null,0);
                    check(!unit.SecondRestartReady,"Require a Pro .7 request receipt before suggesting a second restart");
                    unit.ReadReceipt(42,42,unit.EngineUtc.AddMinutes(-1).ToFileTimeUtc());
                    check(unit.SecondRestartReady,"Pro .7 complete request, matching queue and confirmed desktop");
                    unit.ReadReceipt(null,null,null);
                    Word(step,8,0);Word(step,12,0);unit.ReadEngine(step);
                    unit.Stage="0";unit.ObserveArm(42,null,null,null,0);
                }
                if(unit.Liverpool){
                    unit.Version="1.0.10.0";check(unit.Upgrade && unit.Current,"Retain previous Liverpool at confirmed Stage 0 "+did);
                    unit.Stage="8";check(!unit.Upgrade,"No update with pending .10 request "+did);
                    unit.Stage="0";unit.Version="1.0.11.0";check(unit.Upgrade && unit.Current,"Liverpool .11 update "+did);
                    unit.Version="1.0.12.0";check(unit.Upgrade && unit.Current,"Liverpool .12 update "+did);
                }
                unit.Version=unit.Liverpool?"1.0.12.0":"1.1.0.7";
                unit.ObserveArm(42,null,0x108,42,0);
                check(!unit.Upgrade && unit.RecoveryToken==42 && !unit.RecoveryRequested,"Require explicit recovery "+did);
                unit.ObserveArm(42,null,0x108,42,0,42);
                check(unit.RecoveryUpgrade && unit.Reason=="" && !unit.CanRequest8,"Recovery-only update "+did);
                foreach(int invalid in new[]{-1,0,9,0x100,0x109,0x208,Int32.MaxValue}){
                    unit.ObserveArm(42,null,invalid,42,0,42);check(!unit.RecoveryUpgrade && !unit.Upgrade,"Invalid prior attempt "+did);
                }
                unit.ObserveArm(42,null,8,43,0,42);check(!unit.Upgrade,"Mismatched recovery arm "+did);
                unit.ObserveArm(42,null,null,42,0,42);check(!unit.Upgrade,"Partial recovery record "+did);
                unit.ObserveArm(42,null,8,42,1,42);check(!unit.Upgrade,"Unconfirmed recovery "+did);
                unit.ObserveArm(42,null,null,null,0);
                unit.Version=unit.RenderVersion;check(unit.Current && !unit.Upgrade && Install.StageTarget(unit,true),"Latest renderer ready "+did);
                CheckInstallRequest(unit,check);
                string reminder=unit.SetupStamp(DateTime.UtcNow);
                string earlier=unit.SetupStamp(unit.EngineUtc.AddMinutes(-10));DateTime boot=unit.EngineUtc.AddMinutes(-1);
                check(unit.SetupReadyAt(earlier,boot) && !unit.SetupReadyAt(earlier.Replace(unit.Instance,"other"),boot) &&
                    !unit.SetupReadyAt(earlier.Replace(unit.Version,"wrong"),boot),"Match previous installation to the current console and driver "+did);
                check(!unit.SetupReady(reminder) && !unit.SetupReady(unit.SetupStamp(DateTime.UtcNow.AddDays(-3))) && !unit.SetupReady("bad"),"Block same-boot, expired or malformed setup reminders "+did);
                unit.DriverKey+="x";check(!Install.StageTarget(unit,false),"Reject malformed stage target "+did);
                unit.ResetUtc=DateTime.UtcNow;check(!unit.CanRequest8,"No rearming before reboot "+did);unit.ResetUtc=DateTime.MinValue;
                unit.Stage="8";Word(step,8,9);unit.ReadEngine(step);
                unit.ObserveArm(42,43,null,null,0);check(!unit.MayQueue && !unit.StageAdvice.Contains("restart once more"),"Reject stale request "+did);
                unit.ObserveArm(42,42,263,42,0);check(!unit.MayQueue && unit.StageAdvice.Contains("Stage 0"),"Respect crash guard "+did);
                Word(step,8,12);Word(step,12,unchecked((int)0xc0000184));unit.ReadEngine(step);
                foreach(int held in new[]{0x107,0x108}){
                    unit.ObserveArm(42,42,held,42,0);
                    check(unit.StageState.Contains(held==0x107?"engine startup record":"adapter reset") &&
                          unit.StageAdvice.Contains("Return to Stage 0") && !unit.MayQueue && !unit.CanRequest8 && !unit.SecondRestartReady,
                          "Explain a handled attempt with zero unconfirmed starts "+did+" / "+held.ToString("X"));
                }
                unit.ObserveArm(42,42,0x108,41,0);
                check(!unit.HandledAttempt && !unit.StageState.Contains("adapter reset"),"Do not attribute another request to this boot "+did);
                Word(step,8,9);Word(step,12,0);unit.ReadEngine(step);
                unit.ObserveArm(42,42,null,null,1);check(!unit.MayQueue,"Require durable start confirmation "+did);
                unit.ObserveArm(42,42,null,null,0);
                unit.StartUtc=DateTime.MinValue;check(!unit.MayQueue && !unit.StageAdvice.Contains("restart once more"),"Ignore stale stored records "+did);
                var early=StartRecord(did,0);Word(early,8,2);unit.ReadStart(early);
                check(unit.StageAdvice.Contains("Wait for desktop"),"Require desktop confirmation "+did);
                Word(step,8,8);unit.ReadEngine(step);unit.ReadStart(StartRecord(did,8));
                check(!unit.Queued && unit.EngineReport.Contains("Full WDDM") && unit.StageAdvice.Contains("Draw test"),"Second boot WDDM "+did);
                Word(step,12,259);unit.ReadEngine(step);check(unit.StageAdvice.Contains("Stage 0"),"Prefer failure over older successful record "+did);
                Word(step,8,12);Word(step,12,unchecked((int)0xc0000034));unit.ReadEngine(step);check(unit.EngineProblem,"Request read error "+did);
                Word(step,8,13);unit.ReadEngine(step);check(unit.EngineProblem && unit.EngineReport.Contains("MSI"),"MSI refusal "+did);
                Word(step,8,14);unit.ReadEngine(step);check(unit.EngineProblem && unit.EngineReport.Contains("POST"),"Scanout refusal "+did);
                Word(step,12,0);unit.ReadEngine(step);check(unit.EngineReport=="" && !unit.Queued,"Reject successful preflight error record "+did);
                Word(step,8,15);unit.ReadEngine(step);check(unit.EngineReport.Contains("recovery archive") && !unit.EngineProblem && !unit.Queued,"Recovery completed "+did);
                var archive=(byte[])step.Clone();Word(archive,0,0x50535201);Word(archive,8,0x108);Word(archive,12,42);unit.ReadArchive(archive);
                check(unit.RecoveryReport.Contains("Stage 8"),"Archived record "+did);Word(archive,8,0x308);unit.ReadArchive(archive);
                check(unit.RecoveryReport=="","Invalid recovery archive "+did);
                Word(step,8,16);unit.ReadEngine(step);check(unit.EngineReport=="" && !unit.EngineProblem && !unit.Queued,"Reject unknown step "+did);
                Word(step,8,4);Word(step,4,unchecked((int)(did=="9923"?0x99241002u:0x99231002u)));unit.ReadEngine(step);check(unit.EngineReport=="","Reject other console engine record");
            }
            if(!unit.Liverpool){
                unit.CheckStore(Store(false));check(!unit.CanArm,"No Pro WDDM with Liverpool microcode");
                unit.Version="1.0.6.0";unit.Stage="8";
                check(!unit.CanArm && !unit.Upgrade && unit.Reason!="","Block active v0.4 stage "+did);
                unit.Stage="0";check(!unit.Upgrade && !unit.CanRender && unit.Reason!="","Reject Fat and Slim v0.4 driver on Pro");
                unit.Version="1.0.10.0";check(!unit.CanRender && !unit.CanArm,"Wrong WDDM family blocked");
                unit.Service="ps4dod";unit.Version=Device.DisplayVersion;unit.CheckStore(table);
            }
            unit.CopyReady=true;check(unit.CanCopy==!unit.Liverpool,"Restrict copy test to Pro "+did);
            unit.PendingCopy=true;check(!unit.CanCopy,"No duplicate copy test "+did);unit.PendingCopy=false;
            unit.CheckStore(Store(unit.Liverpool));check(!unit.CanCopy,"No copy test with wrong firmware "+did);check(!unit.Firmware && !unit.CanArm && unit.StoreStatus.Contains("RLC"),"Reject wrong RLC "+did);
            table[9]++;unit.CheckStore(table);check(!unit.Firmware,"Bad PS4F checksum "+did);
            Word(table,60,80);FixChecksum(table);unit.CheckStore(table);check(!unit.Firmware,"Reject overlapping entries "+did);
            Word(table,60,-4);FixChecksum(table);unit.CheckStore(table);check(!unit.Firmware,"Reject offset overflow "+did);
            table=Store(!unit.Liverpool);Word(table,116+12,0);FixChecksum(table);unit.CheckStore(table);check(!unit.Firmware,"Reject incompatible IP "+did);
            unit.Ambiguous=true;check(!unit.CanRender && !unit.Edk && unit.Reason!="","Block ambiguous hardware "+did);
        }
        var d=Device.Scan();check(!d.Found,"Development PC has no PS4 GPU");
        check(System.Runtime.InteropServices.Marshal.SizeOf(typeof(Dashboard.Diagnostics))==256,"ABI 2 wire size");
        var a1=new Dashboard.Diagnostics{Start=1,Sample=501,Base=new Dashboard.Snapshot{Pci=0x99241002,Power=1,Caps=7},Flags=5,CopyBatches=50,CopyWaitUs=1000};
        var a2=a1;a2.Sample+=10000000;a2.CopyBatches+=20;a2.CopyWaitUs+=460;
        check(Dashboard.Interval(a1,a2)==1 && Dashboard.CopyWait(a1,a2)==23 && Dashboard.Delta(100,160,1)==60,"Driver rates and mean fence latency");
        a2.Start++;check(Dashboard.Interval(a1,a2)<0 && Dashboard.CopyWait(a1,a2)<0,"Reject rates after a driver restart");
        a2.Start--;a2.Base.Power=4;check(Dashboard.Interval(a1,a2)<0 && Dashboard.Delta(100,99,1)<0 && Dashboard.Delta(100,101,0)<0,"Suppress D3, rollback and zero intervals");
        var fixture=Device.Identify(@"PCI\VEN_1002&DEV_9924");
        var record2=new byte[64];Word(record2,0,0x50534801);Word(record2,4,unchecked((int)0x99241002));Word(record2,8,0x7ff);
        Word(record2,16,2048);Word(record2,20,2200);Word(record2,24,1125);Word(record2,28,7680);Word(record2,36,2);
        Word(record2,40,1920);Word(record2,44,1080);BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(record2,48);Word(record2,56,7680);
        fixture.ReadHandoff(record2);check(fixture.HandoffTiming && fixture.Handoff.Contains("MSI"),"This-boot EDK2 timing and MSI evidence");
        Word(record2,20,2199);fixture.ReadHandoff(record2);check(!fixture.HandoffTiming,"No nominal refresh on wrong total");
        Word(record2,20,2200);Word(record2,60,-1);fixture.ReadHandoff(record2);check(!fixture.HandoffTiming && fixture.Handoff.Contains("FFFFFFFF"),"Preserve failed start without reporting timing");
        Word(record2,4,unchecked((int)0x99231002));fixture.ReadHandoff(record2);check(fixture.Handoff=="","Reject foreign handoff record");
        check(Gpu.OpenMonitor(0)==IntPtr.Zero,"No PS4 monitor attached to an unrelated card");
        var msg=new StringBuilder(512);check(Gpu.DrawTest(0,msg)==0,"Reject unrelated render device");
        check(File.Exists(Gpu.StageScript()),"Bundled stage script digests");
        string root=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"0a"));
        Dashboard.CheckSoftwareGl(root,check);
        var cacheFile=Path.Combine(root,"0a",new string('f',62));File.WriteAllBytes(cacheFile,new byte[128]);
        var unrelated=Path.Combine(root,"0a","keep");File.WriteAllText(unrelated,"untouched");
        check(Dashboard.CacheSummary(root).Contains("Last write") && File.Exists(cacheFile),"Read-only shader cache measurement preserves files");
        check(Dashboard.KnownGraphicsName("PS4GPU_GL32.DLL") && !Dashboard.KnownGraphicsName("unknown.dll") && !Dashboard.KnownGraphicsName(@"private\vulkan-1.dll"),"Allow only known module basenames in CPU diagnostics");
        using(var self=System.Diagnostics.Process.GetCurrentProcess()){
            check(Dashboard.ReadGameModules(self.Id,DateTime.MinValue).Contains("changed"),"Skip stale game identities before reading modules");
            string listing=Dashboard.ReadGameModules(self.Id,self.StartTime.ToUniversalTime());
            check(!listing.Contains(@"\") && !listing.Contains("Liverpool.exe") && !listing.Contains("changed"),"Check active process modules without paths");
        }
        check(Dashboard.CacheBytes(root,false)==128,"Only Mesa-style blobs counted");Dashboard.CacheBytes(root,true);
        check(!File.Exists(cacheFile) && File.ReadAllText(unrelated)=="untouched","Preserve non-cache files");
        var window=new FrameWindow();for(int i=0;i<999;i++)window.Push(10);window.Push(100);window.Compute();
        check(window.VeryLow==10 && window.Low>52 && window.Low<53,"Slowest frame intervals");
        for(int i=0;i<2048;i++)window.Push(20);window.Compute();check(window.Fps==50 && window.VeryLow==50,"Fixed frame ring wrap");
        check(System.Runtime.InteropServices.Marshal.SizeOf(typeof(Dashboard.Snapshot))==64,"Snapshot ABI");
        var inherited=new Game{Exe=Application.ExecutablePath,Arguments="--example"}.LaunchInfo(new[]{2,0,0,0,0,0});
        check(inherited.EnvironmentVariables["AMDGPU_WDDM_FRAME_RATE_LIMIT"]=="30" && inherited.Arguments=="--example","Global launch settings");
        var game=new Game{Exe=Application.ExecutablePath,Options=new[]{6,1,1,2,2,1}};
        game.Arguments="--test";var clean=game.CleanLaunch();
        check(clean.Arguments=="" && clean.WorkingDirectory==Path.GetDirectoryName(game.Exe) && !clean.EnvironmentVariables.ContainsKey("AMDGPU_WDDM_FRAME_RATE_LIMIT") && game.Options[0]==6 && game.Arguments=="--test","Clean launch preserves saved settings and game directory");
        File.WriteAllText(Path.Combine(root,"opengl32.dll"),"fixture");
        check(Dashboard.LocalGraphics(Path.Combine(root,"GeometryDash.exe"))=="opengl32.dll","Report local graphics DLL names only");
        check(GameCheck.Scan(Path.Combine(root,"opengl32.dll")).StartsWith("Unable"),"Reject truncated executable without loading it");
        var exe=Path.Combine(root,"test.exe");
        foreach(bool x64 in new[]{false,true}){
            var image=new byte[1024];Word(image,0,0x5a4d);Word(image,60,64);Word(image,64,0x4550);Word(image,68,x64?0x18664:0x1014c);
            int dirs=88+(x64?112:96);Word(image,84,240);Word(image,88,x64?0x20b:0x10b);Word(image,dirs-4,16);
            Word(image,dirs+8,4096);Word(image,dirs+12,40);Word(image,340,4096);Word(image,344,512);Word(image,348,512);
            Word(image,524,4160);Encoding.ASCII.GetBytes("OPENGL32.dll").CopyTo(image,576);File.WriteAllBytes(exe,image);
            check(GameCheck.Scan(exe).Contains("opengl32.dll"),"Read graphics imports for "+(x64?"x64":"x86"));
            Word(image,524,-1);File.WriteAllBytes(exe,image);check(GameCheck.Scan(exe).StartsWith("Unable"),"Reject invalid import range");
        }
        FrameCsv.Check(check);MetricWriterChecks.Run(check);
        PresentChannel.Check(check);
        Dashboard.CheckDesktop(check);
        PowerChecks.Run(root,check);
        var previous=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Game>(@"{""Exe"":""D:\\Games\\demo.exe"",""Options"":[6,1,1,2,2,1]}");
        previous.Validate();
        check(Array.TrueForAll(previous.Render,x=>x==0) && RenderOptions.Parse(new string[7]).Length==7,"Load earlier game and global graphics profiles");
        var advanced=new Game{Exe=Application.ExecutablePath,Arguments="game only",Render=new[]{3,4,4,2,3,8,2}};
        var sharedOptions=new[]{6,1,1,2,2,1};
        var advancedInfo=advanced.LaunchInfo(sharedOptions);
        var renderEnv=advancedInfo.EnvironmentVariables;
        check(renderEnv["PS4_GL_FPS"]=="30" && renderEnv["PS4_WSI_FPS"]=="60" && renderEnv["WGL_SWAP_INTERVAL"]=="2" &&
            renderEnv["PS4_GL_QUEUE"]=="3" && renderEnv["WGL_FORCE_MSAA"]=="4" && renderEnv["PS4_GL_GDI"]=="1" &&
            renderEnv["PS4_GL_REQUIRE_GPU"]=="1" && renderEnv["PS4_WSI_BRIDGE"]=="only" && !renderEnv.ContainsKey("PS4_GL_BRIDGE_ONLY"),"Override GL and Vulkan independently without changing GPU rendering");
        var probeInfo=new System.Diagnostics.ProcessStartInfo{WorkingDirectory=Environment.SystemDirectory};
        RenderOptions.Clean(probeInfo);RenderOptions.CopyToProbe(advancedInfo,probeInfo);
        check(Array.TrueForAll(RenderOptions.Keys,k=>renderEnv[k]==probeInfo.EnvironmentVariables[k]) && probeInfo.Arguments=="" && probeInfo.WorkingDirectory==Environment.SystemDirectory,"Preflight follows render settings without game arguments or search path");
        var renderDefaults=new[]{2,2,3,3,1,18,3};
        var overridden=new Game{Exe=Application.ExecutablePath}.LaunchInfo(sharedOptions,renderDefaults).EnvironmentVariables;
        check(overridden["PS4_GL_FPS"]=="24" && overridden["PS4_WSI_FPS"]=="240" && overridden["WGL_SWAP_INTERVAL"]=="0" &&
            overridden["PS4_GL_QUEUE"]=="2" && overridden["WGL_FORCE_MSAA"]=="8" && overridden["PS4_WSI_BRIDGE"]=="0" &&
            !overridden.ContainsKey("PS4_GL_BRIDGE_ONLY"),"Global API overrides inherited including min and max FPS");
        var normal=new Game{Exe=Application.ExecutablePath}.LaunchInfo(sharedOptions).EnvironmentVariables;
        check(normal["PS4_GL_BRIDGE_ONLY"]=="1" && normal["PS4_WSI_BRIDGE"]=="only" && normal["PS4_GL_FPS"]=="60" && normal["PS4_WSI_FPS"]=="60" && normal["PS4_GL_QUEUE"]=="1","Hardware preset requires both GPU bridges and follows shared frame pacing");
        var noOverrides=advanced.CleanLaunch();
        check(Array.TrueForAll(RenderOptions.Keys,k=>!noOverrides.EnvironmentVariables.ContainsKey(k)),"Clean launch clears all graphics overrides");
        for(int k=0;k<RenderOptions.Count;k++){
            bool valid=true;int count=RenderOptions.Labels[k].Length;
            for(int index=-1;index<=count;index++){
                var candidate=new int[RenderOptions.Count];candidate[k]=index;
                try{RenderOptions.Validate(candidate);if(index<0 || index>=count)valid=false;}
                catch(InvalidDataException){if(index>=0 && index<count)valid=false;}
            }
            check(valid,"Check all profile bounds for "+RenderOptions.Title[k]);
        }
        string path=output+".json";
        foreach(string damaged in new[]{"[{", "[null]", "[{}]"}){
            string backup,broken=path+".bad";
            File.WriteAllText(broken,damaged);
            check(Game.LoadForStartup(broken,out backup).Count==0 && !File.Exists(broken) && File.ReadAllText(backup)==damaged,
                "Preserve damaged game settings without blocking setup");
        }
        Game.Save(path,new List<Game>{advanced});
        check(String.Join("/",Game.Load(path)[0].Render)==String.Join("/",advanced.Render),"Per-game GL and Vulkan round-trip");
        Game.Save(path,new List<Game>{game});Game.Save(path,new List<Game>{game});
        var loaded=Game.Load(path)[0];var info=loaded.LaunchInfo();
        check(info.EnvironmentVariables["GALLIUM_DRIVER"]=="radeonsi" && !info.EnvironmentVariables.ContainsKey("LIBGL_ALWAYS_SOFTWARE") && !info.EnvironmentVariables.ContainsKey("PS4_GL_GDI"),"GPU game requests RadeonSI and removes software flags");
        var expect=new[]{"60","0","1","2","1","0"};
        for(int i=0;i<Game.Names.Length;i++)check(info.EnvironmentVariables["AMDGPU_WDDM_"+Game.Names[i]]==expect[i],Game.Names[i]);
        loaded.Options[0]=1000;bool rejected=false;try{loaded.LaunchInfo();}catch(InvalidDataException){rejected=true;}
        check(rejected,"Out of range setting rejected");
        using(var form=new Dashboard(true)) using(var bmp=new Bitmap(form.ClientSize.Width,form.ClientSize.Height)){
            form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-10000,-10000); form.ShowInTaskbar=false; form.Opacity=0; form.Show(); Application.DoEvents();
            var pro=Device.Identify(@"PCI\VEN_1002&DEV_9924&REV_01");pro.Marker="MCFG";pro.TestMode=true;pro.SupportedOS=true;pro.Service="BasicDisplay";pro.Hardware=@"PCI\VEN_1002&DEV_9924&SUBSYS_01231002";
            pro.Bound=true;pro.Healthy=true;pro.Service="ps4dod";pro.Version=Device.DisplayVersion;
            pro.ReadStart(StartRecord("9924",0));Array.Resize(ref snapshot,40);Word(snapshot,28,1);Word(snapshot,32,2);Word(snapshot,36,2);
            pro.CheckStore(Store(true));pro.ProReport=Device.ReadProReport(snapshot);pro.CopyReady=Device.ValidProbe(snapshot);
            check(pro.CanCopy,"Gladius opt-in available");
            foreach(int pos in new[]{16,20,28,32}){var invalid=(byte[])snapshot.Clone();Word(invalid,pos,0);check(!Device.ValidProbe(invalid),"Reject unsafe handoff field "+pos);}
            var copy=new byte[24];Word(copy,0,Device.CopyOnce);Word(copy,4,6);Word(copy,8,1);
            Array.Copy(BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()),0,copy,16,8);
            check(Device.ReadCopy(copy).Contains("self-test passed"),"Passed SDMA test");
            Word(copy,4,8);check(Device.ReadCopy(copy).Contains("CPU fallback"),"SDMA refused or retired");
            Word(copy,4,9);pro.ObserveCopy(copy);
            check(pro.CopyReport.Contains("unconfirmed") && !pro.CanCopy && !pro.CanInstall3D && !pro.CanInstallFresh3D &&
                pro.Reason.Contains("unconfirmed"),"Block a new test or upgrade while a submitted copy may still run");
            Word(copy,4,8);pro.ObserveCopy(copy);
            check(pro.CanCopy && pro.CanInstall3D,"Retired copy clears the hold");
            pro.ObserveCopy(null);
            Word(copy,4,10);check(Device.ReadCopy(copy)=="","Unknown copy state");
            Word(copy,4,4);check(Device.ReadCopy(copy)=="","Reject transfers before init");
            check(Dashboard.LaunchDevice(pro) && !pro.CanRender,"Allow game launcher on healthy Pro display-only without bypassing 3D guards");
            pro.Ambiguous=true;check(!Dashboard.LaunchDevice(pro),"Block ambiguous console launch");pro.Ambiguous=false;
            form.DisplayDevice(pro);Capture(form,bmp,output+".png");
            CheckSetupDialog(form.InstallOptions(pro),output+".install.png","Install + Stage 8",check);
            check(Has(form,"Gladius display") && !Has(form,"Game profiles") && Has(form,"Test 2D once",true),"Pro diagnostics on Home");
            form.CheckCopyLifecycle(pro,check);
            pro.Service="ps4gpu";pro.Version="1.1.0.5";pro.Stage="8";
            pro.EngineIdle=true;pro.EngineUtc=pro.StartUtc.AddMilliseconds(-1);pro.ObserveArm(42,null,null,null,0);
            pro.ReadReceipt(42,42,DateTime.UtcNow.ToFileTimeUtc());
            form.DisplayDevice(pro);Capture(form,bmp,output+".saved.png");
            check(pro.FirstRestartReady && pro.BootStatus(0,0).Contains("Restart 1 of 2") && !Has(form,"Stage 8",true),"Pro .5 saved request after confirmed desktop");
            check(pro.StartupAdvice(7,1).Contains("Run GPU tests") && !pro.StartupAdvice(7,1).Contains("Restart"),"Live Stage 8 supersedes a saved request");
            pro.Version=Device.ProVersion;pro.ObserveArm(42,42,0x107,42,0);pro.EngineProblem=true;
            check(!Install.StageTarget(pro,false),"Missing display class key cannot offer a recovery write");
            pro.DriverKey=@"{4d36e968-e325-11ce-bfc1-08002be10318}\0001";
            check(Install.StageTarget(pro,false),"Present display class key allows guarded Stage 0 recovery");
            form.DisplayDevice(pro);
            CheckSetupDialog(form.SetupWindow(),output+".setup-held.png","Return to Stage 0",check);
            pro.EngineProblem=false;pro.ObserveArm(42,null,null,null,0);pro.ReadStart(StartRecord("9924",8));
            form.DisplayDevice(pro);Capture(form,bmp,output+".render.png");
            CheckSetupDialog(form.SetupWindow(),output+".setup.png","Return to Stage 0",check);
            check(Has(form,"Stage 8") && !Has(form,"Stage 8",true) && !Has(form,"Test 2D once"),"Avoid replacing an active Stage 8 request");
            check(pro.BootStatus(1,0).StartsWith("Live display only") && pro.BootStatus(7,1).StartsWith("Live WDDM Stage 8"),"Prefer live driver state to the requested stage");
            string[] pages={"","Game profiles","Global Gaming Experience","Performance","Fan response","Driver health","Display","Graphics tests"};
            for(int n=1;n<pages.Length;n++){
                form.SelectPage(n);Capture(form,bmp,output+"."+n+".png");check(Has(form,pages[n]),"Dashboard "+pages[n]);
                if(n==2)form.CheckProfileControls(check,delegate{Capture(form,bmp,output+".advanced.png");});
                if(n==4){check(Has(form,"How to test the fan",true),"Firmware fan test guide");form.CheckCooling(check,delegate{Capture(form,bmp,output+".firmware.png");});}
            }
            CheckSetupDialog(form.RenderEditor(advanced),output+".game-options.png","Inherit all",check);
            form.CheckNavigation(check);Capture(form,bmp,output+".8.png");
            form.SelectPage(9);CheckSetupDialog(form.ClockEditor(pro),output+".clocks.png","Use next launch",check);form.CheckCpu(check);Capture(form,bmp,output+".9.png");
            CheckSetupDialog(form.CoreFixture(),output+".cores.png","Freeze",check);
            CheckSetupDialog(form.CaptureOptions(),output+".capture.png","Cancel",check);
            CheckSetupDialog(form.CpuChanges(),output+".restore.png","Close",check);
            CheckSetupDialog(form.CpuEvidence(true),output+".workers.png","Refresh",check);
            CheckSetupDialog(form.CpuEvidence(false),output+".providers.png","Refresh",check);
            CheckSetupDialog(form.PlaybackFixture(),output+".analysis.png","Longest interval",check);
            for(int tab=1;tab<4;tab++){form.SnapshotCpu(tab);Capture(form,bmp,output+".cpu"+tab+".png");}
            form.SnapshotCpu(0);form.CheckHud(check,output);
            check(Dashboard.BriefResult(0,"OpenGL 1.1 GDI Generic").Contains("CPU OpenGL") && Dashboard.BriefResult(1,"vkEnumeratePhysicalDevices -3").Contains("discovery"),"Explain display-only OpenGL and Vulkan errors");
            form.ExportReport(output+".zip","fixture");
            using(var file=File.OpenRead(output+".zip"))using(var zip=new System.IO.Compression.ZipArchive(file))check(zip.Entries.Count==4,"Diagnostics ZIP");
            form.TestRecovery(root,check);
            form.SelectPage(0);
            form.RememberDraw(pro,"test output");form.DisplayDevice(pro);
            check(form.DrawRecord.Contains("test output"),"Retain draw result across Refresh");
            form.DisplayDevice(new Device());check(form.DrawRecord=="","Clear draw result on hardware change");
            form.RememberDraw(pro,"late result");check(form.DrawRecord=="","Discard late result for removed device");
            form.Hide();
        }
        using(var compact=new Dashboard(true,true))using(var image=new Bitmap(compact.ClientSize.Width,compact.ClientSize.Height)){
            compact.StartPosition=FormStartPosition.Manual;compact.Location=new Point(-10000,-10000);compact.ShowInTaskbar=false;compact.Opacity=0;compact.Show();
            compact.SelectPage(2);Capture(compact,image,output+".compact.png");compact.CheckProfileControls(check,delegate{Capture(compact,image,output+".small-options.png");});
            compact.SelectPage(7);check(Has(compact,"Direct3D 9") && Has(compact,"CPU OpenGL") && Has(compact,"Startup details"),"Small-screen diagnostic actions");compact.Hide();
        }
        check(true,"Pro UI fixture render");
        string cpuGl=GlProbe.RunChild("gl-soft");check(cpuGl.StartsWith("Passed") && cpuGl.Contains("softpipe"),cpuGl);
        string adapters=GlProbe.RunChild("inventory");check(adapters.StartsWith("Failed") && adapters.Contains("DXGI"),adapters);
        const string suffix=" (radeonsi, liverpool, ACO, DRM 3.0, WDDM)";
        string glPro="AMD Gladius (PlayStation 4 Pro)"+suffix,slimGl="AMD Liverpool (PlayStation 4 Slim)"+suffix,baseGl="AMD Liverpool (PlayStation 4)"+suffix;
        foreach(uint pci in new uint[]{0x9920,0x9922,0x9923,0x9924}){
            string expected=pci==0x9924?glPro:pci==0x9923?slimGl:baseGl;
            check(GlProbe.Ps4Renderer(expected,true,pci) && !GlProbe.Ps4Renderer(pci==0x9924?baseGl:glPro,true,pci),"Match RadeonSI renderer and PCI "+pci.ToString("X4"));
        }
        check(!GlProbe.Ps4Renderer(glPro,false,0x9924) && !GlProbe.Ps4Renderer(glPro,true,0) && !GlProbe.Ps4Renderer("llvmpipe",true,0x9923) && !GlProbe.Ps4Renderer("GDI Generic",true,0x9920),"Never count software or unconfirmed OpenGL as hardware");
        check(GlProbe.Complete(0,2,2,0,0,0,true) && GlProbe.Complete(1,3,2,1,0,0,false) && !GlProbe.Complete(1,3,2,1,0,0,true) &&
              !GlProbe.Complete(0,2,1,0,1,0,false) && !GlProbe.Complete(0,2,1,0,0,1,false) && !GlProbe.Complete(2,3,3,0,0,0,false) &&
              !GlProbe.Complete(0,2,1,0,0,0,false),"Require two completed WGL presentations and reject skipped or stale swaps");
        check(GlProbe.IcdRank(0x25,0,32,24,8,24,8)==2 && GlProbe.IcdRank(0x25,0,24,16,0,24,8)==1 &&
            GlProbe.IcdRank(0x65,0,32,24,8,24,8)==0 && GlProbe.IcdRank(0x25,0,24,8,0,24,8)==0 &&
            GlProbe.IcdRank(0x24,0,24,16,0,24,8)==0,"Prefer full-depth ICD, retain Z16 without stencil, reject GDI and single buffer");
        var glChild=new System.Diagnostics.ProcessStartInfo();
        glChild.EnvironmentVariables["MESA_LOADER_DRIVER_OVERRIDE"]="softpipe";glChild.EnvironmentVariables["WGL_FORCE_MSAA"]="8";
        Game.ConfigureGl(glChild,true);
        check(glChild.EnvironmentVariables["GALLIUM_DRIVER"]=="radeonsi" && !glChild.EnvironmentVariables.ContainsKey("MESA_LOADER_DRIVER_OVERRIDE") &&
            !glChild.EnvironmentVariables.ContainsKey("WGL_FORCE_MSAA"),"Use the same OpenGL child environment for probe and game");
        string gl=GlProbe.RunChild("gl-host");check(gl.Contains("Pixel readback and swap calls passed") && gl.Contains("OpenGL x64"),gl);
        foreach(var probe in new[]{"vk-host","dx-host","dx9-host","warp","dx12-host","dx12-warp"}){
            string value=GlProbe.RunChild(probe);check(value.StartsWith("Passed"),probe+"   "+value);
        }
        foreach(var probe in new[]{"gl","vk","dx","dx9","dx12","draw"})check(GlProbe.RunChild(probe).StartsWith("Failed"),"Reject development GPU in PS4 "+probe+" mode");
        foreach(var api in new[]{"gl","vk","dx","dx9"}){
            string result32=GlProbe.RunChild(api+"-host",null,true);
            check(api=="gl"?result32.Contains("OpenGL x86") && result32.StartsWith("Pixel readback"):result32.StartsWith("Passed") && result32.Contains("pixels"),"x86 "+api+"    "+result32);
            check(GlProbe.RunChild(api,null,true).StartsWith("Failed"),"Reject development GPU in x86 "+api+" console mode");
        }
        check(GlProbe.RunChild("dx12",null,true).StartsWith("Unavailable"),"No x86 D3D12 driver in this kit");
        check(Gpu.CheckEngineCounters()==1,"Match PS4 engine LUID and whole game PID, reject collisions and overflow");
        var monitor=Gpu.OpenMonitor(1);check(monitor!=IntPtr.Zero,"Host monitor");
        try{
            Thread.Sleep(1100);int temp,load;Gpu.Sample(monitor,out temp,out load);
            check(temp>=-1 && temp<=1500 && load>=-1 && load<=100,"Host sample (tenths C, GPU %) "+temp+", "+load);
        }finally{Gpu.CloseMonitor(monitor);}
        msg.Clear();int draw=Gpu.DrawTest(1,msg);check(draw==1 && msg.ToString().Contains("1843200 pixels"),msg.ToString());
        return 0;
    }
}
