using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class Dashboard {
    // Read the existing adapter sample. The ICC fan mailbox belongs to 42EDK II.
    [DllImport("LiverpoolGpu.dll")] static extern int FanRpm(IntPtr m);
    static readonly int[] fanTemps={50,60,70,75,80};
    static readonly int[] fanLevels={0,15,40,70,100};
    int fanPreview=70,fanHigh=-1,fanTemp=-1,fanRpm=-1;
    bool followTemp=true;
    Panel fanPlot;
    Label fanSample,fanPeak,fanSpeed;
    Button followButton;
    // 42EDK II Ps4FanLib.c, Ps4FanCurveLevel and Ps4FanThresholdFor.
    // Reference curve units describe a threshold adjustment, never PWM or RPM.
    static int ReferenceLevel(int t){
        if(t<=fanTemps[0])return fanLevels[0];
        for(int i=1;i<fanTemps.Length;i++)if(t<=fanTemps[i])
            return fanLevels[i-1]+(fanLevels[i]-fanLevels[i-1])*(t-fanTemps[i-1])/(fanTemps[i]-fanTemps[i-1]);
        return fanLevels[fanLevels.Length-1];
    }
    static int ReferenceThreshold(int t){return Math.Max(20,Math.Min(85,t+10-30*ReferenceLevel(t)/100));}
    void PreviewCurve(int t,bool follow){
        followTemp=follow;
        fanPreview=Math.Max(45,Math.Min(85,follow && fanTemp>0?fanTemp/10:t));
        followButton.Text=followTemp && fanTemp>0?"Following sensor":"Follow sensor";
        followButton.Enabled=fanTemp>0 && !followTemp;
        fanSample.Text=fanPreview+" °C      /      Level "+ReferenceLevel(fanPreview)+"      /      Threshold "+ReferenceThreshold(fanPreview)+" °C";
        fanPlot.Invalidate();
    }
    void UpdateCooling(int temp){
        bool available=dev!=null && dev.Bound && monitor!=IntPtr.Zero && ((live.Caps&2)==0 || live.Power==1);
        int rpm=available?FanRpm(monitor):-1;
        if(!available && !preview)temp=-1;
        if(temp==fanTemp && rpm==fanRpm)return;
        fanTemp=temp;fanHigh=Math.Max(fanHigh,temp);fanRpm=rpm;
        fanSpeed.Text=rpm>0?rpm+" RPM":"RPM unavailable";
        fanPeak.Text=fanHigh>0?"Session high     "+(fanHigh/10.0).ToString("0.0")+" °C":"Temperature unavailable";
        if(followTemp){
            if(fanTemp<=0 || fanPreview!=Math.Max(45,Math.Min(85,fanTemp/10)) || followButton.Text!="Following sensor")
                PreviewCurve(fanPreview,true);
        }else followButton.Enabled=fanTemp>0;
    }
    string CoolingStatus(){return "Cooling    42EDK II firmware control    /    Adapter temperature    "+
        (fanTemp>0?(fanTemp/10.0).ToString("0.0")+" C":"unavailable")+"    /    "+fanPeak.Text+"    /    "+fanSpeed.Text;}
    void DrawFan(object sender,PaintEventArgs e){
        var g=e.Graphics;g.ScaleTransform(contentScale,contentScale);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var grid=new Pen(control))using(var line=new Pen(red,3))using(var ink=new SolidBrush(muted))
        using(var marker=new SolidBrush(white))using(var guide=new Pen(muted))
        using(var fill=new LinearGradientBrush(new Rectangle(0,9,572,185),Color.FromArgb(145,hot),Color.FromArgb(5,hot),90f)){
            Point[] points=new Point[7];points[0]=new Point(48,190);points[6]=new Point(548,10);
            for(int i=0;i<5;i++){
                int y=190-45*i;g.DrawLine(grid,48,y,548,y);g.DrawString((25*i).ToString(),fanPlot.Font,ink,5,y-9);
                int x=48+(fanTemps[i]-45)*500/40;
                points[i+1]=new Point(x,190-fanLevels[i]*180/100);
                g.DrawString(fanTemps[i]+"°",fanPlot.Font,ink,x-12,201);
            }
            var area=new Point[8];points.CopyTo(area,0);area[7]=new Point(548,190);g.FillPolygon(fill,area);g.DrawLines(line,points);
            for(int i=1;i<=5;i++)g.FillEllipse(marker,points[i].X-3,points[i].Y-3,6,6);
            int px=48+(fanPreview-45)*500/40,py=190-ReferenceLevel(fanPreview)*180/100;
            guide.DashStyle=DashStyle.Dash;g.DrawLine(guide,px,4,px,193);g.FillEllipse(marker,px-6,py-6,12,12);
        }
    }
    void CoolingGuide(){
        Details("Fan control in 42EDK II","Save work and restart into 42EDK II. Select Boot, then press F2, Esc or Down at the logo.\n\n"+
            "Open Fan. Choose Test fan control for the ten-second test. The firmware restores the previous setting.\n\n"+
            "Automatic is the recommended starting point. Fixed threshold and Custom curve are firmware settings. A lower threshold asks for earlier cooling. Curve levels are not fan percentages.\n\n"+
            "Use F10 or Exit > Save changes and exit. If those controls are missing, check your firmware version. Liverpool cannot verify the saved curve from Windows.");
    }
    void BuildCooling(){
        var p=Card(pages[4],0,0,622,534);
        Caption(p,"Fan response",22,14,560,42,18,white,true);
        Caption(p,"42EDK II    /    REFERENCE CURVE    /    PREVIEW ONLY",24,62,574,22,9,red,true);
        fanPlot=Card(p,22,100,572,230);fanPlot.Paint+=DrawFan;
        fanSample=Caption(p,"",24,334,575,37,13,white,true);
        Caption(p,"Explore the default curve at different temperatures. The plot does not read or change your saved firmware settings.",24,380,564,66,10,muted);
        ActionButton(p,"−  1 °C",24,465,147,delegate{PreviewCurve(fanPreview-1,false);});
        ActionButton(p,"+  1 °C",182,465,147,delegate{PreviewCurve(fanPreview+1,false);});
        followButton=ActionButton(p,"Follow sensor",340,465,251,delegate{PreviewCurve(fanPreview,true);});
        var side=Card(pages[4],634,0,326,534);
        Caption(side,"ADAPTER TEMPERATURE",20,21,285,26,9,muted,true);
        thermal=Caption(side,"—",18,47,285,57,25,white,true);
        fanPeak=Caption(side,"Temperature unavailable",20,108,286,30,10,muted);
        Caption(side,"FAN SPEED",20,165,275,24,9,muted,true);
        fanSpeed=Caption(side,"RPM unavailable",19,190,289,44,15,white,true);
        Caption(side,"Firmware managed",20,275,287,36,13,white,true);
        Caption(side,"Use Fan in 42EDK II Setup to run the fan test or change the curve. Windows has no verified fan write interface.",20,318,280,122,10,muted);
        ActionButton(side,"How to test the fan",20,465,280,CoolingGuide,true);
        PreviewCurve(fanPreview,true);
    }
    internal void CheckCooling(Action<bool,string> check){
        check(ReferenceLevel(49)==0 && ReferenceLevel(65)==27 && ReferenceLevel(73)==58 && ReferenceLevel(84)==100 && ReferenceThreshold(70)==68,"Firmware reference interpolation");
        PreviewCurve(112,false);check(fanPreview==85 && !followTemp,"Cooling preview upper bound");
        PreviewCurve(0,false);check(fanPreview==45,"Cooling preview lower bound");
        UpdateCooling(695);PreviewCurve(70,true);check(fanPreview==69 && fanHigh>=695,"Follow temperature on reference graph");
        UpdateCooling(-1);check(!followButton.Enabled && fanPeak.Text.Contains("Session high"),"Unavailable sensor keeps session peak");
    }
}
