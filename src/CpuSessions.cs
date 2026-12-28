using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class Dashboard {
    internal Form CaptureOptions(){
        var dialog=CpuSheet("Recording settings",752,397);
        Caption(dialog,"Recording settings",19,8,405,39,16,white,true);
        Caption(dialog,"Choose a scene you can repeat. Keep the same route, game settings and cap. Cache labels record your observation. Liverpool leaves shader caches alone.",20,51,706,58,10,muted);
        var choices=new ComboBox[3];
        var durations=new[]{20,60,180};
        string[][] names={new[]{"Short check    /    20 s","Repeat scene    /    60 s","Extended    /    180 s"},cpuScenes,cpuCaches};
        int[] selected={Array.IndexOf(durations,cpuDuration),cpuScene,cpuCache};
        string[] titles={"Duration","Scene","Cache state"};
        for(int n=0;n<3;n++){
            Caption(dialog,titles[n],20+241*n,121,216,24,10,white,true);
            var c=choices[n]=new ComboBox{AccessibleName=titles[n]};c.Items.AddRange(names[n]);c.SelectedIndex=selected[n];
            AddSelector(dialog,c,20+241*n,151,228);
        }
        var estimate=Caption(dialog,"",20,194,704,54,10,white,true);
        Action refresh=delegate{
            int seconds=durations[choices[0].SelectedIndex];
            estimate.Text="3 s warm-up + "+seconds+" s recording    /    About "+CpuTrial.StorageKb(seconds)+" KiB of sample buffers per run.\nOne CPU sample per second. Event collection cost depends on the game and provider.";
        };
        choices[0].SelectedIndexChanged+=delegate{refresh();};refresh();
        Caption(dialog,"Use Ctrl+Shift+K to mark slowdowns. Switching away ends a recording early. The panel keeps up to six runs in memory until you clear them or close it.",20,256,698,60,10,muted);
        dialog.CancelButton=ActionButton(dialog,"Cancel",434,339,126,delegate{dialog.Close();});
        ActionButton(dialog,"Use settings",572,339,157,delegate{
            if(CpuWatching || preview)return;
            cpuDuration=durations[choices[0].SelectedIndex];cpuScene=choices[1].SelectedIndex;cpuCache=choices[2].SelectedIndex;
            cpuMessage="";dialog.DialogResult=DialogResult.OK;
        },true).Enabled=!preview;
        return dialog;
    }
    void ConfigureCapture(){
        if(CpuWatching)return;
        using(var editor=CaptureOptions())editor.ShowDialog(this);
        RefreshCpuWorkspace();
    }
    void CpuHistoryMenu(){
        if(CpuWatching)return;
        if(cpuArchive.Count==0){Details("History","No recordings in this session. Record a run in CPU > Test or use Open CSV to inspect a saved run.");return;}
        using(var dialog=CpuSheet("Session history",790,328)){
            Caption(dialog,"Session history",19,9,364,40,16,white,true);
            int size=0;foreach(var entry in cpuArchive)size+=CpuTrial.StorageKb(entry.Trial.Seconds);
            Caption(dialog,cpuArchive.Count+" of 6 runs    /    "+size+" KiB sample buffers",378,11,390,35,10,muted,true).TextAlign=ContentAlignment.MiddleRight;
            var selected=new ComboBox{AccessibleName="Recorded run"};
            for(int i=cpuArchive.Count-1;i>=0;i--)selected.Items.Add(cpuArchive[i]);
            AddSelector(dialog,selected,20,59,749);
            var description=Caption(dialog,"",20,97,749,107,10,white);
            selected.SelectedIndexChanged+=delegate{
                var item=selected.SelectedItem as CpuRecord;
                if(item==null)return;
                description.Text=item.Mode+"    /    "+item.Profile+"    /    HUD "+(item.Overlay?"on":"off")+"\n"+cpuScenes[item.Scene]+"    /    "+cpuCaches[item.Cache]+"    /    "+item.Trial.Target+" FPS target    /    "+item.Trial.Marks+" markers\n"+
                    (item.Trial.Problem!=""?item.Trial.Problem:Rate(item.Trial.Fps," FPS")+"    /    P99 "+Rate(item.Trial.P99," ms")+"    /    Max "+Rate(item.Trial.Max," ms"));
            };
            selected.SelectedIndex=0;
            Caption(dialog,"Save a CSV before closing Liverpool to keep the samples. Export excludes names, paths and arguments.",20,211,748,42,9,muted);
            ActionButton(dialog,"Frame analysis",20,272,161,delegate{InspectCpu((CpuRecord)selected.SelectedItem);},true);
            ActionButton(dialog,"Export CSV",192,272,154,delegate{ExportCpu((CpuRecord)selected.SelectedItem,dialog);});
            dialog.CancelButton=ActionButton(dialog,"Close",631,272,137,delegate{dialog.Close();});
            dialog.ShowDialog(this);
        }
    }
    void ExportCpu(CpuRecord row,Form owner){
        if(row==null || CpuWatching || preview)return;
        using(var dialog=new SaveFileDialog{Filter="CSV files (*.csv)|*.csv",FileName="Liverpool-CPU-"+row.Began.ToString("yyyyMMdd-HHmmss")+"-"+row.Id+".csv",RestoreDirectory=true}){
            if(dialog.ShowDialog(owner)!=DialogResult.OK)return;
            using(var writer=new StreamWriter(dialog.FileName,false,new System.Text.UTF8Encoding(false)))row.Trial.Export(writer);
            notice.Text="CPU run saved.";
        }
    }
}
