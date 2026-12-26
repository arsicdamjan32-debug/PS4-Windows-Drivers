using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

partial class Dashboard {
    static readonly Color raised=Color.FromArgb(40,40,40),soft=Color.FromArgb(149,149,149);
    static readonly string[] sections={"Home","Gaming","Performance","System"};
    static readonly string[] subNames={"Overview","Games","Graphics","Metrics","Cooling","Driver health","Display","Graphics tests","Advisors"};
    static readonly int[] group={0,1,1,2,2,3,1,3,1};
    readonly Button[] mainTabs=new Button[4];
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
            mainTabs[i].ForeColor=i==group[page]?white:soft;mainTabs[i].Invalidate();
        }
        int x=0;
        foreach(int n in new[]{0,1,2,8,6,3,4,5,7}){
            pages[n].Visible=n==next;tabs[n].Visible=group[page]==group[n];
            if(group[page]==group[n]){tabs[n].Left=x;x+=tabs[n].Width;}
            tabs[n].ForeColor=n==next?white:soft;tabs[n].Invalidate();
        }
        notice.Visible=next!=2;
        if(next==5 && dev!=null)health.Text=HealthText();
        if(next==7)UpdateTestSummary();
        if(next==2)SyncSwitches();
        if(next==8)UpdateAdvisors();
    }
    Button Link(Panel parent,string text,int x,Action click,Func<bool> active,bool large){
        var font=Face(large?20:18);
        int w=TextRenderer.MeasureText(text,font,Size.Empty,TextFormatFlags.NoPadding).Width+S(32);
        var selected=new Font("Segoe UI Semibold",font.Size,FontStyle.Regular,GraphicsUnit.Pixel);
        var b=ActionButton(parent,text,x,0,w,click);b.Height=parent.Height;b.BackColor=parent.BackColor;
        b.Font=font;b.FlatAppearance.MouseOverBackColor=control;
        b.ForeColorChanged+=delegate{b.Font=b.ForeColor==white?selected:font;};
        b.Disposed+=delegate{font.Dispose();selected.Dispose();};
        b.Paint+=delegate(object sender,PaintEventArgs e){
            if(!active())return;
            int width=TextRenderer.MeasureText(text,b.Font,Size.Empty,TextFormatFlags.NoPadding).Width;
            using(var ink=new SolidBrush(hot))e.Graphics.FillRectangle(ink,(b.Width-width)/2,b.Height-S(5),width,S(4));
        };
        return b;
    }
    Button Glyph(Panel parent,string label,string glyph,int x,int w,Action action,bool right=false){
        var b=ActionButton(parent,glyph,S(x),0,S(w),action);
        b.Font=new Font("Segoe MDL2 Assets",Math.Max(11,S(parent==captionBar?13:21)),FontStyle.Regular,GraphicsUnit.Pixel);
        b.AccessibleName=label;tips.SetToolTip(b,label);b.Height=parent.Height;b.ForeColor=soft;b.BackColor=parent.BackColor;
        b.FlatAppearance.MouseOverBackColor=label=="Close"?hot:control;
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
        Glyph(captionBar,"Export diagnostics","\uEBE8",1312,48,Report,true);
        Glyph(captionBar,"Graphics tests","\uE897",1360,48,delegate{SelectPage(7);},true);
        Glyph(captionBar,"Minimize","\uE921",1408,48,delegate{WindowState=FormWindowState.Minimized;},true);
        Glyph(captionBar,"Maximize or restore","\uE922",1456,48,MaximizePanel,true);
        Glyph(captionBar,"Close","\uE8BB",1504,47,Close,true);
        upper=Box(0,S(32),ClientSize.Width,S(55));upper.BackColor=raised;
        var logo=ActionButton(upper,"",0,0,S(56),delegate{SelectPage(0);},true);logo.Height=upper.Height;logo.AccessibleName="Liverpool Home";
        logo.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform((float)zoom,(float)zoom);
            g.FillPolygon(Brushes.White,new[]{new Point(15,15),new Point(23,23),new Point(23,33),new Point(33,33),new Point(41,41),new Point(15,41)});
            g.FillPolygon(Brushes.White,new[]{new Point(26,15),new Point(41,15),new Point(41,30),new Point(35,24),new Point(30,29),new Point(27,26),new Point(32,21)});
        };
        previousPage=Glyph(upper,"Back","\uE72B",56,56,delegate{Jump(-1);});
        nextPage=Glyph(upper,"Forward","\uE72A",112,56,delegate{Jump(1);});
        int at=S(168);
        for(int i=0;i<sections.Length;i++){
            int id=i;
            mainTabs[i]=Link(upper,sections[i],at,delegate{SelectPage(new[]{0,2,3,5}[id]);},()=>group[page]==id,true);at+=mainTabs[i].Width;
        }
        BuildSearch();
        Glyph(upper,"Games","\uE735",1328,56,delegate{SelectPage(1);},true);
        Glyph(upper,"Last launch","\uEA8F",1384,56,delegate{Details("Last launch",gameOutcome.Text);},true);
        Glyph(upper,"Driver health","\uE713",1440,56,delegate{SelectPage(5);},true);
        Glyph(upper,"Refresh driver state","\uE72C",1496,55,RefreshDevice,true);
        lower=Box(0,S(87),ClientSize.Width,S(57));
        lower.Paint+=delegate(object sender,PaintEventArgs e){
            for(int y=0;y<S(7);y++)using(var pen=new Pen(Color.FromArgb(96-y*12,0,0,0)))e.Graphics.DrawLine(pen,0,y,lower.Width,y);
        };
        for(int i=0;i<pages.Length;i++){
            int id=i;
            tabs[i]=Link(lower,subNames[i],0,delegate{SelectPage(id);},()=>page==id,false);
            pages[i]=Box(0,0,i==2?S(1551):960,i==2?S(871):534);pages[i].BackColor=bg;
        }
        Glyph(lower,"Reset launch settings","\uE7A7",1496,55,SafeReset,true);
        notice=Caption(this,"",20,629,960,25,9,muted);
        CenterPages();SizeChanged+=delegate{CenterPages();};
    }
}
