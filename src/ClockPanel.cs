using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

partial class Dashboard {
    readonly CpuClocks clocks=new CpuClocks();
    readonly IPowerPlans plans=new WindowsPlans();
    GamePower powerSession;
    int nextPowerMode;
    string nextPowerId="",powerStatus="";
    Button clocksButton;
    static string PowerFile {get{return Path.Combine(Path.GetDirectoryName(db),"cpu-power.pending");}}
    string PowerReport(){
        return clocks.Summary+Environment.NewLine+"Power policy    "+(powerStatus==""?"Windows plan":powerStatus);
    }
    void ResetClockChoice(){nextPowerMode=0;nextPowerId="";if(clocksButton!=null)clocksButton.Text="Clocks";}
    void PowerCleanup(bool startup){
        if(preview || (powerSession==null && !startup))return;
        try{
            string result=powerSession==null?GamePower.Recover(plans,PowerFile):powerSession.Restore();
            powerSession=null;
            if(result.Length>0){powerStatus=result;if(startup)notice.Text=result;else lastGame+="    "+result;}
        }catch(Exception e){
            powerStatus="Check Power Options. Temporary plan recovery failed. "+e.Message;
            notice.Text=powerStatus;lastGame+="    "+powerStatus;
        }
    }
    void ApplyGamePower(Device current,int mode){
        if(mode==0)return;
        if(preview || !CanEditCpu(current) || nextPowerId!=current.Id || mode!=nextPowerMode || powerSession!=null ||
            !CanEditCpu(dev) || dev.Id!=current.Id || dev.Instance!=current.Instance)
            throw new InvalidOperationException("The CPU target or console changed. Review CPU > Clocks.");
        clocks.Read();
        if(!clocks.Valid)throw new InvalidOperationException("Processor power data is no longer available. Select Windows plan.");
        powerSession=GamePower.Begin(plans,PowerFile,current.Id,mode,clocks.Headroom,clocks.Count);
        powerStatus=GamePower.Options[mode]+"    /    Temporary Windows plan active. AC limits verified.";
        lastGame+="    "+powerStatus;ResetClockChoice();
    }
    void OpenClocks(){
        if(!CanEditCpu(dev) || dev.Id!=cpuIdentity || preview)return;
        var source=dev;
        using(var dialog=ClockEditor(source)){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            if(!CanEditCpu(dev) || source.Id!=dev.Id || source.Instance!=dev.Instance)throw new InvalidOperationException("Console changed. Open Clocks again.");
            int selection=(int)dialog.Tag;
            ResetClockChoice();
            if(selection!=0){
                nextPowerMode=selection;nextPowerId=dev.Id;clocksButton.Text="Clocks  •";cpuRestore.Enabled=true;
                notice.Text="Next profiled game only    /    "+GamePower.Options[selection]+"    /    Launch to confirm.";
            }else notice.Text="CPU plan override cleared. Windows will manage CPU limits.";
            UpdateCpu();
        }
    }
    internal Form ClockEditor(Device source){
        string id=source.Id;
        var dialog=new Form{Text="Liverpool   /   CPU clocks",ClientSize=new Size(852,562),BackColor=bg,ForeColor=white,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.None,MinimizeBox=false,MaximizeBox=false};
        Caption(dialog,"Jaguar   /   CPU clocks",20,10,542,39,17,white,true);
        Caption(dialog,preview?"SIMULATED PREVIEW":"WINDOWS POWER MANAGEMENT",536,14,294,26,9,muted,true).TextAlign=ContentAlignment.MiddleRight;
        Label status=Caption(dialog,"",23,51,808,28,10,white);
        var values=new Label[8];
        for(int i=0;i<8;i++){
            var row=Card(dialog,22+(i%4)*204,88+(i/4)*70,196,63);
            Caption(row,"CPU "+i,11,5,172,21,9,muted,true);
            values[i]=Caption(row,"",11,24,175,33,12,white,true);
            Card(row,0,60,196,3).BackColor=i<4?hot:Color.FromArgb(147,28,52);
        }
        Caption(dialog,"Next profiled launch",21,232,351,31,12,white,true);
        var description=Caption(dialog,"",22,261,813,45,9,muted);
        var note=Caption(dialog,"",23,362,805,74,10,white);
        var consent=new CheckBox{Text="Experimental / Unverified Hardware   •   Allow a temporary system-wide AC plan for one game",
            Font=new Font("Segoe UI",10,FontStyle.Bold),ForeColor=white,BackColor=raised,Bounds=new Rectangle(22,442,808,41),Padding=new Padding(9,0,0,0)};
        dialog.Controls.Add(consent);
        var buttons=new Button[GamePower.Options.Length];
        int selected=nextPowerId==id?nextPowerMode:0;
        consent.Checked=selected!=0;
        bool readable=false,frequency=false;
        string why="";
        if(preview){readable=frequency=true;why="Sample only. No changes are made in this preview.";}
        else try{
            var scheme=plans.Active();uint min=plans.Read(scheme,GamePower.Min),max=plans.Read(scheme,GamePower.Max);
            readable=min<=max && max<=100;
            why="Current AC policy    "+min+"% minimum    /    "+max+"% maximum";
            try{uint limit=plans.Read(scheme,GamePower.Frequency);frequency=true;why+="    /    "+(limit==0?"No MHz cap":limit+" MHz cap");}
            catch(System.ComponentModel.Win32Exception){why+="    /    Frequency setting unavailable";}
        }catch(Exception ex){why="Windows power settings unavailable. "+ex.Message;}
        var save=ActionButton(dialog,"Use next launch",631,506,199,delegate{dialog.Tag=selected;dialog.DialogResult=DialogResult.OK;},true);
        dialog.CancelButton=ActionButton(dialog,"Cancel",485,506,134,delegate{dialog.Close();});
        var restore=ActionButton(dialog,"Restore Windows plan",22,506,230,delegate{ResetClockChoice();PowerCleanup(true);dialog.Close();});
        var saved=ActionButton(dialog,"Saved targets",261,506,202,ViewFirmware);
        saved.Enabled=firmwareProfile!=null;
        bool pendingRecovery=!preview && (powerSession!=null || File.Exists(PowerFile));
        restore.Enabled=pendingRecovery;
        consent.Enabled=!pendingRecovery && readable && active==null && !installing && !probing;
        description.Text=pendingRecovery?"A temporary plan is still active or needs recovery. Restore it before selecting another CPU limit.":why;
        Action refresh=delegate{
            if(!preview)clocks.Read();
            int count=preview?8:clocks.Count;
            uint ceiling=preview?(id=="9924"?2100u:1600u):clocks.Headroom;
            status.Text=preview?"Simulated 8-core sample    /    "+ceiling+" MHz ceiling":clocks.Summary;
            for(int i=0;i<values.Length;i++)values[i].Text=preview?(ceiling+" MHz    "+(7+i*9)+"%"):clocks.Core(i);
            bool allow=consent.Checked && consent.Enabled;
            if(!allow)selected=0;
            for(int i=0;i<buttons.Length;i++){
                bool can=i==0 || (allow && GamePower.Eligible(id,i,ceiling,count) && (i!=GamePower.Pro || frequency));
                MarkCpu(buttons[i],can,i==selected);
            }
            save.Enabled=buttons[selected].Enabled;
            note.Text=selected==0?"Windows controls clocks by default. Reported MHz are OS estimates. The Pro option requires a 2,100 MHz or higher reported ceiling on every visible CPU and an available frequency setting.":
                selected==GamePower.Pro?"Requests 100% maximum state with a 2,100 MHz ceiling on PS4 Pro. Firmware and thermal limits still apply. This cannot raise a lower hardware limit. Liverpool restores the earlier plan on exit or next startup.":
                "Sets the maximum processor state to "+GamePower.Percent(selected)+"% on AC for all apps while this game runs. The current MHz cap stays in place. The original plan is restored on exit or next Liverpool startup.";
        };
        for(int i=0;i<buttons.Length;i++){
            int mode=i;
            buttons[i]=ActionButton(dialog,GamePower.Options[i],22+i*162,315,157,delegate{selected=mode;refresh();});
        }
        consent.CheckedChanged+=delegate{refresh();};
        refresh();
        var clockTimer=new Timer{Interval=1000};
        clockTimer.Tick+=delegate{if(!dialog.IsDisposed && dialog.Visible)refresh();};
        dialog.Shown+=delegate{if(!preview)clockTimer.Start();};
        dialog.Disposed+=delegate{clockTimer.Dispose();};
        return dialog;
    }
}
