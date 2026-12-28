using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

partial class Dashboard {
    readonly CpuClocks clocks=new CpuClocks();
    readonly IPowerPlans plans=new WindowsPlans();
    GamePower powerSession;
    PowerChoice nextPlan;
    string nextPowerId="",powerStatus="";
    Button clocksButton;
    static string PowerFile {get{return Path.Combine(Path.GetDirectoryName(db),"cpu-power.pending");}}
    string PowerReport(){
        return clocks.Summary+Environment.NewLine+"Power policy    "+(powerStatus==""?"Windows plan":powerStatus);
    }
    void ResetClockChoice(){nextPlan=null;nextPowerId="";if(clocksButton!=null)clocksButton.Text="Clocks";}
    // Check the live lease even when the UI is minimized. Once another plan
    // wins or the source becomes unknown, release once and never reactivate it.
    void CheckPowerSource(){
        if(preview || powerSession==null)return;
        try{if(powerSession.TrialActive())return;}
        catch(Exception ex){lastGame+="    Cannot confirm AC power or active plan. "+ex.Message;}
        PowerCleanup(false);notice.Text=powerStatus;
    }
    void PowerCleanup(bool startup){
        if(preview || (powerSession==null && !startup))return;
        try{
            string result=powerSession==null?GamePower.Recover(plans,PowerFile):powerSession.Restore();
            powerSession=null;
            if(result.Length>0){powerStatus=result;if(startup)notice.Text=result;else lastGame+="    "+result;}
        }catch(Exception e){
            if(powerSession!=null){powerSession.LeaveForRecovery();powerSession=null;}
            powerStatus="Restore incomplete. Check Power Options and retry CPU > Clocks > Restore Windows plan. "+e.Message;
            notice.Text=powerStatus;lastGame+="    "+powerStatus;
        }
    }
    void ApplyGamePower(Device current,PowerChoice choice){
        if(choice==null)return;
        if(preview || !CanEditCpu(current) || nextPowerId!=current.Id || choice!=nextPlan || powerSession!=null ||
            !CanEditCpu(dev) || dev.Id!=current.Id || dev.Instance!=current.Instance)
            throw new InvalidOperationException("The CPU target or console changed. Review CPU > Clocks.");
        powerSession=GamePower.Begin(plans,PowerFile,choice);
        powerStatus="Temporary system plan active. AC selection verified. "+choice.Settings;
        lastGame+="    "+powerStatus;ResetClockChoice();
    }
    void OpenClocks(){
        if(!CanEditCpu(dev) || dev.Id!=cpuIdentity || preview)return;
        var source=dev;
        using(var dialog=ClockEditor(source)){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            if(!CanEditCpu(dev) || source.Id!=dev.Id || source.Instance!=dev.Instance)throw new InvalidOperationException("Console changed. Open Clocks again.");
            var selection=dialog.Tag as PowerChoice;
            ResetClockChoice();
            if(selection!=null){
                nextPlan=selection;nextPowerId=dev.Id;clocksButton.Text="Clocks  *";
                notice.Text="Next profiled game only    /    "+selection+"    /    Launch to confirm.";
            }else notice.Text="Next launch will keep your Windows plan.";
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
        Caption(dialog,"Power    /    Next profiled launch",21,232,520,32,12,white,true);
        var description=Caption(dialog,"",22,264,810,53,9,muted);
        var choices=new ComboBox{AccessibleName="Existing Windows power plan"};
        choices.Items.Add("Keep the current Windows plan");AddSelector(dialog,choices,22,325,807);
        var note=Caption(dialog,"",23,358,805,76,9,white);
        var consent=new CheckBox{Text="Allow a system-wide plan switch on AC until this game closes",Font=new Font("Segoe UI",10,FontStyle.Bold),
            ForeColor=white,BackColor=raised,Bounds=new Rectangle(22,442,808,41),Padding=new Padding(9,0,0,0)};
        dialog.Controls.Add(consent);
        bool pending=!preview && (powerSession!=null || File.Exists(PowerFile));
        bool allowed=false;int select=0;
        if(preview)description.Text="Simulated preview. Windows controls CPU frequency. No power settings are changed here.";
        else try{
            Guid current=plans.Active();bool ac=plans.OnAc(),permitted=plans.CanSwitch();
            string activeName=plans.Name(current);
            description.Text="Active    "+activeName+"    /    "+current+"\n"+(ac?"On AC":"AC unconfirmed")+"    /    "+(permitted?"Plan switching allowed by policy":"Switching blocked by policy")+
                "    /    AC minimum "+plans.Read(current,GamePower.Min)+"%    /    maximum "+plans.Read(current,GamePower.Max)+"%";
            foreach(Guid target in WindowsPlans.Available()){
                if(target==current)continue;
                try{
                    var item=new PowerChoice(plans,current,target);
                    int index=choices.Items.Add(item);
                    if(nextPlan!=null && id==nextPowerId && nextPlan.Original==current && nextPlan.Selected==target)select=index;
                }catch(System.ComponentModel.Win32Exception){}catch(InvalidDataException){}
            }
            allowed=ac && permitted && choices.Items.Count>1;
        }catch(Exception error){description.Text="Windows power choices unavailable. "+error.Message;}
        if(pending)description.Text="A plan is active or needs recovery. Restore the previous plan before choosing another.\n"+powerStatus;
        if(profilesPaused && !pending)description.Text=PausedNotice;
        choices.Enabled=!preview && allowed && !profilesPaused && !pending && active==null && !installing && !probing;
        choices.SelectedIndex=choices.Enabled?select:0;
        consent.Checked=choices.SelectedIndex!=0;
        var save=ActionButton(dialog,"Use next launch",631,506,199,delegate{
            var selection=choices.SelectedItem as PowerChoice;
            if(selection!=null){
                if(!choices.Enabled || !consent.Checked || active!=null || profilesPaused || pending || installing || probing)return;
                selection.Validate(plans,false);
            }
            dialog.Tag=selection;dialog.DialogResult=DialogResult.OK;
        },true);
        dialog.CancelButton=ActionButton(dialog,"Cancel",485,506,134,delegate{dialog.Close();});
        var restore=ActionButton(dialog,"Restore Windows plan",22,506,230,delegate{ResetClockChoice();PowerCleanup(true);dialog.Close();});
        restore.Enabled=pending;
        var saved=ActionButton(dialog,"Cooling targets",261,506,202,ViewFirmware);saved.Enabled=firmwareProfile!=null;
        Action refresh=delegate{
            if(!preview)clocks.Read();
            int count=preview?8:clocks.Count;
            uint ceiling=preview?(id=="9924"?2100u:1600u):clocks.Headroom;
            status.Text=preview?"Simulated 8-core sample    /    "+ceiling+" MHz ceiling":clocks.Summary;
            for(int i=0;i<values.Length;i++){
                values[i].Parent.Visible=i<count;
                values[i].Text=preview?(ceiling+" MHz    "+(7+i*9)+"%"):clocks.Core(i);
            }
            var selection=choices.SelectedItem as PowerChoice;
            consent.Visible=selection!=null;
            save.Enabled=selection==null || (choices.Enabled && consent.Checked);
            note.Text=selection==null?"Clocks are Windows estimates. Choose an existing plan to try it for one game. Liverpool never creates plans or edits processor limits. Firmware controls frequency and thermal protection.":
                "Selected    "+selection.Selected+"    /    "+selection.Settings+"\nThe plan applies to all apps until game exit. After interruption, reopen Liverpool to recover. A plan cap is not a measured clock.";
        };
        choices.SelectedIndexChanged+=delegate{consent.Checked=false;refresh();};
        consent.CheckedChanged+=delegate{refresh();};refresh();
        var clockTimer=new Timer{Interval=1000};
        clockTimer.Tick+=delegate{if(!dialog.IsDisposed && dialog.Visible)refresh();};
        dialog.Shown+=delegate{if(!preview)clockTimer.Start();};
        dialog.Disposed+=delegate{clockTimer.Dispose();};
        return dialog;
    }
}
