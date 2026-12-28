using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class Dashboard {
    // The same read-only view consumes captured and imported data. This form
    // cannot switch the live device, issue commands or promote imported runs.
    Form FrameViewer(CpuTrial run,string heading,bool simulated=false){
        var dialog=CpuSheet("Frame analysis",885,601);
        Caption(dialog,"Frame analysis",18,5,330,39,16,white,true);
        var badge=Caption(dialog,simulated?"SIMULATED":run.Imported?"RECORDED    /    IMPORTED CSV":"RECORDED    /    THIS SESSION",372,9,491,31,10,compareBlue,true);
        badge.TextAlign=ContentAlignment.MiddleRight;
        Caption(dialog,heading,20,45,845,27,10,muted);
        var top=Card(dialog,20,78,844,62);
        string provider=run.Source==0?"No source":TimingName(run.Source);
        Caption(top,provider+"    /    "+run.Count+" intervals    /    "+run.Coverage.ToString("0.0%")+" covered    /    "+run.Gaps+" gaps    /    "+run.ProviderLost+" discarded    /    "+run.Lost+" overflowed",12,3,820,26,10,white,true);
        Caption(top,run.Problem==""?"Presents    "+Rate(run.Fps," FPS")+"    /    1% low    "+Rate(run.Low," FPS")+"    /    0.1% low    "+Rate(run.VeryLow," FPS")+"    /    Miss rate    "+(run.Over/(double)run.Count).ToString("0.0%"):
            "Partial recording    /    "+run.Problem+"    /    No comparison",12,29,820,27,10,run.Problem==""?muted:red,true);
        var plot=Card(dialog,20,151,844,114);plot.AccessibleName="Peak present interval per time column, in milliseconds. Select a frame for exact values.";
        double budget=1000.0/run.Target,ceiling=budget*1.35;
        var peaks=new double[plot.Width];var indices=new int[plot.Width];
        var columns=new int[run.Count];
        for(int i=0;i<run.Count;i++){
            int x=(int)Math.Min(plot.Width-1,(run.FrameTime(i)-run.Start)*(double)plot.Width/Math.Max(1,run.End-run.Start));
            columns[i]=x;double ms=run.FrameMs(i);
            if(ms>peaks[x]){peaks[x]=ms;indices[x]=i;}
            ceiling=Math.Max(ceiling,ms);
        }
        int selected=run.WorstIndex;
        plot.Paint+=delegate(object sender,PaintEventArgs e){
            int h=plot.Height-1,y=h-(int)Math.Round(h*budget/ceiling);
            using(var normal=new Pen(Color.FromArgb(116,128,147)))using(var late=new Pen(red))using(var line=new Pen(compareBlue)){
                for(int i=0;i<peaks.Length;i++)if(peaks[i]>0)e.Graphics.DrawLine(peaks[i]>budget?late:normal,i,h,i,h-Math.Max(1,(int)Math.Round(h*peaks[i]/ceiling)));
                e.Graphics.DrawLine(line,0,y,plot.Width,y);
                if(selected>=0)e.Graphics.DrawLine(Pens.White,columns[selected],0,columns[selected],h);
            }
        };
        Caption(dialog,"0 to "+ceiling.ToString("0.0")+" ms    /    Peak per column    /    Blue line    "+budget.ToString("0.00")+" ms at "+run.Target+" FPS    /    Select a column to inspect",20,266,844,26,9,muted);
        var detail=Caption(dialog,"",20,294,829,75,10,white,true);
        int marker=-1;
        Button left=null,right=null;
        Action update=delegate{
            left.Enabled=selected>0;right.Enabled=selected>=0 && selected+1<run.Count;
            string when=selected<0?"":((run.FrameTime(selected)-run.Start)/(double)run.Hz).ToString("0.000")+" s    /    ";
            detail.Text=(marker<0?"":"Marker "+(marker+1)+"    /    ")+when+(selected<0 && marker>=0?"No captured interval at this marker.":run.Detail(selected));
            plot.Invalidate();
        };
        Action<int> jump=index=>{marker=-1;selected=index;update();};
        plot.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.X>=0 && e.X<peaks.Length && peaks[e.X]>0)jump(indices[e.X]);};
        left=ActionButton(dialog,"Previous",20,372,111,delegate{if(selected>0)jump(selected-1);});
        right=ActionButton(dialog,"Next",141,372,98,delegate{if(selected>=0 && selected+1<run.Count)jump(selected+1);});
        ActionButton(dialog,"Longest interval",249,372,159,delegate{jump(run.WorstIndex);},true).Enabled=run.Count!=0;
        ActionButton(dialog,"Next marker ("+run.Marks+")",418,372,167,delegate{
            if(run.Marks>0){marker=(marker+1)%run.Marks;selected=run.MarkerIndex(marker);update();}
        }).Enabled=run.Marks>0;
        ActionButton(dialog,"All markers",595,372,133,delegate{Details("Recorded markers",run.Inspect());});
        dialog.CancelButton=ActionButton(dialog,"Close",747,372,117,delegate{dialog.Close();});
        var spans=run.Windows();
        string[] labels={"Early","Middle","Late"};
        for(int i=0;i<3;i++){
            var box=Card(dialog,20+285*i,420,274,111);
            Caption(box,labels[i]+"    /    "+((run.End-run.Start)/(3.0*run.Hz)).ToString("0.0")+" s",12,4,249,25,10,white,true);
            string body="Partial recording";
            if(spans.Length!=0){
                var w=spans[i];
                body=Rate(w.Fps," FPS")+"    /    P99 "+Rate(w.P99," ms")+"\n"+w.Missed+" misses    /    "+w.Coverage.ToString("0%")+" covered\nGame CPU    "+(w.CpuMs<0?"Unavailable":w.CpuMs.ToString("0.00")+" ms / present");
            }
            Caption(box,body,12,28,250,77,9,muted);
        }
        Caption(dialog,"Brackets mark the selected present interval. CPU samples span about a second. These data cannot establish display timing, shader work, GPU time or thermal throttling.",20,536,840,51,9,muted);
        update();return dialog;
    }
    void InspectCpu(CpuRecord row){
        if(row==null || CpuWatching)return;
        using(var form=FrameViewer(row.Trial,row.ToString()+"    /    "+cpuScenes[row.Scene]+"    /    "+cpuCaches[row.Cache]))form.ShowDialog(this);
    }
    void OpenRecording(){
        if(preview || CpuWatching)return;
        using(var file=new OpenFileDialog{Filter="Liverpool CPU recording (*.csv)|*.csv",CheckFileExists=true,RestoreDirectory=true}){
            if(file.ShowDialog(this)!=DialogResult.OK)return;
            CpuTrial run;
            using(var input=new FileStream(file.FileName,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(!input.CanSeek || input.Length>CpuTrial.MaxReplayBytes)throw new InvalidDataException("Choose a CPU recording up to 8 MiB.");
                using(var reader=new StreamReader(input))run=CpuTrial.Replay(reader);
            }
            using(var form=FrameViewer(run,"Offline CPU recording    /    "+run.Seconds+" s requested    /    Game, model and policy unverified"))form.ShowDialog(this);
        }
    }
    internal Form PlaybackFixture(){
        var data=new CpuTrial(1000,60,0,20);data.Frame(0,3);
        int tick=0;
        while(tick<19980){int next=tick+(tick>10000 && tick<10070?74:tick>14600?20:15);if(next>20000)break;data.Frame(next,3);tick=next;}
        for(int n=0;n<=20;n++)data.Sample(n*1000,n*14000000L,n*20000L,32,68);
        data.Mark(10020);data.Complete(20000);
        return FrameViewer(data,"20 s    /    Gameplay    /    Warm replay",true);
    }
}
