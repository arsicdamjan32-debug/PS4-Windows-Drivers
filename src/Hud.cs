using System;
using System.Drawing;
using System.Windows.Forms;

partial class Dashboard {
    void ToggleHud(){
        if(HudActive){hud.Hide();SyncFrameCapture();return;}
        ShowHud(false);
    }
    void EditHud(){ShowHud(!HudActive || !hud.Editing);}
    void ShowHud(bool editing){
        if(hud==null || hud.IsDisposed)hud=new PerformanceHud(this);
        hud.Configure(editing);
        if(!hud.Visible)hud.Show();
        SyncFrameCapture();PaintHud();
    }
    void PaintHud(){hud.RefreshValues();}

    // A small non-activating, per-pixel-positioned window for borderless and
    // windowed games. In play mode all mouse input passes to the game. The
    // settings strip appears only when deliberately opened with Ctrl+Shift+M.
    sealed class PerformanceHud:Form {
        readonly Dashboard owner;
        readonly Panel settings;
        readonly Button corner,record;
        readonly CheckBox[] options=new CheckBox[6];
        readonly Font small=new Font("Segoe UI",12,FontStyle.Regular,GraphicsUnit.Pixel),
            bold=new Font("Segoe UI",12,FontStyle.Bold,GraphicsUnit.Pixel),
            number=new Font("Segoe UI",31,FontStyle.Bold,GraphicsUnit.Pixel),
            medium=new Font("Segoe UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
        readonly Pen line=new Pen(Color.FromArgb(255,76,103),1.6f),grid=new Pen(Color.FromArgb(61,61,65));
        readonly string[] corners={"Top left","Top right","Bottom right","Bottom left"};
        int position;
        bool building=true;
        const int mainWidth=312,settingsWidth=198;
        internal bool Editing {get;private set;}
        bool Compact {get{return options[0].Checked;}}
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get {
                var p=base.CreateParams;
                // WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW, WS_EX_TRANSPARENT
                p.ExStyle|=0x08000080|(Editing?0:0x20);
                return p;
            }
        }
        internal PerformanceHud(Dashboard dashboard){
            owner=dashboard;
            TopMost=!owner.preview;ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.FromArgb(19,19,22);ForeColor=white;DoubleBuffered=true;Opacity=.93;
            Text="Liverpool metrics";
            settings=owner.Card(this,mainWidth,0,settingsWidth,314);
            var heading=owner.Caption(settings,"HUD SETTINGS",12,5,170,26,9,white,true);heading.Font=bold;
            string[] names={"Compact FPS bar","1% and 0.1% lows","Frame time graph","GPU and CPU load","APU and RAM","Clocks and VRAM"};
            for(int i=0;i<options.Length;i++){
                var option=new CheckBox{Text=names[i],Checked=i>0 && i<5,Bounds=new Rectangle(14,32+i*28,178,26),Font=small,TabStop=false};
                options[i]=option;settings.Controls.Add(option);
                option.CheckedChanged+=delegate{Arrange();};
            }
            corner=owner.ActionButton(settings,"",12,205,174,delegate{position=(position+1)%4;Arrange();});
            record=owner.ActionButton(settings,"",12,240,174,owner.ToggleLogging);
            var done=owner.ActionButton(settings,"Done   Ctrl+Shift+M",12,275,174,owner.EditHud,true);
            foreach(var button in new[]{corner,record,done}){button.Height=30;button.Font=bold;button.TabStop=false;}
            building=false;Configure(false);
        }
        protected override void Dispose(bool disposing){
            if(disposing){small.Dispose();bold.Dispose();medium.Dispose();number.Dispose();line.Dispose();grid.Dispose();}
            base.Dispose(disposing);
        }
        internal void Configure(bool editing){
            bool changed=Editing!=editing;
            Editing=editing;settings.Visible=Editing;
            if(changed && IsHandleCreated)RecreateHandle();
            Arrange();
        }
        internal void RefreshValues(){
            if(Editing)record.Text=owner.log==null?"Record CSV":"Stop recording";
            Invalidate();
        }
        int FullHeight(){
            int height=106;
            if(options[1].Checked)height+=26;
            if(options[2].Checked)height+=61;
            if(options[3].Checked)height+=24;
            if(options[4].Checked)height+=24;
            if(options[5].Checked)height+=48;
            return height;
        }
        void Arrange(){
            if(building)return;
            for(int i=1;i<options.Length;i++)options[i].Enabled=!Compact;
            corner.Text="Position   /   "+corners[position];
            int h=Compact?84:FullHeight();
            ClientSize=Editing?new Size(mainWidth+settingsWidth,Math.Max(h,settings.Height)):new Size(mainWidth,h);
            if(owner.preview)Location=new Point(-10000,-10000);
            else {
                var area=Screen.PrimaryScreen.WorkingArea;
                Location=new Point((position==1 || position==2)?area.Right-Width-14:area.Left+14,
                    position>=2?area.Bottom-Height-14:area.Top+14);
            }
            RefreshValues();
        }
        static void Ink(Graphics g,string text,Font font,Color color,int x,int y,int w,int h,bool right=false){
            var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g,text,font,new Rectangle(x,y,w,h),color,right?flags|TextFormatFlags.Right:flags);
        }
        void Row(Graphics g,int y,string key,string value,string key2,string value2){
            Ink(g,key,small,muted,14,y,66,22);Ink(g,value,bold,white,75,y,72,22,true);
            Ink(g,key2,small,muted,165,y,58,22);Ink(g,value2,bold,white,218,y,80,22,true);
        }
        void Plot(Graphics g,FrameWindow f,int y){
            int n=Math.Min(120,f.Count);double peak=0;
            for(int i=0;i<n;i++)peak=Math.Max(peak,f.Recent(i));
            Ink(g,"FRAME TIME",bold,muted,14,y,115,18);
            Ink(g,n==0?"Waiting for frames":n+" samples   /   "+Rate(peak," ms peak"),small,muted,122,y,176,18,true);
            y+=20;
            for(int i=0;i<3;i++)g.DrawLine(grid,14,y+i*16,298,y+i*16);
            if(n<2)return;
            double ceil=Math.Max(20,peak);float last=0;
            for(int i=0;i<n;i++){
                float cy=y+32-(float)(f.Recent(i)*32/ceil);
                float x=298-i*(284f/119);
                if(i>0)g.DrawLine(line,x,cy,x+284f/119,last);
                last=cy;
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;var f=owner.frames;
            using(var stripe=new SolidBrush(hot))g.FillRectangle(stripe,0,0,3,Height);
            string hint=owner.preview?"Simulated preview":owner.TraceHint();
            string state=owner.preview?"PREVIEW":owner.log!=null?"● REC":f.Count>0?owner.SourceName:"WAIT";
            Ink(g,"FPS",bold,red,14,2,78,21);
            Ink(g,"FRAME TIME",bold,muted,133,2,103,21);
            Ink(g,state,bold,owner.log!=null?red:muted,232,2,66,21,true);
            Ink(g,Rate(f.Fps,""),number,white,12,20,118,40);
            Ink(g,Rate(f.Ms," ms"),medium,white,133,24,165,32);
            int y=59;
            if(!Compact){
                if(options[1].Checked){Row(g,y,"1% low",Rate(f.Low," FPS"),"0.1% low",Rate(f.VeryLow," FPS"));y+=26;}
                if(options[2].Checked){Plot(g,f,y);y+=61;}
                g.DrawLine(grid,14,y,298,y);y+=7;
                if(options[3].Checked){Row(g,y,owner.active==null?"GPU":"Game 3D",owner.active==null?owner.stats[0].Text:Percent(owner.gameGpu),"CPU",owner.stats[2].Text);y+=24;}
                if(options[4].Checked){Row(g,y,"APU",owner.thermal.Text,"RAM",owner.stats[3].Text);y+=24;}
                if(options[5].Checked){
                    Row(g,y,"GPU clk",owner.stats[6].Text,"Mem clk",owner.stats[7].Text);y+=24;
                    Ink(g,"Dedicated VRAM",small,muted,14,y,114,22);Ink(g,owner.stats[8].Text,bold,white,129,y,169,22,true);y+=24;
                }
                g.DrawLine(grid,14,y+3,298,y+3);y+=9;
            }
            Ink(g,hint.Length>0?hint:"Ctrl+Shift+M   Settings       Ctrl+Shift+O   Hide",small,muted,14,y,285,21);
        }
        internal void CaptureTest(Action<bool,string> check,string output){
            if(!owner.preview)throw new InvalidOperationException();
            Opacity=0;Configure(false);Show();
            check((CreateParams.ExStyle&0x08000020)==0x08000020 && ShowWithoutActivation,"HUD in play mode passes clicks and never activates");
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,ClientRectangle);bmp.Save(output+".hud.png");}
            int full=Height;options[0].Checked=true;
            check(Height<full && Width==mainWidth,"Compact HUD keeps live FPS and timing");
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,ClientRectangle);bmp.Save(output+".hud.compact.png");}
            options[0].Checked=false;Configure(true);
            check((CreateParams.ExStyle&0x20)==0 && settings.Visible && settings.Bottom<=Height && settings.Right<=Width,"HUD settings support live adjustments without activation");
            options[5].Checked=true;
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,ClientRectangle);bmp.Save(output+".hud.settings.png");}
        }
    }
    internal void CheckHud(Action<bool,string> check,string output){
        if(!preview)throw new InvalidOperationException();
        check(WantsCapture(true,false,true,false,false) && WantsCapture(true,true,true,false,false) &&
              !WantsCapture(false,false,true,true,true) && !WantsCapture(true,true,false,true,true) &&
              !WantsCapture(true,false,false,false,false) && WantsCapture(true,false,false,false,true),"Capture only the active child and respect Clean launch");
        frames.Reset();frames.Push(double.NaN);frames.Push(-1);frames.Push(double.PositiveInfinity);
        check(frames.Count==0,"Reject non-finite and invalid HUD intervals");
        for(int i=0;i<2048;i++)frames.Push(50);
        for(int i=0;i<100;i++)frames.Push(10);
        frames.Compute();check(frames.Fps==100 && frames.Ms==10 && frames.Low==20 && frames.Recent(100)==50,"Live one-second FPS and rolling lows stay independent across wrap");
        frames.Reset();for(int i=0;i<1200;i++)frames.Push(i%49==0?26:16.6+Math.Sin(i*1.25));frames.Compute();
        try{using(var demo=new PerformanceHud(this)){demo.CaptureTest(check,output);}}
        finally{frames.Reset();}
    }
}
