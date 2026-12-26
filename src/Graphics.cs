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
    Label GraphicText(Control p,string text,int x,int y,int w,int h,int px,Color ink,bool bold=false){
        var l=Caption(p,text,S(x),S(y),S(w),S(h),9,ink);l.Font=Face(px,bold);return l;
    }
    Panel Block(Control parent,int x,int y,int w,int h){return Card(parent,S(x),S(y),S(w),S(h));}
    void UpdateTiles(){
        int selected=global.SelectedIndex;
        tileTitle.Text=previewTitle.Text=tileNames[selected];tileInfo.Text=descriptions[selected];
        previewCaption.Text="Launch preferences for compatible Direct3D 11 games";
        for(int i=0;i<tiles.Length;i++){
            var t=tiles[i];bool on=i==selected;
            t.BackColor=on?hot:panel;t.ForeColor=on?white:soft;
            t.FlatAppearance.BorderColor=on?red:Color.FromArgb(51,51,51);t.FlatAppearance.MouseOverBackColor=on?hot:raised;
            t.AccessibleDescription=on?"Selected":descriptions[i];t.Invalidate();
        }
    }
    void SyncSwitches(){
        if(changing || slider==null || defaults[0].SelectedIndex<0)return;
        for(int i=0;i<defaults.Length;i++){
            var c=defaults[i];if(c.SelectedIndex<0)continue;
            if(summaries[i]!=null)summaries[i].Text=c.Text=="On"?"Enabled":c.Text=="Off"?"Disabled":c.Text;
            if(switches[i]!=null){switches[i].AccessibleDescription=c.Text;switches[i].Invalidate();}
        }
        int cap=defaults[0].SelectedIndex;
        limit.Text=cap<2?(cap==0?"Auto":"Off"):Game.Values[0][cap].ToString();
        slider.AccessibleDescription=defaults[0].Text;slider.Invalidate();
        viewButton.Text=advanced?"Advanced View":"Basic View";
        advancedOptions.Visible=advanced;basicOptions.Visible=!advanced;
    }
    void ChangeOption(int index,int option){
        if(option==defaults[index].SelectedIndex)return;
        if(global.SelectedIndex!=4){
            profiles[4]=(int[])profiles[global.SelectedIndex].Clone();global.SelectedIndex=4;
        }
        defaults[index].SelectedIndex=option;
    }
    static void Symbol(Graphics g,Pen p,int id){
        g.SmoothingMode=SmoothingMode.AntiAlias;p.LineJoin=LineJoin.Round;
        switch(id){
            case 0:
                g.DrawRectangle(p,-14,-20,28,42);g.DrawLine(p,-6,-24,6,-24);g.FillRectangle(p.Brush,-10,-10,20,28);break;
            case 1:
                g.DrawRectangle(p,-24,-19,48,38);g.FillEllipse(p.Brush,3,-11,13,13);
                g.FillPolygon(p.Brush,new[]{new Point(-23,17),new Point(-10,1),new Point(3,13),new Point(12,6),new Point(23,17)});break;
            case 2:
                g.FillPolygon(p.Brush,new[]{new Point(-8,-23),new Point(16,-23),new Point(4,-3),new Point(14,-3),new Point(-14,23),new Point(-6,1),new Point(-16,1)});break;
            case 3:
                g.DrawEllipse(p,-19,-19,38,38);g.DrawLines(p,new[]{new Point(-10,0),new Point(-3,7),new Point(10,-7)});break;
            default:
                for(int j=-1;j<=1;j++){int x=j==0?15:-15;g.DrawLine(p,-20,j*14,20,j*14);g.FillEllipse(p.Brush,x-7,j*14-7,14,14);}break;
        }
    }
    // Paint at a fixed logical size to keep the profile art sharp on scaled displays.
    void ProfileArt(object sender,PaintEventArgs e){
        var bounds=((Control)sender).ClientRectangle;var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.FromArgb(3,3,3));
        g.ScaleTransform(bounds.Width/555f,bounds.Height/312f);
        // A static vector treatment costs nothing between repaints.
        for(int j=-2;j<=3;j++){
            int x=107+j*101;
            for(int sign=-1;sign<=1;sign+=2){
                int y=156+sign*156;
                var path=new[]{new Point(x-101,y),new Point(x,y),new Point(x+157,156),new Point(x+56,156)};
                using(var brush=new LinearGradientBrush(new Point(x+157,156),new Point(x+107,156+sign*50),
                          j==1?Color.FromArgb(68,4,5):j==0?Color.FromArgb(43,4,2):Color.FromArgb(14,12,13),Color.Black)){
                    brush.WrapMode=WrapMode.TileFlipXY;g.FillPolygon(brush,path);
                }
                if(j==0 || j==1)using(var edge=new Pen(Color.FromArgb(j==0?75:38,177,28,10),4))g.DrawLine(edge,x,y,x+157,156);
            }
        }
        using(var shade=new LinearGradientBrush(new Rectangle(0,0,555,312),Color.FromArgb(140,0,0,0),Color.FromArgb(15,0,0,0),0f))g.FillRectangle(shade,0,0,555,312);
        using(var name=new Font("Segoe UI Black",36,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var sub=new Font("Segoe UI Light",34,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var small=new Font("Segoe UI",18,FontStyle.Regular,GraphicsUnit.Pixel)){
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString("LIVERPOOL",name,Brushes.White,169,88);
            g.DrawString("Software",sub,Brushes.White,170,135);
            g.DrawString(Device.ProOnly?"PS4 Pro Edition":"PS4 Graphics Edition",small,Brushes.White,173,181);
        }
    }
    void HighlightOption(Control c,string title,string text){
        c.MouseEnter+=delegate{previewTitle.Text=title;previewCaption.Text=text;};
        c.MouseLeave+=delegate{if(global.SelectedIndex<0)return;
            previewTitle.Text=tileNames[global.SelectedIndex];previewCaption.Text="Launch preferences for compatible Direct3D 11 games";};
    }
    void BuildGraphics(){
        var p=pages[2];
        var heading=GraphicText(p,"Global Gaming Experience",5,60,530,32,18,soft);
        heading.Font=new Font("Segoe UI Semibold",Math.Max(12,S(18)),FontStyle.Regular,GraphicsUnit.Pixel);
        viewButton=ActionButton(p,"Basic View",S(1368),S(40),S(168),delegate{advanced=!advanced;SyncSwitches();});
        viewButton.Height=S(40);viewButton.Font=Face(14);viewButton.BackColor=bg;viewButton.ForeColor=soft;
        viewButton.TextAlign=ContentAlignment.MiddleLeft;viewButton.Padding=new Padding(S(11),0,0,0);
        viewButton.FlatAppearance.BorderSize=S(2);viewButton.FlatAppearance.BorderColor=Color.FromArgb(65,65,65);
        viewButton.Paint+=delegate(object sender,PaintEventArgs e){using(var pen=new Pen(soft,2))e.Graphics.DrawLines(pen,new[]{new Point(S(134),S(17)),new Point(S(140),S(23)),new Point(S(146),S(17))});};
        var header=Block(p,8,104,1528,181);var info=Block(header,0,0,382,181);info.BackColor=Color.FromArgb(48,48,48);
        tileTitle=GraphicText(info,"",12,21,353,27,14,white);
        tileInfo=GraphicText(info,"",12,51,349,97,12,soft);tileInfo.TextAlign=ContentAlignment.TopLeft;
        int[] order={2,1,0,3,4};
        for(int i=0;i<5;i++){
            int id=order[i];
            var tile=tiles[id]=ActionButton(header,tileNames[id],S(400+i*222),S(16),S(223),delegate{global.SelectedIndex=id;});
            tile.Height=S(149);tile.Padding=new Padding(0,0,0,S(25));tile.TextAlign=ContentAlignment.BottomCenter;tile.Font=Face(18);
            tile.FlatAppearance.BorderSize=Math.Max(1,S(2));tips.SetToolTip(tile,descriptions[id]);
            tile.Paint+=delegate(object s,PaintEventArgs e){
                var snap=e.Graphics.Save();e.Graphics.TranslateTransform(tile.Width/2,S(63));e.Graphics.ScaleTransform((float)zoom,(float)zoom);
                using(var pen=new Pen(tile.ForeColor,4))Symbol(e.Graphics,pen,id);
                e.Graphics.Restore(snap);
            };
        }
        adapterName=GraphicText(p,"",5,311,1450,36,14,white);
        GraphicText(p,"Graphics Options",5,381,340,32,13,soft);
        advancedOptions=Block(p,8,437,732,424);advancedOptions.BackColor=bg;
        for(int i=0;i<6;i++){
            int j=i;
            var row=Block(advancedOptions,0,i*70,732,62);var left=Block(row,0,0,366,62);left.BackColor=raised;
            GraphicText(left,Game.Titles[i],12,0,342,62,15,white);
            var c=defaults[i]=new ComboBox();AddSelector(row,c,S(382),Math.Max(3,(S(62)-28)/2),S(330));
            c.Items.AddRange(Game.Labels[i]);c.AccessibleName=Game.Titles[i];
            c.SelectedIndexChanged+=delegate{if(!changing && global.SelectedIndex!=4){int option=defaults[j].SelectedIndex;profiles[4]=(int[])profiles[global.SelectedIndex].Clone();profiles[4][j]=option;global.SelectedIndex=4;}else SaveProfile();};
        }
        basicOptions=Block(p,8,437,732,424);basicOptions.BackColor=bg;
        ToggleRow(1,0,"Vertical sync","","Request synchronization with the display refresh rate.");
        ToggleRow(4,72,"D3D11 overlay","Show performance metrics","Request the driver overlay for compatible Direct3D 11 games.");
        ToggleRow(3,144,"Anisotropic filtering","Enhances texture clarity","Switch between 1x and 2x. Choose other levels in Advanced View.");
        ToggleRow(5,216,"Force CPU rendering","D3D11 comparison only","Use the software route for a compatible game. This does not change Windows graphics settings.");
        BuildLimit();
        var guide=ActionButton(basicOptions,"Open Gaming Advisors",0,S(363),S(210),delegate{SelectPage(8);});
        guide.Font=Face(14);guide.Height=S(43);guide.BackColor=panel;guide.ForeColor=muted;
        tips.SetToolTip(guide,"Check driver startup, game compatibility and Vulkan");
        var card=Block(p,804,437,555,429);var top=Block(card,0,0,555,76);top.BackColor=raised;
        previewTitle=GraphicText(top,"",13,0,518,76,15,white,true);
        var art=Block(card,0,76,555,312);art.Paint+=ProfileArt;
        previewCaption=GraphicText(card,"",16,390,527,38,13,soft);
        previewCaption.Font=new Font("Segoe UI Semibold",Math.Max(11,S(13)),FontStyle.Regular,GraphicsUnit.Pixel);
    }
    void ToggleRow(int index,int y,string title,string hint,string help){
        var row=Block(basicOptions,0,y,732,56);var left=Block(row,0,0,366,56);left.BackColor=raised;
        var label=GraphicText(left,title,12,hint==""?0:3,302,hint==""?56:29,14,white);
        int x=Math.Min(S(321),label.Left+TextRenderer.MeasureText(title,label.Font).Width+S(6));
        var question=ActionButton(left,"?",x,S(hint==""?16:6),S(24),delegate{Details(title,help);});
        question.Height=S(24);question.BackColor=raised;question.Font=Face(13,true);question.ForeColor=soft;question.AccessibleName=title+" help";
        question.Paint+=delegate(object s,PaintEventArgs e){e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var pen=new Pen(soft,1.5f))e.Graphics.DrawEllipse(pen,2,2,question.Width-5,question.Height-5);};
        tips.SetToolTip(question,help);
        if(hint!="")GraphicText(left,hint,12,29,340,24,12,soft);
        summaries[index]=GraphicText(row,"",380,0,273,56,14,soft);
        var sw=switches[index]=ActionButton(row,"",S(668),0,S(62),delegate{ChangeOption(index,defaults[index].SelectedIndex>=2?1:2);});
        sw.Height=S(56);sw.AccessibleName=title;sw.BackColor=panel;tips.SetToolTip(sw,help);
        foreach(var c in new Control[]{label,question,sw,summaries[index]})HighlightOption(c,title,help);
        summaries[index].Cursor=Cursors.Hand;summaries[index].Click+=delegate{sw.PerformClick();};
        sw.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform((float)zoom,(float)zoom);
            int state=defaults[index].SelectedIndex;
            using(var brush=new SolidBrush(state>=2?hot:Color.FromArgb(126,126,126))){
                g.FillRectangle(brush,22,22,19,12);g.FillEllipse(brush,16,22,12,12);g.FillEllipse(brush,35,22,12,12);
            }
            g.FillEllipse(Brushes.White,state==0?23:state>=2?31:15,20,16,16);
            if(state==0)g.DrawLine(Pens.Gray,28,28,34,28);
        };
    }
    internal void CheckProfileControls(Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
        int original=global.SelectedIndex;int[] saved=(int[])profiles[4].Clone();
        tiles[1].PerformClick();switches[1].PerformClick();
        check(global.SelectedIndex==4 && defaults[1].SelectedIndex==1 && profiles[1][1]==2 && defaults[0].SelectedIndex==6,"Basic View clones the preset before editing");
        ChangeOption(0,7);check(limit.Text=="90","Frame slider selects mapped FPS");
        viewButton.PerformClick();check(advancedOptions.Visible && !basicOptions.Visible,"Advanced View");
        tiles[2].PerformClick();defaults[2].SelectedIndex=3;
        check(global.SelectedIndex==4 && defaults[2].SelectedIndex==3 && profiles[2][2]==2,"Advanced edits leave presets intact");
        viewButton.PerformClick();profiles[4]=saved;global.SelectedIndex=original;
    }
    void BuildLimit(){
        var row=Block(basicOptions,0,274,732,56);var left=Block(row,0,0,366,56);left.BackColor=raised;
        GraphicText(left,"Frame limit (FPS)",12,0,341,56,14,white);
        limit=GraphicText(row,"",382,14,60,28,14,muted);limit.TextAlign=ContentAlignment.MiddleCenter;
        limit.BackColor=raised;limit.BorderStyle=BorderStyle.FixedSingle;
        slider=ActionButton(row,"",S(469),0,S(255),delegate{});slider.AccessibleName="Frame limit";slider.Height=S(56);slider.BackColor=panel;
        slider.FlatAppearance.MouseOverBackColor=slider.FlatAppearance.MouseDownBackColor=panel;
        HighlightOption(slider,"Frame limit","Use the arrow keys or drag to set the frame-rate target.");
        int max=Game.Values[0].Length-1;
        MouseEventHandler adjust=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Left)ChangeOption(0,Math.Max(0,Math.Min(max,(int)Math.Round((e.X-S(8))*max/(239.0*zoom)))));
        };
        slider.MouseDown+=adjust;slider.MouseMove+=adjust;
        slider.PreviewKeyDown+=delegate(object sender,PreviewKeyDownEventArgs e){if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right)e.IsInputKey=true;};
        slider.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right){ChangeOption(0,Math.Max(0,Math.Min(max,defaults[0].SelectedIndex+(e.KeyCode==Keys.Left?-1:1))));e.Handled=true;}
        };
        slider.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;g.ScaleTransform((float)zoom,(float)zoom);int x=239*Math.Max(0,defaults[0].SelectedIndex)/max;
            using(var fill=new SolidBrush(hot)){g.FillRectangle(Brushes.DimGray,8,26,239,4);g.FillRectangle(fill,8,26,x,4);g.FillRectangle(Brushes.White,2+x,18,12,20);}
        };
    }
}
