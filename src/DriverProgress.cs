using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

// The elevated helper owns consent and Plug and Play. Its exit code alone
// cannot tell us which device and version Windows actually started.
internal sealed class DriverProgress : Form {
    internal enum State { Cancelled, Error, Unconfirmed, Restart, Bound, Requested }
    internal sealed class Outcome {
        internal readonly State Status;
        internal readonly string Title;
        internal string Next;
        internal readonly bool Remind;
        internal Outcome(State status,string title,string next,bool remind=false){
            Status=status;Title=title;Next=next;Remind=remind;
        }
    }
    static string VersionFor(Device plan){return plan.Target=="ps4gpu"?plan.RenderVersion:Device.DisplayVersion;}
    internal static Outcome Evaluate(Device plan,Device now,int exit,bool guided,DateTime began,uint caps,uint power){
        bool needsRestart=InstallResult.RestartRequired(exit);
        exit=InstallResult.Result(exit);
        if(exit==2)return new Outcome(State.Cancelled,"Installation cancelled","No driver was requested from Windows. You can return to GPU setup later.");
        bool same=now.Edk && !now.Excluded && plan.Id==now.Id && plan.Instance.Length!=0 &&
            String.Equals(plan.Instance,now.Instance,StringComparison.OrdinalIgnoreCase);
        bool selected=same && String.Equals(plan.Target,now.Service,StringComparison.OrdinalIgnoreCase) && now.Version==VersionFor(plan);
        bool started=selected && now.Healthy && now.Bound && (!now.DeviceProblem.HasValue || now.DeviceProblem==0);
        const string uncertain="Save a report and check Device Manager before restarting or trying again.";
        if(!InstallResult.Completed(exit)){
            string detail=InstallResult.Detail(exit)+". ";
            if(!InstallResult.AfterWindows(exit)){
                if(InstallResult.Phase(exit)==InstallResult.Step.Windows)
                    detail+=@"Check Windows\INF\setupapi.dev.log. ";
                return new Outcome(State.Error,selected?"Driver selected, setup incomplete":"Driver setup failed",detail+uncertain);
            }
            // Windows accepted the driver. A separate request can fail after
            // PnP succeeded. Never imply a retry, a safe reboot or live 3D.
            bool stage0=started && now.LatestRender && now.Stage=="0" && now.ReadyDesktop &&
                now.EngineIdle && !now.EngineProblem && !now.StartupProblem && !now.ResetPending &&
                !now.InvalidReceipt && !now.FullStart && now.StartUtc>=began && now.EngineUtc>=began &&
                InstallResult.Phase(exit)!=InstallResult.Step.Restore;
            string title=stage0?"Driver started at Stage 0":started?"Driver started, check GPU setup":"Windows accepted the driver";
            if(!started)detail+=same?now.PnpStatus+". ":"The display device changed. ";
            if(needsRestart || now.DeviceProblem==14)detail+="A Windows restart is pending. ";
            if(started && now.AttemptHeld && now.Stage=="8")
                detail+="Save a report and use Return to Stage 0. Do not repeat Stage 8.";
            else if(started && now.Stage=="0" && !now.AttemptHeld && !now.ArmPresent && !now.ResetPending &&
                !now.EngineProblem && !now.StartupProblem && !now.InvalidReceipt && !now.FullStart && !now.Queued &&
                !now.QueuePending && !needsRestart && InstallResult.Phase(exit)!=InstallResult.Step.Restore)
                detail+="Do not reinstall. Keep the desktop active for two minutes, then refresh GPU setup and save a report.";
            else detail+="Do not reinstall. "+uncertain;
            return new Outcome(State.Unconfirmed,title,detail);
        }
        if(!same)return new Outcome(State.Unconfirmed,"Display device changed",uncertain);
        if(exit==Install.InstalledRequest){
            if(!guided || !selected || !now.LatestRender || now.Stage!="8" || !now.InstallReceipt || now.InvalidReceipt ||
               now.AttemptHeld || now.EngineProblem || now.StartupProblem || (now.ArmPresent && !now.ArmMatches) ||
               now.RequestUtc<began || (!started && !now.InstallNeedsRestart))
                return new Outcome(State.Unconfirmed,"Stage 8 could not be confirmed","Do not repeat the request. "+uncertain);
            return new Outcome(now.InstallNeedsRestart?State.Restart:State.Requested,
                now.InstallNeedsRestart?"Stage 8 saved, restart required":"Stage 8 request saved",now.StartupAdvice(caps,power));
        }
        // A previous ps4gpu may still be healthy and count as Device.Current.
        // Never confirm that as the new package, or write a reminder for it.
        bool restart=needsRestart || now.DeviceProblem==14;
        const string reboot="Save your work and restart Windows once. Wait two minutes, reopen Liverpool and check GPU setup.";
        if(!started){
            bool previous=String.Equals(plan.Service,now.Service,StringComparison.OrdinalIgnoreCase) && plan.Version==now.Version;
            if(restart && (selected || previous) && (now.DeviceProblem==14 || now.Healthy) &&
               !now.AttemptHeld && !now.ArmPresent && now.Stage!="8")
                return new Outcome(State.Restart,"Windows requires a restart","The new driver is still unconfirmed. "+reboot);
            return new Outcome(State.Unconfirmed,"Driver change unconfirmed",now.PnpStatus+Environment.NewLine+uncertain);
        }
        bool render=plan.Target=="ps4gpu";
        if(render && (now.Stage!="0" || now.ArmPresent || now.FullStart || now.QueuePending || now.Queued ||
           (now.CurrentEngine && now.EngineProblem) || (now.CurrentStart && now.StartupProblem) ||
           (now.AttemptHeld && !now.RecoveryRequested)))
            return new Outcome(State.Unconfirmed,"Check the startup record","Windows selected the driver but Stage 0 is unconfirmed. "+uncertain);
        bool remind=guided && render && !now.AttemptHeld && !now.RecoveryRequested;
        string next=restart?reboot:"Keep the desktop active for two minutes, then refresh GPU setup.";
        if(remind)next=reboot+" The guided Stage 8 prompt requires a confirmed Stage 0 desktop.";
        if(!render)next+=" This package provides display output only.";
        return new Outcome(restart?State.Restart:State.Bound,restart?"Windows requires a restart":
            render?"Stage 0 driver detected":"Display driver detected",next,remind);
    }

    static readonly Color Accent=Color.FromArgb(230,14,60),Muted=Color.FromArgb(188,188,194),Success=Color.FromArgb(65,204,151);
    readonly Label heading;
    readonly TextBox details;
    readonly Panel[] bars=new Panel[3];
    readonly Button done,report;
    bool completed;
    Label Line(string text,int x,int y,int width,int height,float size,Color ink,bool bold){
        var label=new Label{Text=text,Bounds=new Rectangle(x,y,width,height),TextAlign=ContentAlignment.MiddleLeft,
            UseMnemonic=false,AutoEllipsis=true,ForeColor=ink,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel)};
        Controls.Add(label);return label;
    }
    Button Command(string label,int left,DialogResult response,Color shade){
        var b=new Button{Text=label,Bounds=new Rectangle(left,253,143,38),DialogResult=response,FlatStyle=FlatStyle.Flat,
            ForeColor=Color.White,BackColor=shade,Enabled=false,Cursor=Cursors.Hand,Font=new Font("Segoe UI",13,FontStyle.Bold,GraphicsUnit.Pixel)};
        b.FlatAppearance.BorderSize=0;Controls.Add(b);return b;
    }
    internal DriverProgress(Device plan){
        Text="Liverpool   /   Display driver";StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        ShowInTaskbar=false;MinimizeBox=MaximizeBox=false;AutoScaleMode=AutoScaleMode.None;
        BackColor=Color.FromArgb(19,19,21);ClientSize=new Size(668,314);
        Line(plan.Name+"      /      "+plan.Target+"  "+VersionFor(plan),24,15,620,24,14,Muted,true);
        heading=Line("",22,42,624,44,24,Color.White,true);
        string[] names={"01   Verify package","02   Windows setup","03   Check driver"};
        for(int i=0;i<3;i++){
            int x=24+i*209;bars[i]=new Panel{Bounds=new Rectangle(x,103,201,4)};Controls.Add(bars[i]);
            Line(names[i],x,112,200,25,14,Muted,true);
        }
        details=new TextBox{Bounds=new Rectangle(24,148,620,82),ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,AccessibleName="Installation details",
            ForeColor=Color.White,BackColor=BackColor,BorderStyle=BorderStyle.None,Font=new Font("Segoe UI",15,FontStyle.Regular,GraphicsUnit.Pixel)};
        Controls.Add(details);
        Line("Select text and press Ctrl+C to copy.",24,233,620,17,12,Muted,false);
        report=Command("Save report",347,DialogResult.Retry,Color.FromArgb(54,54,58));report.Visible=false;
        done=Command("Done",501,DialogResult.OK,Accent);
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(!completed && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
        };
        Phase(0,"Checking the driver files","Liverpool is matching the package to your console and verifying each file before asking for administrator approval.");
    }
    internal void Phase(int index,string title,string text){
        heading.Text=title;details.Text=text;
        for(int i=0;i<3;i++)bars[i].BackColor=i<index?Success:i==index?Accent:Color.FromArgb(61,61,66);
    }
    internal void Complete(Outcome state){
        completed=true;heading.Text=state.Title;details.Text=state.Next;
        Color shade=state.Status==State.Bound?Success:state.Status==State.Cancelled?Muted:
            state.Status==State.Error||state.Status==State.Unconfirmed?Accent:Color.FromArgb(255,175,77);
        foreach(var bar in bars)if(bar.BackColor==Accent)bar.BackColor=shade;
        report.Visible=report.Enabled=state.Status!=State.Cancelled;
        done.Enabled=true;AcceptButton=CancelButton=done;done.Select();
    }
    internal static DriverProgress Preview(bool partial=false){
        var d=Device.Identify(@"PCI\VEN_1002&DEV_9924\1");d.Service="ps4gpu";d.Version=d.RenderVersion;
        var f=new DriverProgress(d);f.Phase(2,"","");
        d.Healthy=d.Bound=true;d.Marker="PS4F";d.Stage="0";
        f.Complete(partial?Evaluate(d,d,InstallResult.Failure(InstallResult.Step.Verify,new IOException()),true,DateTime.UtcNow,0,0):
            new Outcome(State.Bound,"Stage 0 driver detected","Keep the desktop active for two minutes, then refresh GPU setup."));
        return f;
    }
    internal static void Check(Action<bool,string> check){
        var plan=Device.Identify(@"PCI\VEN_1002&DEV_9924\1");
        var now=Device.Identify(plan.Instance);
        now.Service="ps4dod";now.Version=Device.DisplayVersion;now.Healthy=now.Bound=true;now.Marker="MCFG";
        DateTime began=DateTime.UtcNow;
        Func<int,Outcome> evaluate=code=>Evaluate(plan,now,code,true,began,0,0);
        check(evaluate(0).Status==State.Bound && !evaluate(0).Remind,"Verify installed Pro display without scheduling Stage 8");
        plan.Service="ps4gpu";plan.Version=now.Version="1.1.0.7";now.Service="ps4gpu";now.Stage="0";
        check(now.Current && evaluate(0).Status==State.Unconfirmed && !evaluate(0).Remind,"Previous supported driver cannot pass installation");
        check(evaluate(3).Status==State.Restart && !evaluate(3).Remind,"Keep pending reboot separate from verified upgrade");
        now.Version=Device.ProVersion;
        check(evaluate(0).Status==State.Bound && evaluate(0).Remind,"Guided setup on verified Stage 0");
        check(evaluate(2).Status==State.Cancelled && evaluate(1).Status==State.Error,"Cancel and helper failure remain distinct");
        foreach(int native in new[]{1,2,3,8,unchecked((int)0xe0000228),unchecked((int)0x800b0109)}){
            int failed=InstallResult.Failure(InstallResult.Step.Windows,native);
            check(!InstallResult.AfterWindows(failed) && evaluate(failed).Status==State.Error &&
                evaluate(failed).Next.Contains(native.ToString("X8")),"Distinguish Windows update failure 0x"+native.ToString("X8"));
        }
        int denied=InstallResult.Failure(InstallResult.Step.Publish,new UnauthorizedAccessException());
        int verify=InstallResult.Failure(InstallResult.Step.Verify,new IOException());
        check(evaluate(denied).Status==State.Unconfirmed && evaluate(denied).Next.Contains("0x80070005") &&
            evaluate(denied).Next.Contains("Do not reinstall") && !evaluate(denied).Remind,"Access failure after successful PnP does not trigger reinstall");
        now.EngineUtc=now.StartUtc=began;now.EngineIdle=now.DesktopConfirmed=true;now.StartLevel=0;
        now.ObserveArm(null,null,null,null,0);
        check(evaluate(verify).Title.Contains("Stage 0") && evaluate(verify).Next.Contains("verification") &&
            !evaluate(verify).Next.Contains("setupapi"),"Distinguish a healthy Stage 0 desktop from request failure");
        foreach(int incomplete in new[]{verify,InstallResult.PreviousState,InstallResult.ExistingRequest,InstallResult.NotReady}){
            int pending=InstallResult.WithRestart(incomplete,true);
            check(InstallResult.AfterWindows(pending) && InstallResult.Result(pending)==incomplete &&
                evaluate(pending).Status==State.Unconfirmed && evaluate(pending).Next.Contains("pending") &&
                !evaluate(pending).Remind,"Keep separate restart indication without authorization to restart");
        }
        now.Stage="8";now.ObserveArm(23,23,0x107,23,0);
        check(!evaluate(verify).Remind && evaluate(verify).Next.Contains("Return to Stage 0"),"Retain matched previous start after setup");
        int reads=0,delay=0;
        check(Install.ReadBinding(plan,()=>{reads++;return now;},ms=>delay+=ms)==now && reads==1 && delay==0,"Stop immediately for a held attempt");
        now.Stage="0";now.ObserveArm(null,null,null,null,0);
        now.StartUtc=now.EngineUtc=DateTime.MinValue;now.DesktopConfirmed=now.EngineIdle=false;
        reads=0;
        check(Install.ReadBinding(plan,()=>++reads==1?new Device():now,ms=>delay+=ms)==now && reads==2 && delay==100,
            "Wait for display re-enumeration without reinstalling");
        reads=delay=0;now.NoState=true;
        Install.ReadBinding(plan,()=>{if(++reads==2)now.NoState=false;return now;},ms=>delay+=ms,true);
        check(reads==2 && delay==100 && !now.NoState,"Wait for the first generation before preparing a receipt");
        reads=delay=0;
        Install.ReadBinding(plan,()=>{reads++;return new Device();},ms=>delay+=ms);
        check(reads==6 && delay==2500,"Bound the wait for an unavailable display");
        now.Service="ps4dod";check(evaluate(0).Status==State.Unconfirmed,"Refuse incorrect display service");now.Service="ps4gpu";
        now.Id="9920";check(evaluate(0).Status==State.Unconfirmed,"Refuse changed PCI identity");now.Id="9924";
        now.Instance+="X";check(evaluate(0).Status==State.Unconfirmed,"Refuse a different display instance");now.Instance=plan.Instance;
        now.Bound=false;check(evaluate(0).Status==State.Unconfirmed,"Refuse unbound package");
        now.Healthy=false;now.DeviceProblem=52;check(evaluate(3).Status==State.Unconfirmed,"Failed signature blocks restart advice");
        now.DeviceProblem=14;now.NoState=now.TestMode=now.Firmware=now.SupportedOS=true;
        check(evaluate(0).Status==State.Restart && !evaluate(0).Remind,"Code 14 requires a restart without a success claim");
        now.Stage="8";now.InstallReceipt=true;now.RequestUtc=began.AddSeconds(-1);
        check(evaluate(Install.InstalledRequest).Status==State.Unconfirmed,"Reject previous Stage 8 receipt");
        now.RequestUtc=began;
        check(evaluate(Install.InstalledRequest).Status==State.Restart,"Recognize a new guarded request awaiting restart");
        check(evaluate(InstallResult.WithRestart(Install.InstalledRequest,true)).Status==State.Restart,
            "Windows restart indication survives first-install receipt");
        now.InvalidReceipt=true;
        check(evaluate(Install.InstalledRequest).Status==State.Unconfirmed,"Reject inconsistent Stage 8 receipt");
    }
}

partial class Dashboard {
    string lastInstall="";
    async Task RunDriverInstall(DriverProgress progress,Device plan,bool guided,bool fresh){
        bool request=guided && (fresh || plan.CanInstall3D);
        DriverProgress.Outcome state;
        lastInstall="";
        try{
            await Task.Run(()=>{Install.SigningHost();Install.Verify(plan);});
            if(progress.IsDisposed || IsDisposed)return;
            // Release the open monitor before Windows replaces the device.
            timer.Stop();
            if(monitor!=IntPtr.Zero){Gpu.CloseMonitor(monitor);monitor=IntPtr.Zero;}
            install.Text="Installing…";
            progress.Phase(1,"Waiting for Windows setup","Check the administrator and driver confirmation prompts. Windows may briefly blank the display. Keep this window open until setup finishes.");
            DateTime began=DateTime.UtcNow;
            int exit=await Task.Run(()=>{
                var command=request?(fresh?"--install-render-8 ":"--install-8 "):"--install ";
                try{
                    using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,command+plan.Id){
                        UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})){
                        if(p==null)throw new IOException("Windows could not start the driver installer.");
                        p.WaitForExit();return p.ExitCode;
                    }
                }catch(Win32Exception ex){if(ex.NativeErrorCode==1223)return 2;throw;}
            });
            if(progress.IsDisposed || IsDisposed)return;
            lastInstall="Installer this session    "+DateTime.UtcNow.ToString("u")+"    "+InstallResult.Detail(exit)+
                "    Windows restart requested="+InstallResult.RestartRequired(exit);
            if(InstallResult.AfterWindows(exit)){
                startupTicks=0;setupPrompted=true;
                progress.Phase(2,"Checking the active driver","Reading the device instance, service, version and startup record from Windows.");
            }
            var current=await Task.Run(()=>InstallResult.AfterWindows(exit)?
                Install.ReadBinding(plan,Device.Scan,System.Threading.Thread.Sleep):Device.Scan());
            if(progress.IsDisposed || IsDisposed)return;
            installing=false;DisplayDevice(current);
            state=DriverProgress.Evaluate(plan,current,exit,guided,began,live.Caps,live.Power);
            lastInstall+="    "+state.Title;
            if(InstallResult.AfterWindows(exit)){
                try{
                    if(File.Exists(SetupFile))File.Delete(SetupFile);
                    if(state.Remind){
                        Directory.CreateDirectory(Path.GetDirectoryName(SetupFile));
                        using(var writer=new StreamWriter(new FileStream(SetupFile,FileMode.CreateNew,FileAccess.Write,FileShare.None)))
                            writer.Write(plan.SetupStamp(DateTime.UtcNow));
                    }
                }catch(Exception ex){
                    if(!(ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException))throw;
                    state.Next+=" Setup could not update the reminder. Check GPU setup manually.";
                }
            }
        }catch(Exception ex){
            state=new DriverProgress.Outcome(DriverProgress.State.Error,"Setup interrupted",ex.Message);
            if(!IsDisposed && !progress.IsDisposed){
                installing=false;
                try{RefreshDevice();}catch(Exception){state.Next+=" Refresh failed. Check Device Manager before restarting.";}
            }
        }finally{if(!IsDisposed && !Disposing)timer.Start();}
        if(progress.IsDisposed || IsDisposed)return;
        result.Text=state.Title+". "+state.Next;notice.Text=state.Next;
        progress.Complete(state);
    }
}
