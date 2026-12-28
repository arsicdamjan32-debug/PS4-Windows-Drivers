using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class Dashboard {
    Form CpuSheet(string title,int width,int height){
        return new Form{Text="Liverpool   /   "+title,ClientSize=new Size(width,height),BackColor=bg,ForeColor=white,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,
            Font=new Font("Segoe UI",10),AutoScaleMode=AutoScaleMode.None,MinimizeBox=false,MaximizeBox=false};
    }
    internal Form CoreFixture(){
        var samples=new CpuHistory(2,1000);
        for(int i=0;i<60;i++){
            samples.Begin(i*1000);
            samples.Set(0,new CpuHistory.Point{Mhz=1600,Busy=50+i%22,User=40+i%22,Kernel=10});
            if(i!=30)samples.Set(1,new CpuHistory.Point{Mhz=900u+(uint)i*9,Busy=12+i%18,User=10+i%18,Kernel=2});
        }
        return CoreWindow(samples,0,true);
    }
    void ShowCoreWindow(int cpu){
        if(preview || cpu>=clocks.Count)return;
        clocks.Read();
        if(cpu>=clocks.Count)return;
        using(var dialog=CoreWindow(clocks.History,cpu,false))dialog.ShowDialog(this);
    }
    static readonly Color compareBlue=Color.FromArgb(101,196,241);
    static void DrawLoadSeries(Graphics g,Rectangle r,CpuHistory data,int cpu,Color color){
        using(var pen=new Pen(color,2)){
            int last=-1,x0=0;
            for(int i=0;i<data.Size;i++){
                int busy=data.At(i,cpu).Busy,x=(i+CpuHistory.Capacity-data.Size)*(r.Width-1)/(CpuHistory.Capacity-1);
                int y=busy<0?-1:(100-busy)*(r.Height-3)/100+1;
                if(y>=0)g.DrawLine(pen,last<0?x-1:x0,last<0?y:last,x,y);
                last=y;x0=x;
            }
        }
    }
    Form CoreWindow(CpuHistory source,int first,bool simulated){
        var dialog=CpuSheet("Compare cores",838,510);
        var data=source;
        bool frozen=false,changed=false;
        Caption(dialog,"Compare cores",19,9,379,38,16,white,true);
        var state=Caption(dialog,"",395,12,422,34,10,muted,true);state.TextAlign=ContentAlignment.MiddleRight;
        var picks=new ComboBox[2];var totals=new Label[2];var clocksRow=new Label[2];
        for(int n=0;n<2;n++){
            var box=Card(dialog,20+n*404,54,394,111);
            Card(box,0,0,3,111).BackColor=n==0?red:compareBlue;
            var pick=picks[n]=new ComboBox{AccessibleName=n==0?"Primary logical processor":"Comparison logical processor"};
            for(int i=0;i<data.Processors;i++)pick.Items.Add("CPU "+i);
            pick.SelectedIndex=(first+n)%data.Processors;AddSelector(box,pick,13,10,106);
            totals[n]=Caption(box,"",125,7,261,34,9,white,true);
            Caption(box,"Clock range   /   min, median, max",14,45,364,22,9,muted);
            clocksRow[n]=Caption(box,"",14,66,364,34,11,white,true);
        }
        var plot=Card(dialog,20,178,798,126);plot.AccessibleName="Logical CPU usage, 0 to 100 percent. Select an interval below for numbers.";
        var previous=ActionButton(dialog,"Previous",20,316,103,delegate{});
        var next=ActionButton(dialog,"Next",132,316,98,delegate{});
        var reading=Caption(dialog,"",242,313,576,41,10,white,true);
        Caption(dialog,"Windows reports MHz estimates. Busy time includes all apps. Gaps break the lines. Freeze and use Previous or Next to inspect both processors at the same instant. The export includes all processors.",20,354,796,55,10,muted);
        int cursor=0;
        var freeze=ActionButton(dialog,"Freeze",20,454,112,delegate{},true);
        var reset=ActionButton(dialog,"Reset peaks",142,454,133,delegate{});
        var save=ActionButton(dialog,"Export window",285,454,152,delegate{
            if(simulated || data.Size==0)return;
            var snapshot=data.Freeze();
            using(var file=new SaveFileDialog{Title="Export frozen CPU samples",Filter="CSV files (*.csv)|*.csv",FileName="Liverpool-Cores.csv",RestoreDirectory=true}){
                if(file.ShowDialog(dialog)==DialogResult.OK)using(var writer=new StreamWriter(file.FileName,false,new System.Text.UTF8Encoding(false)))snapshot.Export(writer);
            }
        });
        ActionButton(dialog,"Explain this reading",447,454,209,delegate{Details("CPU readings",
            "Windows counts time on each logical processor. Busy time is the user and kernel work performed between samples, excluding idle time. Rounding can change the sum by one point. The chart spaces samples evenly and updates about once per second.\n\n"+
            "CallNtPowerInformation reports a current frequency estimate in MHz. It cannot prove the actual clock during an individual frame. Zero readings are unavailable. The median uses the midpoint for an even sample count.\n\n"+
            "CSV timestamps use the performance counter (QPC). A value of -1 marks unavailable data. Reset peaks clears this window and the session high. Saved captures are preserved.");});
        dialog.CancelButton=ActionButton(dialog,"Close",706,454,112,delegate{dialog.Close();});
        plot.Paint+=delegate(object sender,PaintEventArgs e){
            var r=plot.ClientRectangle;
            using(var grid=new Pen(control))for(int i=0;i<5;i++)e.Graphics.DrawLine(grid,0,(r.Height-1)*i/4,r.Width,(r.Height-1)*i/4);
            if(data.Size==0)return;
            DrawLoadSeries(e.Graphics,r,data,picks[1].SelectedIndex,compareBlue);
            DrawLoadSeries(e.Graphics,r,data,picks[0].SelectedIndex,red);
            int x=(cursor+CpuHistory.Capacity-data.Size)*(r.Width-1)/(CpuHistory.Capacity-1);
            e.Graphics.DrawLine(Pens.White,x,0,x,r.Height);
        };
        Action refresh=delegate{
            if(!simulated && clocks.History!=source){frozen=changed=true;}
            if(!frozen)cursor=Math.Max(0,data.Size-1);
            cursor=Math.Min(cursor,Math.Max(0,data.Size-1));
            state.Text=(simulated?"SIMULATED    /    ":"")+(changed?"Topology changed. Reopen this view.":(frozen?"Frozen":simulated?"Fixture":"Live")+"    /    "+data.Size+" samples    /    1 Hz");
            freeze.Enabled=!changed && data.Size>0;freeze.Text=frozen?"Resume":"Freeze";
            save.Enabled=!simulated && data.Size>0;reset.Enabled=!simulated && !changed;
            previous.Enabled=cursor>0;next.Enabled=cursor+1<data.Size;
            for(int i=0;i<2;i++){
                int cpu=picks[i].SelectedIndex;
                var p=data.Size==0?new CpuHistory.Point{Busy=-1}:data.At(cursor,cpu);
                totals[i].Text=p.Busy<0?"Busy time unavailable":p.Busy+"% busy   /   "+p.User+"% user   /   "+p.Kernel+"% kernel";
                clocksRow[i].Text=data.Spread(cpu);
            }
            reading.Text=data.Size==0?"Waiting for Windows samples":
                "Sample "+(cursor+1)+"    /    "+((data.Tick(data.Size-1)-data.Tick(cursor))*1.0/data.Frequency).ToString("0.00")+" s before end    /    "+
                CoreEstimate(data.At(cursor,picks[0].SelectedIndex))+"    /    "+CoreEstimate(data.At(cursor,picks[1].SelectedIndex));
            plot.Invalidate();
        };
        Action<int> move=step=>{if(!frozen){data=source.Freeze();frozen=true;}cursor+=step;refresh();};
        previous.Click+=delegate{move(-1);};next.Click+=delegate{move(1);};
        freeze.Click+=delegate{if(!changed){frozen=!frozen;data=frozen?source.Freeze():source;refresh();}};
        reset.Click+=delegate{if(!simulated && !changed){clocks.ResetWindow();data=source;frozen=false;refresh();}};
        foreach(var pick in picks)pick.SelectedIndexChanged+=delegate{refresh();};
        EventHandler sample=delegate{if(!frozen && dialog.Visible)refresh();};
        timer.Tick+=sample;dialog.Disposed+=delegate{timer.Tick-=sample;};
        refresh();return dialog;
    }
    static string CoreEstimate(CpuHistory.Point p){return p.Mhz==0?"MHz unavailable":p.Mhz+" MHz";}
}
