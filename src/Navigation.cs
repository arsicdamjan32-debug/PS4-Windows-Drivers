using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

partial class Dashboard {
    static readonly Color raised=Color.FromArgb(40,40,40);
    static readonly string[] sections={"Home","Gaming","Performance","System"};
    static readonly string[] subNames={"Overview","Games","Graphics","Metrics","Cooling","Driver health","Display","Graphics tests"};
    static readonly int[] group={0,1,1,2,2,3,1,3};
    readonly Button[] mainTabs=new Button[4];
    readonly System.Collections.Generic.List<int> trail=new System.Collections.Generic.List<int>();
    int position=-1;
    Button previousPage,nextPage;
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
            mainTabs[i].ForeColor=i==group[page]?white:muted;mainTabs[i].Invalidate();
        }
        int x=9;
        for(int n=0;n<pages.Length;n++){
            pages[n].Visible=n==next;tabs[n].Visible=group[page]==group[n];
            if(group[page]==group[n]){tabs[n].Left=x;x+=tabs[n].Width+8;}
            tabs[n].ForeColor=n==next?white:muted;tabs[n].Invalidate();
        }
        if(next==5 && dev!=null)health.Text=HealthText();
        if(next==7)UpdateTestSummary();
    }
    Button Link(Panel parent,string text,int x,int width,Action click,Func<bool> active,bool large){
        var b=ActionButton(parent,text,x,0,width,click);b.Height=parent.Height;b.BackColor=parent.BackColor;
        b.Font=new Font("Segoe UI",large?11:10,FontStyle.Regular);
        b.FlatAppearance.MouseOverBackColor=control;
        b.Paint+=delegate(object sender,PaintEventArgs e){
            if(!active())return;
            using(var ink=new SolidBrush(hot))e.Graphics.FillRectangle(ink,10,b.Height-3,b.Width-20,3);
        };
        return b;
    }
    void Navigation(){
        var bar=Box(0,0,1000,43);bar.BackColor=raised;
        var logo=ActionButton(bar,"",0,0,44,delegate{SelectPage(0);},true);logo.Height=43;logo.AccessibleName="Liverpool Home";
        logo.Paint+=delegate(object sender,PaintEventArgs e){
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            for(int i=0;i<3;i++){
                int x=6+7*i;
                e.Graphics.FillPolygon(Brushes.White,new[]{new Point(x,30),new Point(x+5,30),new Point(x+17,13),new Point(x+12,13)});
            }
        };
        previousPage=ActionButton(bar,"\u2190",49,3,36,delegate{Jump(-1);});
        nextPage=ActionButton(bar,"\u2192",85,3,36,delegate{Jump(1);});
        foreach(var b in new[]{previousPage,nextPage}){b.Font=new Font("Segoe UI",15);b.Height=37;b.BackColor=raised;}
        previousPage.AccessibleName="Back";nextPage.AccessibleName="Forward";
        int at=126;
        for(int i=0;i<sections.Length;i++){
            int id=i,w=i==2?128:i==0?74:90;
            mainTabs[i]=Link(bar,sections[i],at,w,delegate{SelectPage(new[]{0,2,3,5}[id]);},()=>group[page]==id,true);at+=w+3;
        }
        var testLink=ActionButton(bar,"Graphics tests",697,7,139,delegate{SelectPage(7);});
        testLink.Height=29;testLink.BackColor=panel;testLink.FlatAppearance.BorderColor=control;testLink.FlatAppearance.BorderSize=1;
        var refresh=ActionButton(bar,"\u21bb   Refresh",847,4,136,RefreshDevice);refresh.BackColor=raised;refresh.Font=new Font("Segoe UI",10);
        var lower=Box(0,43,1000,37);
        for(int i=0;i<pages.Length;i++){
            int id=i;
            tabs[i]=Link(lower,subNames[i],0,TextRenderer.MeasureText(subNames[i],Font).Width+31,delegate{SelectPage(id);},()=>page==id,false);
            pages[i]=Box(20,91,960,534);pages[i].BackColor=bg;
        }
        var resetLink=ActionButton(lower,"Reset profiles",849,2,134,SafeReset);
        resetLink.Font=new Font("Segoe UI",9);resetLink.ForeColor=muted;resetLink.BackColor=panel;
        notice=Caption(this,"",20,629,960,27,9,muted);
    }
}
