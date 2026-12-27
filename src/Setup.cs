using System;
using System.IO;
using System.Windows.Forms;

internal partial class Device {
    // This file is only a reminder. It cannot select a stage or authorize an
    // elevated operation. Match the same adapter and the expected package.
    internal string SetupStamp(DateTime installed){
        return String.Join("|","Liverpool-83",Instance,Liverpool?"1.0.11.0":"1.1.0.6",installed.ToFileTimeUtc().ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    internal bool SetupReady(string stamp){
        return SetupReadyAt(stamp,DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64()));
    }
    internal bool SetupReadyAt(string stamp,DateTime boot){
        if(!Install.StageTarget(this,true) || String.IsNullOrEmpty(stamp))return false;
        var parts=stamp.Split('|');long raw;
        if(parts.Length!=4 || parts[0]!="Liverpool-83" || !String.Equals(parts[1],Instance,StringComparison.OrdinalIgnoreCase) ||
           parts[2]!=Version || !Int64.TryParse(parts[3],out raw) || raw<=0)return false;
        DateTime installed;
        try{installed=DateTime.FromFileTimeUtc(raw);}catch(ArgumentOutOfRangeException){return false;}
        return installed<boot && boot<=EngineUtc && boot<=StartUtc && installed>ResetUtc &&
            installed>RequestUtc && (DateTime.UtcNow-installed).TotalHours<=48;
    }
}

partial class Dashboard {
    static string SetupFile {get{return Path.Combine(Path.GetDirectoryName(db),"setup-8.pending");}}
    int startupTicks;
    bool setupPrompted;
    // Never install a startup task or elevate from a file. Reopening the panel
    // after a confirmed boot offers the same Stage 8 action as the Home button.
    void CheckStartup(){
        if(preview || !Visible || WindowState==FormWindowState.Minimized || dev==null ||
           !dev.Wddm || !dev.Bound || active!=null || installing || drawing || probing || ContainsFocus==false)return;
        if(++startupTicks>181)return;
        bool waiting=dev.QueuePending || (dev.Stage=="0" && !dev.ReadyDesktop && !dev.ResetPending) ||
                     (dev.Stage=="8" && !dev.DesktopConfirmed && !dev.FullStart);
        if(startupTicks%15==0 && waiting && !dev.EngineProblem && !dev.StartupProblem){
            RefreshDevice();
        }
        if(setupPrompted || !dev.CanRequest8 || (startupTicks!=1 && startupTicks%15!=0))return;
        setupPrompted=true;
        if(!File.Exists(SetupFile))return;
        var file=new FileInfo(SetupFile);
        if(file.Length>2048 || (file.Attributes&FileAttributes.ReparsePoint)!=0 || !dev.SetupReady(File.ReadAllText(SetupFile)))return;
        File.Delete(SetupFile);
        if(MessageBox.Show(this,"The Stage 0 desktop is confirmed on "+dev.Name+". Continue the experimental Stage 8 setup you selected during installation?\n\nKeep your recovery USB ready. Windows may hang or lose video. No keeps the current desktop.","Liverpool GPU setup",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
            Stage(8);
    }
}
