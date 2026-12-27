using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

partial class Dashboard {
    readonly Button[] tiles=new Button[5],switches=new Button[6];
    readonly Label[] summaries=new Label[6];
    readonly string[] tileNames={"Power Saver","Balanced","Performance","Competitive","Custom"};
    readonly string[] descriptions={
        "Limit games to 30 FPS and request vertical sync.",
        "Target 60 FPS with vertical sync and a two-frame queue for smoother frame delivery.",
        "Request uncapped frames with vertical sync off.",
        "Request a one-frame queue with no frame cap or vertical sync.",
        "Choose launch options for your games. Inherit keeps the driver default."};
    Label adapterName,tileInfo,tileTitle,previewTitle,previewCaption,limit;
    Button viewButton,slider;
    Panel basicOptions,advancedOptions;
    bool advanced;
    const string profileCaption="Launch preferences for compatible games";
    static readonly Color optionInk=Color.FromArgb(141,141,141);
    Label GraphicText(Control p,string text,int x,int y,int w,int h,int px,Color ink,bool bold=false){
        var l=Caption(p,text,S(x),S(y),S(w),S(h),9,ink);l.Font=Face(px,bold);return l;
    }
    Panel Block(Control parent,int x,int y,int w,int h){return Card(parent,S(x),S(y),S(w),S(h));}
    // Graphics uses fixed logical bounds. Create the corner clip only once.
    void RoundPanel(Control item){
        int d=S(8),right=item.Width-d,bottom=item.Height-d;
        using(var corners=new GraphicsPath()){
            corners.AddArc(0,0,d,d,180,90);corners.AddArc(right,0,d,d,270,90);
            corners.AddArc(right,bottom,d,d,0,90);corners.AddArc(0,bottom,d,d,90,90);
            corners.CloseFigure();item.Region=new Region(corners);
        }
    }
    void UpdateTiles(){
        int selected=global.SelectedIndex;
        tileTitle.Text=previewTitle.Text=tileNames[selected];tileInfo.Text=descriptions[selected];
        previewCaption.Text=profileCaption;
        for(int i=0;i<tiles.Length;i++){
            var t=tiles[i];bool on=i==selected;
            t.BackColor=on?hot:panel;t.ForeColor=on?white:optionInk;
            t.FlatAppearance.BorderColor=on?Color.FromArgb(240,18,65):Color.FromArgb(49,49,49);t.FlatAppearance.MouseOverBackColor=on?hot:raised;
            t.AccessibleDescription=on?"Selected":descriptions[i];t.Invalidate();
        }
    }
    void SyncSwitches(){
        if(changing || slider==null || defaults[0].SelectedIndex<0)return;
        for(int i=0;i<defaults.Length;i++){
            var c=defaults[i];if(c.SelectedIndex<0)continue;
            if(summaries[i]!=null)summaries[i].Text=c.Text=="On"?"Enabled":c.Text=="Off"?"Disabled":c.Text;
            if(switches[i]!=null){
                if(i==5)summaries[i].Text=c.SelectedIndex==1?"Enabled":c.Text;
                switches[i].AccessibleDescription=c.Text;switches[i].Invalidate();
            }
        }
        int cap=defaults[0].SelectedIndex;
        limit.Text=cap<2?(cap==0?"Auto":"Off"):Game.Values[0][cap].ToString();
        slider.AccessibleDescription=defaults[0].Text;slider.Invalidate();
        viewButton.Text=advanced?"Advanced View":"Basic View";
        advancedOptions.Visible=advanced;basicOptions.Visible=!advanced;
        apiOptions.Visible=apiHeading.Visible=advanced;profilePreview.Visible=!advanced;
    }
    void ChangeOption(int index,int option){
        if(option==defaults[index].SelectedIndex)return;
        if(global.SelectedIndex!=4){
            CopyPreset();global.SelectedIndex=4;
        }
        defaults[index].SelectedIndex=option;
    }
    static void Symbol(Graphics g,Pen p,int id){
        g.SmoothingMode=SmoothingMode.AntiAlias;p.LineJoin=LineJoin.Round;
        switch(id){
            case 0:
                g.DrawRectangle(p,-14,-19,28,42);g.DrawLine(p,-6,-23,6,-23);g.FillRectangle(p.Brush,-10,-10,20,29);break;
            case 1:
                g.DrawRectangle(p,-24,-19,48,38);g.FillEllipse(p.Brush,1,-11,13,13);
                g.FillPolygon(p.Brush,new[]{new Point(-23,17),new Point(-11,1),new Point(2,15),new Point(13,6),new Point(23,17)});break;
            case 2:
                g.FillPolygon(p.Brush,new[]{new Point(-8,-23),new Point(16,-23),new Point(4,-3),new Point(14,-3),new Point(-14,23),new Point(-6,1),new Point(-16,1)});break;
            case 3:
                g.DrawEllipse(p,-19,-19,38,38);g.DrawLines(p,new[]{new Point(-10,0),new Point(-3,7),new Point(10,-7)});break;
            default:
                p.LineJoin=LineJoin.Round;
                for(int j=-1;j<=1;j++){
                    int x=j==0?15:-15;g.DrawRectangle(p,-19,j*14-3,38,6);g.FillEllipse(p.Brush,x-7,j*14-7,14,14);
                }break;
        }
    }
    // Fit the Liverpool wordmark to the card independent of font substitutions.
    static void Wordmark(Graphics g,string text,string family,FontStyle style,int width,int top,int height){
        using(var font=new Font(family,48,style,GraphicsUnit.Pixel))
        using(var face=font.FontFamily)
        using(var outline=new GraphicsPath())
        using(var format=StringFormat.GenericTypographic){
            outline.AddString(text,face,(int)font.Style,48,Point.Empty,format);
            var box=outline.GetBounds();if(box.IsEmpty)return;
            var saved=g.Save();g.TranslateTransform((555-width)/2f,top);
            g.ScaleTransform(width/box.Width,height/box.Height);g.TranslateTransform(-box.X,-box.Y);
            g.FillPath(Brushes.White,outline);g.Restore(saved);
        }
    }
    // Paint at a fixed logical size to keep the profile art sharp on scaled displays.
    void ProfileArt(object sender,PaintEventArgs e){
        var bounds=((Control)sender).ClientRectangle;var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.FromArgb(3,3,3));
        g.ScaleTransform(bounds.Width/555f,bounds.Height/312f);
        // Opposing diagonal highlights converge under the wordmark.
        for(int j=-2;j<=4;j++){
            int x=115+j*111;
            for(int sign=-1;sign<=1;sign+=2){
                int y=156+sign*156,dx=sign==1?166:180;
                var path=new[]{new Point(x-111,y),new Point(x,y),new Point(x+dx,156),new Point(x+dx-111,156)};
                Color light=j==1?Color.FromArgb(47,4,4):j==0?Color.FromArgb(40,6,3):Color.FromArgb(16,14,14);
                using(var brush=new LinearGradientBrush(new Point(x+dx,156),new Point(x+dx-63,156-sign*62),light,Color.Black)){
                    brush.InterpolationColors=new ColorBlend{Positions=new[]{0f,.26f,.65f,1f},Colors=new[]{light,Color.FromArgb(10,2,2),Color.Black,Color.FromArgb(7,6,6)}};
                    g.FillPolygon(brush,path);
                }
                if(j==0)using(var edge=new Pen(sign==1?Color.FromArgb(110,165,12,5):Color.FromArgb(90,183,50,10),6))g.DrawLine(edge,x,y,x+dx,156);
            }
        }
        using(var shade=new LinearGradientBrush(new Rectangle(0,0,555,312),Color.FromArgb(126,0,0,0),Color.FromArgb(12,0,0,0),0f))g.FillRectangle(shade,0,0,555,312);
        Wordmark(g,"LIVERPOOL","Segoe UI Black",FontStyle.Bold,220,98,42);
        Wordmark(g,"Software","Segoe UI Semibold",FontStyle.Regular,220,159,29);
        Wordmark(g,Device.ProOnly?"PS4 Pro Edition":"PS4 Graphics Edition","Segoe UI",FontStyle.Regular,220,198,18);
    }
    void HighlightOption(Control c,string title,string text){
        c.MouseEnter+=delegate{previewTitle.Text=title;previewCaption.Text=text;};
        c.MouseLeave+=delegate{if(global.SelectedIndex<0)return;
            previewTitle.Text=tileNames[global.SelectedIndex];previewCaption.Text=profileCaption;};
    }
    void BuildGraphics(){
        var p=pages[2];
        p.Paint+=delegate(object sender,PaintEventArgs e){
            TabShadow(e.Graphics,p.Width);
            using(var shade=new LinearGradientBrush(new Rectangle(0,0,1,S(509)),Color.FromArgb(20,20,20),bg,90f))
                e.Graphics.FillRectangle(shade,0,S(92),S(1140),S(417));
        };
        var heading=GraphicText(p,"Global Gaming Experience",4,60,530,32,18,optionInk);
        heading.Font=new Font("Segoe UI Semibold",Math.Max(12,S(18)),FontStyle.Regular,GraphicsUnit.Pixel);
        viewButton=ActionButton(p,"Basic View",S(1368),S(40),S(168),delegate{advanced=!advanced;SyncSwitches();});
        viewButton.Height=S(40);viewButton.Font=Face(14);viewButton.BackColor=bg;viewButton.ForeColor=optionInk;
        viewButton.TextAlign=ContentAlignment.MiddleLeft;viewButton.Padding=new Padding(S(8),0,0,0);RoundPanel(viewButton);
        viewButton.FlatAppearance.BorderSize=S(2);viewButton.FlatAppearance.BorderColor=Color.FromArgb(65,65,65);
        viewButton.Paint+=delegate(object sender,PaintEventArgs e){
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            int a=S(advanced?23:17),b=S(advanced?17:23);
            using(var pen=new Pen(soft,2))e.Graphics.DrawLines(pen,new[]{new Point(S(134),a),new Point(S(140),b),new Point(S(146),a)});
        };
        var header=Block(p,8,104,1528,181);RoundPanel(header);
        var info=Block(header,0,0,382,181);info.BackColor=Color.FromArgb(48,48,48);
        Block(header,382,0,2,181).BackColor=bg;
        tileTitle=GraphicText(info,"",12,21,353,27,14,white);
        tileInfo=GraphicText(info,"",12,51,349,97,12,optionInk);tileInfo.TextAlign=ContentAlignment.TopLeft;
        int[] order={2,1,0,3,4};
        for(int i=0;i<5;i++){
            int id=order[i];
            var tile=tiles[id]=ActionButton(header,tileNames[id],S(400+i*222),S(16),S(222),delegate{global.SelectedIndex=id;});
            tile.Height=S(149);tile.Padding=new Padding(0,0,0,S(25));tile.TextAlign=ContentAlignment.BottomCenter;tile.Font=Face(18);
            RoundPanel(tile);
            tile.FlatAppearance.BorderSize=Math.Max(1,S(2));tips.SetToolTip(tile,descriptions[id]);
            tile.Paint+=delegate(object s,PaintEventArgs e){
                var snap=e.Graphics.Save();e.Graphics.TranslateTransform(tile.Width/2,S(63));e.Graphics.ScaleTransform((float)zoom,(float)zoom);
                using(var pen=new Pen(tile.ForeColor,4))Symbol(e.Graphics,pen,id);
                e.Graphics.Restore(snap);
            };
        }
        adapterName=GraphicText(p,"",5,311,1450,36,14,white);
        GraphicText(p,"Graphics Options",5,381,340,32,12,optionInk);
        advancedOptions=Block(p,8,437,732,424);advancedOptions.BackColor=bg;
        for(int i=0;i<6;i++){
            int j=i;
            var row=Block(advancedOptions,0,i*70,732,62);var left=Block(row,0,0,366,62);left.BackColor=raised;
            RoundPanel(row);Block(row,366,0,2,62).BackColor=bg;
            GraphicText(left,Game.Titles[i],12,0,342,62,15,white);
            var c=defaults[i]=new ComboBox();AddSelector(row,c,S(382),Math.Max(3,(S(62)-28)/2),S(330));
            c.Items.AddRange(Game.Labels[i]);c.AccessibleName=Game.Titles[i];
            c.SelectedIndexChanged+=delegate{if(!changing && global.SelectedIndex!=4){int option=defaults[j].SelectedIndex;CopyPreset();profiles[4][j]=option;global.SelectedIndex=4;}else SaveProfile();};
        }
        basicOptions=Block(p,8,437,732,424);basicOptions.BackColor=bg;
        ToggleRow(5,0,"Require PS4 GPU","","Check the live driver and matching graphics test before launching a game.");
        ToggleRow(4,72,"D3D11 overlay","Show performance metrics","Request the driver overlay for compatible Direct3D 11 games.");
        ToggleRow(3,144,"Anisotropic filtering","Enhances texture clarity","Switch between 1x and 2x. Choose other levels in Advanced View.");
        ToggleRow(1,216,"Vertical sync","Synchronize frame delivery","Request synchronization with the display refresh rate.");
        BuildLimit();
        BuildApiOptions(p);
        var card=profilePreview=Block(p,804,437,555,429);card.BackColor=raised;RoundPanel(card);
        var top=Block(card,0,0,555,76);top.BackColor=raised;
        previewTitle=GraphicText(top,"",13,0,518,49,15,white,true);
        var art=Block(card,0,76,555,312);art.Paint+=ProfileArt;
        previewCaption=GraphicText(card,"",21,389,514,40,13,optionInk);
        previewCaption.Font=new Font("Segoe UI Semibold",Math.Max(11,S(13)),FontStyle.Regular,GraphicsUnit.Pixel);
    }
    void HelpIcon(Panel left,Label label,string title,string help,bool twoLines,bool highlight=false){
        int x=Math.Min(S(321),label.Left+TextRenderer.MeasureText(title,label.Font).Width+S(6));
        var question=ActionButton(left,"",x,S(twoLines?4:16),S(24),delegate{Details(title,help);});
        question.Height=S(24);question.BackColor=raised;question.AccessibleName=title+" help";
        question.Paint+=delegate(object s,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(question.Width/2f,question.Height/2f);g.ScaleTransform((float)zoom,(float)zoom);
            if(highlight){using(var fill=new SolidBrush(Color.FromArgb(17,77,135)))g.FillEllipse(fill,-8,-8,16,16);}
            else using(var pen=new Pen(soft,2))g.DrawEllipse(pen,-8,-8,16,16);
            using(var detail=new Pen(highlight?muted:soft,1.7f)){
                g.DrawArc(detail,-2.5f,-4,5,4.5f,180,265);g.DrawLine(detail,0,0,0,2);g.DrawLine(detail,0,3,0,5);
            }
        };
        tips.SetToolTip(question,help);HighlightOption(question,title,help);
    }
    void ToggleRow(int index,int y,string title,string hint,string help){
        var row=Block(basicOptions,0,y,732,56);var left=Block(row,0,0,366,56);left.BackColor=raised;
        RoundPanel(row);Block(row,366,0,2,56).BackColor=bg;
        var label=GraphicText(left,title,12,hint==""?0:3,302,hint==""?56:29,14,white);
        HelpIcon(left,label,title,help,hint!="",index==5);
        if(hint!="")HighlightOption(GraphicText(left,hint,12,29,340,24,12,optionInk),title,help);
        summaries[index]=GraphicText(row,"",380,0,273,56,14,optionInk);
        var sw=switches[index]=ActionButton(row,"",S(668),0,S(62),delegate{
            int current=defaults[index].SelectedIndex;
            // The route's second override is a deliberate software comparison.
            // Never enable it by turning off the GPU launch check.
            ChangeOption(index,index==5?(current==1?0:1):current>=2?1:2);
        });
        sw.Height=S(56);sw.AccessibleName=title;sw.BackColor=panel;tips.SetToolTip(sw,help);
        foreach(var c in new Control[]{label,sw,summaries[index]})HighlightOption(c,title,help);
        summaries[index].Cursor=Cursors.Hand;summaries[index].Click+=delegate{sw.PerformClick();};
        sw.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform((float)zoom,(float)zoom);
            int state=defaults[index].SelectedIndex;
            bool on=index==5?state==1:state>=2;
            using(var brush=new SolidBrush(on?hot:Color.FromArgb(126,126,126))){
                g.FillRectangle(brush,22,22,19,12);g.FillEllipse(brush,16,22,12,12);g.FillEllipse(brush,35,22,12,12);
            }
            g.FillEllipse(Brushes.White,state==0?23:on?31:15,20,16,16);
            if(state==0)g.DrawLine(Pens.Gray,28,28,34,28);
        };
    }
    internal void CheckProfileControls(Action<bool,string> check,Action render){
        if(!preview)throw new InvalidOperationException();
        int original=global.SelectedIndex;int[] saved=(int[])profiles[4].Clone(),savedApi=(int[])apiCustom.Clone();
        tiles[1].PerformClick();switches[1].PerformClick();
        check(global.SelectedIndex==4 && defaults[1].SelectedIndex==1 && profiles[1][1]==2 && defaults[0].SelectedIndex==6,"Basic View clones the preset before editing");
        switches[5].PerformClick();check(defaults[5].SelectedIndex==0,"Disabling GPU requirement never forces CPU rendering");
        switches[5].PerformClick();check(defaults[5].SelectedIndex==1,"Require PS4 GPU selects hardware");
        for(int i=0;i<Game.Values[0].Length;i++)check(NearestCap(CapPosition(i))==i,"Frame slider round trip "+Game.Labels[0][i]);
        ChangeOption(0,7);check(limit.Text=="90","Frame slider selects mapped FPS");
        viewButton.PerformClick();check(advancedOptions.Visible && !basicOptions.Visible,"Advanced View");render();
        tiles[2].PerformClick();defaults[2].SelectedIndex=3;
        check(global.SelectedIndex==4 && defaults[2].SelectedIndex==3 && profiles[2][2]==2,"Advanced edits leave presets intact");
        tiles[1].PerformClick();apiDefaults[2].SelectedIndex=4;apiDefaults[6].SelectedIndex=2;
        check(global.SelectedIndex==4 && apiOptions.Visible && apiCustom[2]==4 && apiCustom[6]==2 && apiBase[2]==0 && profiles[4][0]==6,"OpenGL/Vulkan profile edits preserve shared preset");
        viewButton.PerformClick();profiles[4]=saved;apiCustom=savedApi;global.SelectedIndex=original;SelectProfile();
    }
    // A linear FPS scale leaves Auto and Uncapped below the first real target.
    static double CapPosition(int i){
        int[] values=Game.Values[0];
        return (i==0?0.0:i==1?values[2]/2.0:values[i])/values[values.Length-1];
    }
    static int NearestCap(double fraction){
        int i=0;
        while(i+1<Game.Values[0].Length && fraction>=(CapPosition(i)+CapPosition(i+1))*.5)i++;
        return i;
    }
    void BuildLimit(){
        var row=Block(basicOptions,0,274,732,56);var left=Block(row,0,0,366,56);left.BackColor=raised;
        RoundPanel(row);Block(row,366,0,2,56).BackColor=bg;
        const string title="Frame limit (FPS)",hint="Use the arrow keys or drag to set the frame-rate target.";
        var caption=GraphicText(left,title,12,0,341,56,14,white);
        HelpIcon(left,caption,title,hint,false);HighlightOption(caption,title,hint);
        limit=GraphicText(row,"",382,14,60,28,14,muted);limit.TextAlign=ContentAlignment.MiddleCenter;
        limit.BackColor=raised;limit.BorderStyle=BorderStyle.FixedSingle;
        slider=ActionButton(row,"",S(469),0,S(255),delegate{});slider.AccessibleName="Frame limit";slider.Height=S(56);slider.BackColor=panel;
        slider.FlatAppearance.MouseOverBackColor=slider.FlatAppearance.MouseDownBackColor=panel;
        HighlightOption(slider,title,hint);HighlightOption(limit,title,hint);
        int max=Game.Values[0].Length-1;
        MouseEventHandler adjust=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Left)ChangeOption(0,NearestCap((e.X-S(8))/(239.0*zoom)));
        };
        slider.MouseDown+=adjust;slider.MouseMove+=adjust;
        slider.PreviewKeyDown+=delegate(object sender,PreviewKeyDownEventArgs e){if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right)e.IsInputKey=true;};
        slider.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right){ChangeOption(0,Math.Max(0,Math.Min(max,defaults[0].SelectedIndex+(e.KeyCode==Keys.Left?-1:1))));e.Handled=true;}
        };
        slider.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.ScaleTransform((float)zoom,(float)zoom);int x=(int)Math.Round(239*CapPosition(Math.Max(0,defaults[0].SelectedIndex)));
            using(var fill=new SolidBrush(hot))using(var track=new SolidBrush(Color.FromArgb(67,67,67))){
                g.FillRectangle(track,8,26,239,4);g.FillRectangle(fill,8,26,x,4);g.FillRectangle(Brushes.White,2+x,18,12,20);
            }
        };
    }
}
