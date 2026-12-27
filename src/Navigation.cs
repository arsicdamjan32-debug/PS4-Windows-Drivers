using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

partial class Dashboard {
    static readonly Color raised=Color.FromArgb(40,40,40),soft=Color.FromArgb(149,149,149);
    static readonly string[] sections={"Home","CPU","Gaming","Graphics Tests","Performance","System"};
    static readonly int[] landing={0,9,2,7,3,5};
    static readonly string[] subNames={"Overview","Games","Graphics","Metrics","Cooling","Driver health","Display","Graphics tests","Advisors","CPU"};
    // CPU and graphics tests remain reachable from Performance and System too.
    static readonly int[] group={0,2,2,4,4,5,2,5,2,4};
    static int Section(int n){return n==9?1:n==7?3:group[n];}
    readonly Button[] mainTabs=new Button[sections.Length];
    readonly System.Collections.Generic.List<int> trail=new System.Collections.Generic.List<int>();
    readonly ToolTip tips=new ToolTip();
    int position=-1;
    Button previousPage,nextPage;
    Panel upper,lower,captionBar;
    double zoom;
    int S(int n){return (int)Math.Round(n*zoom);}
    Font Face(float pixels,bool bold=false){return new Font("Segoe UI",Math.Max(11f,(float)(pixels*zoom)),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
    void FitWindow(bool compact){
        var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
        zoom=Math.Max(.652,Math.Min(1,Math.Min(bounds.Width/1551.0,bounds.Height/1015.0)));
        if(compact)zoom=.652;
        ClientSize=new Size(S(1551),S(1015));MaximizedBounds=bounds;
    }
    float contentScale;
    void ScaleText(Control node){
        foreach(Control c in node.Controls){
            if(c is Label || c is ButtonBase || c is ComboBox || c is TextBox){
                c.Font=new Font(c.Font.FontFamily,c.Font.Size*contentScale,c.Font.Style,c.Font.Unit);
                var list=c as ComboBox;if(list!=null)list.ItemHeight=(int)(21*contentScale);
            }
            ScaleText(c);
        }
    }
    void SizePages(){
        contentScale=(float)Math.Max(1,Math.Min(1.5,(ClientSize.Height-S(144)-53)/534.0));
        for(int i=0;i<pages.Length;i++)if(i!=2 && contentScale>1){
            pages[i].Scale(new SizeF(contentScale,contentScale));ScaleText(pages[i]);
        }
        notice.Width=pages[0].Width;notice.Font=Face(14);CenterPages();
    }
    void CenterPages(){
        if(upper==null || notice==null || WindowState==FormWindowState.Minimized)return;
        int width=ClientSize.Width,height=ClientSize.Height;
        upper.Width=lower.Width=captionBar.Width=width;
        for(int i=0;i<pages.Length;i++){
            var p=pages[i];p.Left=Math.Max(0,(width-p.Width)/2);
            p.Top=i==2?S(144):Math.Max(S(144)+5,S(144)+(height-S(144)-p.Height-26)/2);
        }
        notice.Location=new Point(pages[0].Left,Math.Max(height-26,pages[0].Bottom));
    }
    void Jump(int by){int next=position+by;if(next<0 || next>=trail.Count)return;position=next;ShowPage(trail[next]);}
    internal void SelectPage(int next){
        if(position>=0 && trail[position]==next)return;
        trail.RemoveRange(position+1,trail.Count-position-1);trail.Add(next);
        if(trail.Count>40)trail.RemoveAt(0);
        position=trail.Count-1;ShowPage(next);
    }
    void ShowPage(int next){
        page=next;
        previousPage.Enabled=position>0;nextPage.Enabled=position+1<trail.Count;
        for(int i=0;i<mainTabs.Length;i++){
            mainTabs[i].ForeColor=i==Section(page)?white:soft;mainTabs[i].Invalidate();
        }
        int x=0;
        foreach(int n in new[]{0,1,2,8,6,3,9,4,5,7}){
            pages[n].Visible=n==next;tabs[n].Visible=group[page]==group[n];
            if(group[page]==group[n]){tabs[n].Left=x;x+=tabs[n].Width;}
            tabs[n].ForeColor=n==next?white:soft;tabs[n].Invalidate();
        }
        notice.Visible=next!=2;
        if(next==5 && dev!=null)health.Text=HealthText();
        if(next==6 && dev!=null){scanStatus.Text=ScanoutText();UpdateDesktopRoute(true);}
        if(next==7)UpdateTestSummary();
        if(next==2)SyncSwitches();
        if(next==8)UpdateAdvisors();
        if(next==9)UpdateCpu();
    }
    void TabShadow(Graphics g,int width){
        using(var shadow=new LinearGradientBrush(new Rectangle(0,0,width,S(8)),Color.FromArgb(96,0,0,0),Color.FromArgb(0,0,0,0),90f))
            g.FillRectangle(shadow,0,0,width,S(8));
    }
    Button Link(Panel parent,string text,int x,Action click,Func<bool> active,bool large){
        var font=Face(large?20:18);
        var selected=new Font("Segoe UI Semibold",font.Size,FontStyle.Regular,GraphicsUnit.Pixel);
        // Use a device context for NoPadding. The context-free overload adds
        // glyph margins, progressively shifting tabs and their underlines.
        const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
        int w,line;
        using(var g=Graphics.FromHwnd(IntPtr.Zero)){
            line=TextRenderer.MeasureText(g,text,selected,Size.Empty,flags).Width;
            w=Math.Max(line,TextRenderer.MeasureText(g,text,font,Size.Empty,flags).Width)+S(32);
        }
        var b=ActionButton(parent,text,x,0,w,click);b.Height=parent.Height;b.BackColor=parent.BackColor;
        b.Font=font;b.FlatAppearance.MouseOverBackColor=control;
        b.ForeColorChanged+=delegate{b.Font=b.ForeColor==white?selected:font;};
        b.Disposed+=delegate{font.Dispose();selected.Dispose();};
        b.Paint+=delegate(object sender,PaintEventArgs e){
            if(!large)TabShadow(e.Graphics,b.Width);
            if(!active())return;
            using(var ink=new SolidBrush(hot))e.Graphics.FillRectangle(ink,(b.Width-line)/2,b.Height-S(large?5:6),line,S(4));
        };
        return b;
    }
    // Draw the toolbar with the same weights at all scales, including on
    // minimal images without the optional Windows icon fonts.
    enum Mark { Report,Help,Minimize,Maximize,Close,Back,Forward,Star,Bell,Gear,Refresh,Reset }
    static void DrawMark(Graphics g,Mark mark,Color color){
        using(var brush=new SolidBrush(color))using(var pen=new Pen(brush,2)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            switch(mark){
                case Mark.Report:
                    g.FillEllipse(brush,-5,-5,10,12);g.DrawLine(pen,-3,-7,3,-7);
                    for(int y=-4;y<=4;y+=4)g.DrawLine(pen,-8,y,8,y);break;
                case Mark.Help:
                    g.DrawEllipse(pen,-7,-7,14,14);g.DrawArc(pen,-2,-4,4,4,180,270);
                    g.FillEllipse(brush,-1,2,2,2);break;
                case Mark.Minimize:g.DrawLine(pen,-6,3,6,3);break;
                case Mark.Maximize:g.DrawRectangle(pen,-5,-5,10,10);break;
                case Mark.Close:g.DrawLine(pen,-5,-5,5,5);g.DrawLine(pen,-5,5,5,-5);break;
                case Mark.Back:case Mark.Forward:
                    if(mark==Mark.Forward)g.ScaleTransform(-1,1);
                    pen.Width=2.75f;g.DrawLine(pen,-8,0,8,0);
                    g.DrawLines(pen,new[]{new Point(-1,-8),new Point(-9,0),new Point(-1,8)});break;
                case Mark.Star:
                    g.FillPolygon(brush,new[]{new Point(0,-11),new Point(4,-4),new Point(12,-3),new Point(6,2),new Point(7,11),
                        new Point(0,7),new Point(-7,11),new Point(-6,2),new Point(-12,-3),new Point(-4,-4)});break;
                case Mark.Bell:
                    g.FillEllipse(brush,-2,-12,4,5);g.FillEllipse(brush,-8,-10,16,15);
                    g.FillPolygon(brush,new[]{new Point(-8,-3),new Point(8,-3),new Point(8,3),new Point(12,7),new Point(-12,7),new Point(-8,3)});
                    g.FillPie(brush,-3,6,6,6,0,180);break;
                case Mark.Gear:
                    pen.Width=5;g.DrawEllipse(pen,-6.5f,-6.5f,13,13);
                    for(int i=0;i<6;i++){g.FillRectangle(brush,-3,-12,6,5);g.RotateTransform(60);}
                    break;
                case Mark.Refresh:case Mark.Reset:
                    int radius=mark==Mark.Reset?6:9;
                    g.DrawArc(pen,-radius,-radius+1,radius*2,radius*2,-105,265);
                    g.DrawLines(pen,new[]{new Point(-1,-radius-3),new Point(-5,1-radius),new Point(-1,5-radius)});break;
            }
        }
    }
    Button Glyph(Panel parent,string label,Mark glyph,int x,int w,Action action,bool right=false){
        var b=ActionButton(parent,"",S(x),0,S(w),action);
        b.AccessibleName=label;tips.SetToolTip(b,label);b.Height=parent.Height;b.ForeColor=soft;b.BackColor=parent.BackColor;
        b.FlatAppearance.MouseOverBackColor=glyph==Mark.Close?hot:control;
        b.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;var saved=g.Save();
            if(parent==lower)TabShadow(g,b.Width);
            g.TranslateTransform(b.Width/2f,b.Height/2f);g.ScaleTransform((float)zoom,(float)zoom);
            DrawMark(g,glyph,b.Enabled?b.ForeColor:Color.FromArgb(87,87,87));g.Restore(saved);
        };
        if(right)b.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        return b;
    }
    void MaximizePanel(){
        if(WindowState==FormWindowState.Maximized)WindowState=FormWindowState.Normal;
        else{MaximizedBounds=Screen.FromControl(this).WorkingArea;WindowState=FormWindowState.Maximized;}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    void Navigation(){
        captionBar=Box(0,0,ClientSize.Width,S(32));captionBar.BackColor=Color.FromArgb(48,48,48);
        captionBar.MouseDown+=delegate(object sender,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            if(e.Clicks==2){MaximizePanel();return;}
            if(WindowState==FormWindowState.Normal){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}
        };
        Glyph(captionBar,"Export diagnostics",Mark.Report,1312,48,Report,true);
        Glyph(captionBar,"Gaming Advisors",Mark.Help,1360,48,delegate{SelectPage(8);},true);
        Glyph(captionBar,"Minimize",Mark.Minimize,1408,48,delegate{WindowState=FormWindowState.Minimized;},true);
        Glyph(captionBar,"Maximize or restore",Mark.Maximize,1456,48,MaximizePanel,true);
        Glyph(captionBar,ShellHasTray?"Hide in tray. Right-click the tray icon to exit.":"Exit Liverpool",Mark.Close,1504,47,HidePanel,true);
        upper=Box(0,S(32),ClientSize.Width,S(55));upper.BackColor=raised;
        var logo=ActionButton(upper,"",0,0,S(56),delegate{SelectPage(0);},true);logo.Height=upper.Height;logo.AccessibleName="Liverpool Home";
        logo.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform((float)zoom,(float)zoom);
            g.FillPolygon(Brushes.White,new[]{new Point(15,15),new Point(23,23),new Point(23,33),new Point(33,33),new Point(41,41),new Point(15,41)});
            g.FillPolygon(Brushes.White,new[]{new Point(26,15),new Point(41,15),new Point(41,30),new Point(35,24),new Point(30,29),new Point(27,26),new Point(32,21)});
        };
        previousPage=Glyph(upper,"Back",Mark.Back,56,56,delegate{Jump(-1);});
        nextPage=Glyph(upper,"Forward",Mark.Forward,112,56,delegate{Jump(1);});
        int at=S(168);
        for(int i=0;i<sections.Length;i++){
            int id=i;
            mainTabs[i]=Link(upper,sections[i],at,delegate{SelectPage(landing[id]);},()=>Section(page)==id,true);at+=mainTabs[i].Width;
        }
        BuildSearch();
        Glyph(upper,"Games",Mark.Star,1328,56,delegate{SelectPage(1);},true);
        Glyph(upper,"Last launch",Mark.Bell,1384,56,delegate{Details("Last launch",gameOutcome.Text);},true);
        Glyph(upper,"Driver health",Mark.Gear,1440,56,delegate{SelectPage(5);},true);
        Glyph(upper,"Refresh driver state",Mark.Refresh,1496,55,RefreshDevice,true);
        lower=Box(0,S(87),ClientSize.Width,S(57));
        lower.Paint+=delegate(object sender,PaintEventArgs e){TabShadow(e.Graphics,lower.Width);};
        for(int i=0;i<pages.Length;i++){
            int id=i;
            tabs[i]=Link(lower,subNames[i],0,delegate{SelectPage(id);},()=>page==id,false);
            pages[i]=Box(0,0,i==2?S(1551):960,i==2?S(871):534);pages[i].BackColor=bg;
        }
        Glyph(lower,"Reset launch settings",Mark.Reset,1496,55,SafeReset,true);
        notice=Caption(this,"",20,629,960,25,9,muted);
        CenterPages();SizeChanged+=delegate{CenterPages();};
    }
}
