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
            if(!Gpu.Digest(file).Equals(part[2],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Wrong or changed package file: "+part[1]+". Extract the complete driver ZIP again.");
            if(part[1]==d.Target+".sys")sys=true;
            if(part[1]==d.Target+".inf")inf=true;
        }
        if(!sys || !inf)throw new InvalidDataException("Missing package definition.");
    }
    internal static void RequireMatch(Device d,string id){
        if(d.Reason!="")throw new InvalidOperationException(d.Reason);
        if(!d.Edk || d.Id!=id)throw new InvalidOperationException("The detected adapter changed. Refresh and try again.");
    }
    static void Sign(string dir,string service,bool pro3D){
        string path=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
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
                }
            }
        }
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
    internal static int Elevated(string id){
        var principal=new WindowsPrincipal(WindowsIdentity.GetCurrent());
        if(!principal.IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("Administrator rights required.");
        var d=Device.Scan(); RequireMatch(d,id);
        if(MessageBox.Show("Install the experimental "+(d.Select3D?"Gladius x64 3D test driver (Stage 0 first, Stage 8 optional, untested on hardware)":d.Liverpool?"Liverpool WDDM driver (starts in display-only mode)":"1080p display-only driver (no 3D acceleration)")+" on "+d.Name+" (1002:"+d.Id+")?\n\nThis replaces the active display driver and uses the console's PS4 UEFI Test certificate. If missing, a new test certificate is created and trusted on this console. Save work and keep a recovery USB ready. A display failure can require Safe Mode. No automatic restart.","Confirm PS4 display driver",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
        foreach(var sid in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid,null),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Liverpool-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir,acl);
        try{
            Verify(d,dir);Sign(dir,d.Target,d.Select3D);
            var current=Device.Scan();RequireMatch(current,id);
            if(current.Service!=d.Service || current.Version!=d.Version || current.Hardware!=d.Hardware || !String.Equals(current.Instance,d.Instance,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Display instance changed during preparation.");
            if(current.Payload!=d.Payload)throw new InvalidOperationException("Package selection changed.");
            if(current.Liverpool || current.Select3D)DisarmPreviousRequest();
            bool reboot;
            if(!UpdateDriverForPlugAndPlayDevices(IntPtr.Zero,current.Hardware,Path.Combine(dir,d.Target+".inf"),1,out reboot)){
                int error=Marshal.GetLastWin32Error();
                throw new InvalidOperationException("Windows rejected the driver (0x"+error.ToString("X8")+"). "+new System.ComponentModel.Win32Exception(error).Message+"\nSee Windows\\INF\\setupapi.dev.log.");
            }
            return reboot?3:0;
        }finally{
            try{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
