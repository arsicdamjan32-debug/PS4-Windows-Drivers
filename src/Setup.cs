using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

internal partial class Device {
    // This file is only a reminder. It cannot select a stage or authorize an
    // elevated operation. Match the same adapter and the expected package.
    internal string SetupStamp(DateTime installed){
        return String.Join("|","Liverpool-90",Instance,RenderVersion,installed.ToFileTimeUtc().ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    internal bool SetupReady(string stamp){
        return SetupReadyAt(stamp,DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64()));
    }
    internal bool SetupReadyAt(string stamp,DateTime boot){
        if(!Install.StageTarget(this,true) || String.IsNullOrEmpty(stamp))return false;
        var parts=stamp.Split('|');long raw;
        if(parts.Length!=4 || parts[0]!="Liverpool-90" || !String.Equals(parts[1],Instance,StringComparison.OrdinalIgnoreCase) ||
           parts[2]!=Version || !Int64.TryParse(parts[3],out raw) || raw<=0)return false;
        DateTime installed;
        try{installed=DateTime.FromFileTimeUtc(raw);}catch(ArgumentOutOfRangeException){return false;}
        return installed<boot && boot<=EngineUtc && boot<=StartUtc && installed>ResetUtc &&
            installed>RequestUtc && (DateTime.UtcNow-installed).TotalHours<=48;
    }
}

partial class Dashboard {
    string InstallLabel(){
        if(installing)return "Installing…";
        if(dev.CanInstallFresh3D || dev.CanInstall3D)return "Install + Stage 8";
        if(dev.RecoveryUpgrade)return "Recovery update";
        if(dev.Upgrade)return "Update driver";
        return dev.Bound?"Installed":"Install driver";
    }
    DialogResult ChooseInstall(Device d){
        using(var f=InstallOptions(d))return f.ShowDialog(this);
    }
    internal Form InstallOptions(Device d){
        bool first=d.CanInstallFresh3D || d.CanInstall3D;
        var f=new Form{Text="Liverpool   /   Driver installation",BackColor=bg,ForeColor=white,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(660,354)};
        Caption(f,d.Name,20,10,618,42,15,white,true);
        Caption(f,first?"PS4GPU   /   "+d.RenderVersion:"WDDM   /   EXPERIMENTAL GPU SETUP",22,53,618,22,9,red,true);
        var box=Card(f,20,89,620,116);
        Caption(box,first?"Install + Stage 8":"Guided Stage 8",15,7,580,32,12,white,true);
        Caption(box,first?"Install the 3D package and save a Stage 8 request if Windows binds it on a clean first installation. Otherwise reopen Liverpool after restart to continue from Stage 0.":
            "Install at Stage 0. Restart Windows and reopen Liverpool. A matching, confirmed desktop enables the Stage 8 prompt.",15,39,585,65,10,muted);
        Caption(f,"Keep recovery media ready. This can freeze Windows or leave HDMI blank. Check GPU setup before each restart. The installer never restarts Windows.",22,213,616,64,10,white);
        ActionButton(f,first?"Install + Stage 8":"Guided Stage 8",20,294,195,delegate{f.DialogResult=DialogResult.Yes;},true);
        ActionButton(f,d.CanInstallFresh3D && !d.Liverpool?"Display only":"Install at Stage 0",226,294,200,delegate{f.DialogResult=DialogResult.No;});
        var cancel=ActionButton(f,"Cancel",438,294,202,delegate{f.DialogResult=DialogResult.Cancel;});
        f.AcceptButton=f.CancelButton=cancel;cancel.Select();return f;
    }
    void ShowSetup(){
        if(active!=null || installing || drawing || probing){notice.Text="Finish the current operation before checking setup.";return;}
        RefreshDevice();
        using(var f=SetupWindow()){
            var action=f.ShowDialog(this);
            if(action==DialogResult.Yes)InstallDriver();
            if(action==DialogResult.No)Stage(0);
            if(action==DialogResult.Ignore)Stage(8);
            if(action==DialogResult.OK)SelectPage(7);
            if(action==DialogResult.Retry)Report();
        }
    }
    internal Form SetupWindow(){
        var f=new Form{Text="Liverpool   /   GPU setup",BackColor=bg,ForeColor=white,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(710,464)};
        Caption(f,"GPU setup",20,8,210,44,16,white,true);
        Caption(f,dev.Name,236,10,454,42,11,muted);
        // A healthy Pro display-only driver counts as a working display. Its
        // separate Stage 8 and hardware rows stay incomplete until WDDM starts.
        bool display=dev.Bound && dev.Healthy && dev.Current;
        bool liveGpu=HardwareReady(dev,live);
        bool[] done={dev.Edk && dev.Firmware && dev.TestMode && dev.SupportedOS,display,liveGpu || dev.SecondRestartReady,liveGpu};
        string[] names={"Firmware & Windows","Display driver","Stage 8","WDDM adapter"};
        string[] summary={dev.StoreStatus+"   /   Test Mode "+(dev.TestMode?"on":"unconfirmed"),dev.PnpStatus,
            liveGpu?"Live driver responded":dev.Wddm && dev.Bound?dev.SavedStage:dev.InstallNeedsRestart?"Restart once to start setup":"Requires ps4gpu",
            liveGpu?"Live WDDM in D0. Verify each graphics API separately.":"No confirmed PS4 GPU in D0"};
        for(int i=0;i<4;i++){
            var row=Card(f,20,61+i*55,670,51);
            Card(row,0,0,4,51).BackColor=done[i]?Color.FromArgb(68,191,145):hot;
            Caption(row,names[i],16,0,170,50,10,white,true);
            Caption(row,summary[i],190,0,470,50,9,muted);
        }
        Caption(f,"NEXT STEP",20,289,160,21,9,red,true);
        string next=dev.StartupAdvice(live.Caps,live.Power);
        if(dev.InstallNeedsRestart)next="Stage 8 was saved during installation. Restart once, wait two minutes and reopen Liverpool.";
        bool update=dev.Upgrade && dev.Reason=="" && dev.Wddm;
        bool request=dev.CanRequest8 && !update;
        bool recover=Install.StageTarget(dev,false) && !dev.ResetPending && (dev.Stage!="0" || dev.ArmPresent || dev.InvalidReset ||
            (dev.AttemptHeld && dev.RecoveryToken.HasValue && !dev.RecoveryRequested));
        if(update && !dev.RecoveryUpgrade)next="Stage 0 is ready. Choose Update driver to install the new version. Save a report before continuing.";
        if(next=="")next=request?"Stage 0 confirmed. Keep your recovery USB ready before choosing Stage 8.":
            dev.Reason!=""?dev.Reason:"Choose the driver for your console. Keep your recovery USB ready.";
        Caption(f,next,20,316,665,73,11,white);
        // Use the existing elevation and confirmation paths for every action.
        if(recover)ActionButton(f,"Return to Stage 0",20,405,165,delegate{f.DialogResult=DialogResult.No;});
        else if(request)ActionButton(f,"Stage 8",20,405,165,delegate{f.DialogResult=DialogResult.Ignore;},true);
        else{
            bool allowed=dev.Reason=="";
            var options=ActionButton(f,InstallLabel(),20,405,165,delegate{f.DialogResult=DialogResult.Yes;},allowed);
            options.Enabled=allowed;
        }
        ActionButton(f,"Graphics tests",195,405,169,delegate{f.DialogResult=DialogResult.OK;});
        ActionButton(f,"Save report",374,405,154,delegate{f.DialogResult=DialogResult.Retry;});
        f.CancelButton=ActionButton(f,"Close",538,405,152,delegate{f.DialogResult=DialogResult.Cancel;});
        return f;
    }
    static string SetupFile {get{return Path.Combine(Path.GetDirectoryName(db),"setup-8.pending");}}
    int startupTicks;
    bool setupPrompted;
    // Never install a startup task or elevate from a file. Reopening the panel
    // after a confirmed boot offers the same Stage 8 action as the Home button.
    void CheckStartup(){
        if(preview || !Visible || WindowState==FormWindowState.Minimized || dev==null ||
           !dev.Wddm || !dev.Bound || active!=null || installing || drawing || probing)return;
        if(startupTicks<180)startupTicks++;else if(!dev.CanRequest8 || setupPrompted)return;
        bool waiting=dev.QueuePending || (dev.Stage=="0" && !dev.ReadyDesktop && !dev.ResetPending) ||
                     (dev.Stage=="8" && !dev.DesktopConfirmed && !dev.FullStart);
        if(startupTicks%15==0 && waiting && !dev.EngineProblem && !dev.StartupProblem){
            RefreshDevice();
        }
        if(setupPrompted || !dev.CanRequest8 || !ContainsFocus)return;
        setupPrompted=true;
        if(!File.Exists(SetupFile))return;
        var file=new FileInfo(SetupFile);
        if(file.Length>2048 || (file.Attributes&FileAttributes.ReparsePoint)!=0 || !dev.SetupReady(File.ReadAllText(SetupFile)))return;
        File.Delete(SetupFile);
        if(MessageBox.Show(this,"The Stage 0 desktop is confirmed on "+dev.Name+". Continue the experimental Stage 8 setup you selected during installation?\n\nKeep your recovery USB ready. Windows may hang or lose video. No keeps the current desktop.","Liverpool GPU setup",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
            Stage(8);
    }
}
