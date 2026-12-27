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
    Button followButton,fanMinus,fanPlus,inspectSettings,clearSettings;
    Label curveLabel,curveHint;
    FirmwareProfile firmwareProfile;
    bool CurveShown {get{return firmwareProfile==null || firmwareProfile.Mode=="curve";}}
    int[] CurveLevels {get{return firmwareProfile==null?fanLevels:firmwareProfile.Curve;}}
    // 42EDK II Ps4FanLib.c, Ps4FanCurveLevel and Ps4FanThresholdFor.
    // Reference curve units describe a threshold adjustment, never PWM or RPM.
    int ReferenceLevel(int t){
        var fanLevels=CurveLevels;
        if(t<=fanTemps[0])return fanLevels[0];
        for(int i=1;i<fanTemps.Length;i++)if(t<=fanTemps[i])
            return fanLevels[i-1]+(fanLevels[i]-fanLevels[i-1])*(t-fanTemps[i-1])/(fanTemps[i]-fanTemps[i-1]);
        return fanLevels[fanLevels.Length-1];
    }
    int ReferenceThreshold(int t){return Math.Max(20,Math.Min(85,t+10-30*ReferenceLevel(t)/100));}
    void PreviewCurve(int t,bool follow){
        if(!CurveShown){
            followTemp=false;followButton.Enabled=false;followButton.Text="Follow sensor";
            fanSample.Text=firmwareProfile.Mode=="auto"?"Automatic    /    Threshold managed by firmware":"Saved threshold    /    "+firmwareProfile.Fixed+" °C";
            fanPlot.Invalidate();return;
        }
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
        }else followButton.Enabled=CurveShown && fanTemp>0;
    }
    string CoolingStatus(){return "Cooling    42EDK II firmware control    /    Adapter temperature    "+
        (fanTemp>0?(fanTemp/10.0).ToString("0.0")+" C":"unavailable")+"    /    "+fanPeak.Text+"    /    "+fanSpeed.Text+(firmwareProfile==null?"":"\n"+firmwareProfile.Summary);}
    void DrawFan(object sender,PaintEventArgs e){
        var g=e.Graphics;g.ScaleTransform(contentScale,contentScale);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var grid=new Pen(control))using(var line=new Pen(red,3))using(var ink=new SolidBrush(muted))
        using(var marker=new SolidBrush(white))using(var guide=new Pen(muted))
        using(var fill=new LinearGradientBrush(new Rectangle(0,9,572,185),Color.FromArgb(145,hot),Color.FromArgb(5,hot),90f)){
            if(!CurveShown){
                g.DrawString("45 °C",fanPlot.Font,ink,25,158);g.DrawString("85 °C",fanPlot.Font,ink,492,158);
                g.DrawLine(guide,48,144,548,144);
                for(int deg=45;deg<=85;deg+=5){int tick=48+(deg-45)*500/40;g.DrawLine(grid,tick,125,tick,150);}
                if(firmwareProfile.Mode=="fixed"){
                    int x=48+(firmwareProfile.Fixed-45)*500/40;g.DrawLine(line,48,144,x,144);
                    g.FillEllipse(marker,x-5,139,10,10);g.DrawLine(line,x,70,x,130);
                    g.DrawString(firmwareProfile.Fixed+" °C",fanPlot.Font,marker,x-20,32);
                }else g.DrawString("Firmware controls the threshold",fanPlot.Font,ink,145,70);
                return;
            }
            int[] levels=CurveLevels;
            Point[] points=new Point[7];points[0]=new Point(48,190-levels[0]*180/100);points[6]=new Point(548,190-levels[4]*180/100);
            for(int i=0;i<5;i++){
                int y=190-45*i;g.DrawLine(grid,48,y,548,y);g.DrawString((25*i).ToString(),fanPlot.Font,ink,5,y-9);
                int x=48+(fanTemps[i]-45)*500/40;
                points[i+1]=new Point(x,190-levels[i]*180/100);
                g.DrawString(fanTemps[i]+"°",fanPlot.Font,ink,x-12,201);
            }
            var area=new Point[9];points.CopyTo(area,0);area[7]=new Point(548,190);area[8]=new Point(48,190);g.FillPolygon(fill,area);g.DrawLines(line,points);
            for(int i=1;i<=5;i++)g.FillEllipse(marker,points[i].X-3,points[i].Y-3,6,6);
            int px=48+(fanPreview-45)*500/40,py=190-ReferenceLevel(fanPreview)*180/100;
            guide.DashStyle=DashStyle.Dash;g.DrawLine(guide,px,4,px,193);g.FillEllipse(marker,px-6,py-6,12,12);
        }
    }
    void ShowFirmware(FirmwareProfile profile){
        firmwareProfile=profile;
        inspectSettings.Enabled=clearSettings.Enabled=profile!=null;
        fanMinus.Enabled=fanPlus.Enabled=CurveShown;
        fanPlot.Cursor=CurveShown?Cursors.Hand:Cursors.Default;
        curveLabel.Text=profile==null?"42EDK II    /    REFERENCE CURVE    /    PREVIEW ONLY":
            "SAVED COPY    /    "+profile.Policy.ToUpperInvariant()+"    /    SLOT "+(profile.Slot+1);
        curveHint.Text=profile==null?"Click the chart to explore firmware curve levels. Levels describe threshold adjustments, not percentages of fan speed.":
            (profile.Valid==2?"Both checksums valid.":"One valid record. The other is blank or damaged.")+" These settings may differ from this boot. Open Saved values for clocks and VRAM.";
        PreviewCurve(fanPreview,true);
    }
    void LoadFirmware(){
        using(var pick=new OpenFileDialog{Title="Open a read-only copy of 42EDK II settings",Filter="Firmware settings (ps4setup.nv)|ps4setup.nv|NV files|*.nv",RestoreDirectory=true,CheckFileExists=true}){
            if(pick.ShowDialog(this)!=DialogResult.OK)return;
            try{
                ShowFirmware(FirmwareProfile.Open(pick.FileName));
                notice.Text="Saved copy loaded for this session. No firmware settings were changed.";
            }catch(Exception e){
                notice.Text=e is System.IO.InvalidDataException?e.Message:"Unable to read the saved copy. The current preview is unchanged.";
            }
        }
    }
    void ViewFirmware(){if(firmwareProfile!=null)Details("42EDK II   /   Saved copy",firmwareProfile.Summary);}
    void CoolingGuide(){
        Details("Fan control in 42EDK II","Save work and restart into 42EDK II. Select Boot, then press F2, Esc or Down at the logo.\n\n"+
            "Open Fan. Choose Test fan control for the ten-second test. The firmware restores the previous setting.\n\n"+
            "Automatic is the recommended starting point. Fixed threshold and Custom curve are firmware settings. A lower threshold asks for earlier cooling. Curve levels are not fan percentages.\n\n"+
            "Use F10 or Exit > Save changes and exit. If those controls are missing, check your firmware version. \n\nTo preview saved settings, choose Open ps4setup.nv and select an existing copy of data/4edk2/img/ps4setup.nv. Windows cannot confirm which saved policy is active.");
    }
    void BuildCooling(){
        var p=Card(pages[4],0,0,622,534);
        Caption(p,"Fan response",22,14,350,42,18,white,true);
        clearSettings=ActionButton(p,"Reference curve",395,17,199,delegate{ShowFirmware(null);});
        curveLabel=Caption(p,"",24,62,574,22,9,red,true);
        fanPlot=Card(p,22,100,572,230);fanPlot.Paint+=DrawFan;
        MouseEventHandler scrub=delegate(object sender,MouseEventArgs e){
            if(CurveShown && e.Button==MouseButtons.Left)PreviewCurve(45+(int)Math.Round((e.X/contentScale-48)*40/500),false);
        };
        fanPlot.MouseDown+=scrub;fanPlot.MouseMove+=scrub;
        fanSample=Caption(p,"",24,334,575,37,13,white,true);
        curveHint=Caption(p,"",24,380,564,66,10,muted);
        fanMinus=ActionButton(p,"−  1 °C",24,465,147,delegate{PreviewCurve(fanPreview-1,false);});
        fanPlus=ActionButton(p,"+  1 °C",182,465,147,delegate{PreviewCurve(fanPreview+1,false);});
        followButton=ActionButton(p,"Follow sensor",340,465,251,delegate{PreviewCurve(fanPreview,true);});
        var side=Card(pages[4],634,0,326,534);
        Caption(side,"ADAPTER TEMPERATURE",20,21,285,26,9,muted,true);
        thermal=Caption(side,"—",18,47,285,57,25,white,true);
        fanPeak=Caption(side,"Temperature unavailable",20,108,286,30,10,muted);
        Caption(side,"FAN SPEED",20,165,275,24,9,muted,true);
        fanSpeed=Caption(side,"RPM unavailable",19,190,289,44,15,white,true);
        Caption(side,"Control remains in 42EDK II Setup. Windows can preview a saved copy.",20,249,285,76,10,muted);
        ActionButton(side,"Open ps4setup.nv",20,343,280,LoadFirmware);
        inspectSettings=ActionButton(side,"Saved values",20,394,280,ViewFirmware);
        ActionButton(side,"How to test the fan",20,465,280,CoolingGuide,true);
        ShowFirmware(null);
    }
    internal void CheckCooling(Action<bool,string> check,Action capture){
        check(ReferenceLevel(49)==0 && ReferenceLevel(65)==27 && ReferenceLevel(73)==58 && ReferenceLevel(84)==100 && ReferenceThreshold(70)==68,"Firmware reference interpolation");
        PreviewCurve(112,false);check(fanPreview==85 && !followTemp,"Cooling preview upper bound");
        PreviewCurve(0,false);check(fanPreview==45,"Cooling preview lower bound");
        UpdateCooling(695);PreviewCurve(70,true);check(fanPreview==69 && fanHigh>=695,"Follow temperature on reference graph");
        UpdateCooling(-1);check(!followButton.Enabled && fanPeak.Text.Contains("Session high"),"Unavailable sensor keeps session peak");
        ShowFirmware(FirmwareProfile.Check(check));PreviewCurve(63,false);
        check(ReferenceLevel(49)==80 && ReferenceLevel(63)==61 && ReferenceLevel(83)==100 && ReferenceThreshold(63)==55 &&
            inspectSettings.Enabled && CoolingStatus().Contains("2100 MHz"),"Saved curve interpolation in both directions");
        capture();ShowFirmware(null);
        check(!inspectSettings.Enabled && ReferenceLevel(49)==0 && !CoolingStatus().Contains("2100 MHz"),"Discard saved settings with no session leak");
    }
}
