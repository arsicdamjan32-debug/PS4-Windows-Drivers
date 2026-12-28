using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class Dashboard {
    void OpenCpuRestore(){
        using(var dialog=CpuChanges())dialog.ShowDialog(this);
        UpdateCpu();
    }
    internal Form CpuChanges(){
        var dialog=CpuSheet("Changes and restore",853,532);
        var source=dev;var selected=Selected;int session=launchSerial;
        Caption(dialog,"Changes and restore",20,8,498,41,16,white,true);
        var statusText=Caption(dialog,"",504,14,324,30,10,compareBlue,true);statusText.TextAlign=ContentAlignment.MiddleRight;
        var readout=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Font=new Font("Segoe UI",10),
            BackColor=panel,BorderStyle=BorderStyle.None,ForeColor=white,Bounds=new Rectangle(21,60,811,225),AccessibleName="CPU session log"};
        dialog.Controls.Add(readout);
        var changes=new ComboBox{AccessibleName="Owned setting to restore"};AddSelector(dialog,changes,22,303,259);
        Button restore=null,cancel=null,resetModel=null,resetGame=null;
        var footer=Caption(dialog,"",22,355,803,76,10,muted);
        Action refresh=delegate{
            bool same=launchSerial==session;
            bool activeGame=same && active!=null && !active.HasExited;
            bool owner=activeGame && gameCpuChanges!=null;
            bool power=!preview && (powerSession!=null || File.Exists(PowerFile));
            string game=playing==null?"No game running":Path.GetFileName(playing.Exe);
            statusText.Text=preview?"SIMULATED PREVIEW":activeGame?"Game session    /    "+session:"No live game session";
            readout.Text="GAME    /    "+game+"\r\n"+(cpuSessionReport==""?"No scheduling changes recorded.":cpuSessionReport)+
                (owner?"\r\n\r\nOWNED BY LIVERPOOL    /    Until game exit or restore\r\n"+gameCpuChanges.Ledger:"")+
                "\r\n\r\nSYSTEM POWER    /    "+(powerStatus==""?"Current Windows plan":powerStatus)+
                (powerSession==null?"":"\r\n"+powerSession.Summary)+(nextPlan==null?"":"\r\nNext profiled launch    /    "+nextPlan)+
                "\r\n\r\nNEXT LAUNCH    /    "+(selected==null?"Model defaults":Path.GetFileName(selected.Exe))+"\r\n"+
                (preview?"Simulated preview":CanEditCpu(source)?EffectiveCpuPolicy(selected,ReadCpuPolicy(source.Id)).Summary:"Console unavailable");
            changes.Items.Clear();changes.Items.Add("All session changes");
            if(owner)changes.Items.AddRange(gameCpuChanges.Names);
            if(power)changes.Items.Add("Windows plan");
            changes.SelectedIndex=0;
            restore.Enabled=changes.Enabled=!preview && same && (owner || power);
            cancel.Enabled=!preview && nextPlan!=null;
            bool model=!preview && CanEditCpu(source) && CanEditCpu(dev) && source.Instance==dev.Instance && source.Id==cpuIdentity;
            resetModel.Enabled=model && !ReadCpuPolicy(source.Id).Stock;
            resetGame.Enabled=model && selected==Selected && HasCpuOverride(selected);
            footer.Text="Restore now ends the current test and reverts only the chosen runtime changes. Later edits by other apps are kept. Close the game if Windows blocks a process restore. Saved choices below apply on the next launch.";
        };
        restore=ActionButton(dialog,"Restore now",294,298,165,delegate{
            if(preview || session!=launchSerial || changes.SelectedIndex<0)return;
            bool all=changes.SelectedIndex==0;string name=changes.SelectedItem as string;
            if(String.IsNullOrEmpty(name))return;
            FinishCpuCapture("Settings restored");
            if(all || name!="Windows plan")RestoreChildPolicy(all?null:name);
            if(all || name=="Windows plan")PowerCleanup(true);
            refresh();UpdateTestSummary();
        },true);
        cancel=ActionButton(dialog,"Clear next plan",470,298,173,delegate{if(!preview){ResetClockChoice();refresh();}});
        ActionButton(dialog,"Refresh",654,298,177,refresh);
        resetGame=ActionButton(dialog,"Reset game CPU overrides",22,473,241,delegate{
            if(preview || selected!=Selected || !HasCpuOverride(selected))return;
            if(MessageBox.Show(dialog,"Remove the saved priority and CPU affinity overrides for "+Path.GetFileName(selected.Exe)+"? Graphics, arguments and model defaults stay the same.","CPU game profile",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            if(selected==Selected)UseModelCpu();refresh();
        });
        resetModel=ActionButton(dialog,"Reset model CPU defaults",274,473,253,delegate{
            if(preview || !CanEditCpu(source))return;
            if(MessageBox.Show(dialog,"Clear the saved CPU scheduling profile for "+source.Name+"? Per-game choices and the current game stay the same.","CPU model profile",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            if(CanEditCpu(dev) && source.Instance==dev.Instance && dev.Id==source.Id)SetCpu(new CpuPolicy());refresh();
        });
        dialog.CancelButton=ActionButton(dialog,"Close",687,473,144,delegate{dialog.Close();});
        dialog.Shown+=delegate{readout.Select(0,0);((Button)dialog.CancelButton).Select();};
        refresh();return dialog;
    }
}
