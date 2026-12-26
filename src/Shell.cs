using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

// All dashboard pages share one sampling timer and a single adapter handle.
partial class Dashboard {
    bool preview;
    readonly Panel[] pages=new Panel[6];
    readonly Button[] tabs=new Button[6];
    readonly ComboBox global=new ComboBox();
    readonly Label[] recent=new Label[2];
    readonly Button[] play=new Button[2];
    readonly Game[] shortcuts=new Game[2];
    Panel quick;
    Label health,homeMode,modeLabel,apiLabel,thermal,headlineTag,session;
    int page;
    Panel Card(Control parent,int x,int y,int w,int h){
        var p=new Panel{BackColor=panel,Bounds=new Rectangle(x,y,w,h)};parent.Controls.Add(p);return p;
    }
    internal void SelectPage(int next){
        page=next;
        for(int n=0;n<pages.Length;n++){
            pages[n].Visible=n==next;tabs[n].ForeColor=n==next?white:muted;tabs[n].Invalidate();
        }
        if(next==5 && dev!=null)health.Text=HealthText();
    }
    void Art(object sender,PaintEventArgs e){
        var p=(Panel)sender;var g=e.Graphics;int w=p.Width,h=p.Height;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var f=new LinearGradientBrush(p.ClientRectangle,Color.FromArgb(33,33,38),Color.FromArgb(80,13,26),0f))g.FillRectangle(f,p.ClientRectangle);
        for(int n=0;n<28;n++){
            int x=w-407+n*13;
            using(var pen=new Pen(Color.FromArgb(28+n*7,255,35,63),n%6==0?6:1))g.DrawBezier(pen,x,h+12,x+76,h-95,x+130,h-22,x+224,-12);
        }
        for(int i=0;i<3;i++){
            int x=w-214+46*i;
            using(var brush=new LinearGradientBrush(new Rectangle(x,0,120,h),Color.FromArgb(255,45,69),Color.FromArgb(147,0,21),52f))
                g.FillPolygon(brush,new[]{new Point(x,140),new Point(x+39,140),new Point(x+113,38),new Point(x+74,38)});
        }
    }
    void BuildShell(){
        AutoScroll=true;DoubleBuffered=true;
        var nav=Box(0,0,1000,62);nav.BackColor=Color.FromArgb(24,24,27);
        nav.Paint+=delegate(object s,PaintEventArgs e){
            using(var b=new SolidBrush(red))for(int n=0;n<3;n++){
                int x=18+10*n;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                e.Graphics.FillPolygon(b,new[]{new Point(x,41),new Point(x+7,41),new Point(x+21,20),new Point(x+14,20)});
            }
        };
        Caption(nav,"LIVERPOOL",68,0,132,60,14,white,true);
        string[] names={"Home","Gaming","Display","Performance","Cooling","System"};int at=210;
        for(int i=0;i<6;i++){
            int index=i,w=i==3?128:94;
            var b=tabs[i]=ActionButton(nav,names[i],at,0,w,delegate{SelectPage(index);});
            b.BackColor=nav.BackColor;b.Height=62;b.FlatAppearance.MouseOverBackColor=panel;
            b.Paint+=delegate(object s,PaintEventArgs e){if(page==index)using(var pen=new Pen(red,4))e.Graphics.DrawLine(pen,12,60,b.Width-12,60);};
            at+=w;pages[i]=Box(20,80,960,534);pages[i].BackColor=bg;
        }
        ActionButton(nav,"Refresh",872,14,108,RefreshDevice);
        notice=Caption(this,"",20,620,960,32,9,muted);
        var home=pages[0];var hero=Card(home,0,0,960,178);hero.Paint+=Art;
        headlineTag=Caption(hero,"",22,14,295,20,9,red,true);
        homeMode=Caption(hero,"",325,14,380,20,9,white,true);homeMode.BackColor=Color.Transparent;
        headline=Caption(hero,"",19,34,610,44,21,white,true);
        status=Caption(hero,"",22,78,603,31,10,white);
        foreach(var label in new[]{headlineTag,headline,status})label.BackColor=Color.Transparent;
        install=ActionButton(hero,"Install driver",22,121,148,InstallDriver,true);
        test=ActionButton(hero,"Draw test",181,121,110,Draw);
        arm=ActionButton(hero,"Stage 8",302,121,98,delegate{Stage(8);});
        reset=ActionButton(hero,"Stage 0",411,121,98,delegate{Stage(0);});
        copyTest=ActionButton(hero,"Test 2D once",181,121,155,QueueCopy);
        result=Caption(home,"",1,182,955,38,9,mint);
        string[] titles={"GPU   /   3D ENGINE","APU   /   TEMPERATURE","SYSTEM   /   CPU"};
        for(int i=0;i<3;i++){
            var p=Card(home,i*324,224,312,126);
            metricTitles[i]=Caption(p,titles[i],16,9,280,21,9,muted,true);
            values[i]=Caption(p,"—",14,31,285,43,21,white,true);
            charts[i]=new Chart{Ink=i==1?Color.FromArgb(255,164,91):i==2?Color.FromArgb(126,182,255):red,Bounds=new Rectangle(14,78,284,38)};
            p.Controls.Add(charts[i]);
        }
        var profile=Card(home,0,362,312,172);
        Caption(profile,"Global profile",16,8,270,33,13,white,true);
        AddSelector(profile,global,16,53,280);global.Items.AddRange(PresetNames);
        global.SelectedIndexChanged+=delegate{SelectProfile();};
        Caption(profile,"Applies at launch. Individual game settings take priority.",16,89,277,45,9,muted);
        ActionButton(profile,"Edit settings",16,132,140,delegate{SelectPage(2);}).Height=27;
        diagnostics=Card(home,324,362,636,172);
        Caption(diagnostics,"Gladius display",16,9,300,31,13,white,true);
        handoff=Caption(diagnostics,"",16,39,606,61,9,white);
        startup=Caption(diagnostics,"",16,100,606,66,9,muted);
        quick=Card(home,324,362,636,172);
        Caption(quick,"Recently played",16,9,356,33,13,white,true);
        ActionButton(quick,"Game library",477,10,142,delegate{SelectPage(1);}).Height=29;
        for(int i=0;i<2;i++){
            int j=i;recent[i]=Caption(quick,"",17,49+54*i,455,46,10,white);
            play[i]=ActionButton(quick,"Launch",500,55+54*i,119,delegate{StartGame(shortcuts[j]);});
        }
        BuildLibrary();BuildDisplay();BuildPerformance();BuildCooling();BuildSystem();
        global.SelectedIndex=LoadDefaults();SelectPage(0);
    }
    void UpdateHome(){
        headlineTag.Text=(Device.ProOnly?"PRO ONLY":"PS4 GRAPHICS")+"    /    0.7.0    /    "+(dev.Found?(dev.Liverpool?"LIVERPOOL":"GLADIUS"):"OFFLINE");
        modeLabel.Text=DisplayMode();homeMode.Text=modeLabel.Text.Replace("Primary     /     ","");health.Text=HealthText();UpdateRecent();
    }
    void UpdateRecent(){
        var sorted=new System.Collections.Generic.List<Game>(entries);
        sorted.Sort((a,b)=>b.LastPlayed.CompareTo(a.LastPlayed));
        for(int i=0;i<2;i++){
            Game game=shortcuts[i]=i<sorted.Count?sorted[i]:null;
            recent[i].Text=game==null?(i==0?"Add a game to save your first launch profile.":""):Path.GetFileNameWithoutExtension(game.Exe)+"     /     "+(game.LastPlayed==0?"Ready to play":game.Seconds/60+" min played");
            play[i].Visible=game!=null;play[i].Enabled=dev!=null && dev.CanRender && monitor!=IntPtr.Zero && active==null;
        }
    }
    void BuildCooling(){
        var p=Card(pages[4],0,0,622,534);
        Caption(p,"Fan response",22,16,340,42,18,white,true);
        Caption(p,"42EDK II   /   REFERENCE CURVE",23,63,450,22,9,red,true);
        var plot=Card(p,22,102,572,292);
        plot.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int[] temps={50,60,70,75,80},levels={0,15,40,70,100};var pts=new Point[5];
            using(var grid=new Pen(control))using(var line=new Pen(red,3))using(var fill=new LinearGradientBrush(plot.ClientRectangle,Color.FromArgb(130,hot),Color.FromArgb(5,hot),90f)){
                for(int i=0;i<5;i++){
                    int y=243-54*i;g.DrawLine(grid,54,y,546,y);
                    TextRenderer.DrawText(g,(25*i)+"%",Font,new Point(0,y-9),muted);
                    int x=54+(temps[i]-50)*16;pts[i]=new Point(x,243-216*levels[i]/100);
                    TextRenderer.DrawText(g,temps[i]+"°C",Font,new Point(x-17,258),muted);
                }
                var area=new Point[6];pts.CopyTo(area,0);area[5]=new Point(534,243);g.FillPolygon(fill,area);g.DrawLines(line,pts);
                foreach(var pt in pts)g.FillEllipse(Brushes.White,pt.X-4,pt.Y-4,8,8);
            }
        };
        Caption(p,"Firmware defaults at 50, 60, 70, 75 and 80 °C. The percentages adjust the controller threshold. They do not measure fan speed or show your active curve.",23,407,566,90,10,muted);
        var side=Card(pages[4],634,0,326,534);
        Caption(side,"APU TEMPERATURE",20,23,275,26,9,muted,true);thermal=Caption(side,"—",18,52,280,60,26,white,true);
        Caption(side,"Firmware managed",20,137,285,36,14,white,true);
        Caption(side,"Use 42EDK II Setup to choose Auto, Fixed or Curve. Leave Auto selected until you have verified cooling on your console.",20,179,278,115,10,muted);
        Caption(side,"Experimental / Unverified Hardware",20,309,289,45,10,red,true);
        Caption(side,"Fan writes, clock targets and power limits are unavailable on this driver.",20,359,282,72,10,muted);
        ActionButton(side,"Apply tuning",20,461,280,delegate{}).Enabled=false;
    }
    void BuildSystem(){
        var p=Card(pages[5],0,0,960,534);
        Caption(p,"Driver health",22,18,375,44,18,white,true);
        glButton=ActionButton(p,"OpenGL test",396,22,160,ProbeGl);
        ActionButton(p,"Check again",570,22,144,RefreshDevice);
        ActionButton(p,"Save report",727,22,208,Report,true);
        health=Caption(p,"",24,73,910,340,10,white);
        Caption(p,"Safe reset clears launch overrides for future games. Use Stage 0 on Home for driver recovery.",24,421,900,37,10,muted);
        ActionButton(p,"Reset launch settings",24,472,223,SafeReset);
        session=Caption(p,"",265,469,640,40,9,muted);
    }
}
