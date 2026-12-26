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
        "Target 60 FPS with vertical sync and a two-frame queue.",
        "Request uncapped frames with vertical sync off.",
        "Request a one-frame queue with no frame cap or vertical sync.",
        "Set your own launch options. Inherit keeps the driver default."};
    Label adapterName,tileInfo,tileTitle,previewTitle;
    void UpdateTiles(){
        int selected=global.SelectedIndex;
        tileTitle.Text=previewTitle.Text=tileNames[selected];tileInfo.Text=descriptions[selected];
        for(int i=0;i<tiles.Length;i++){
            var t=tiles[i];bool on=i==selected;
            t.BackColor=on?hot:panel;t.ForeColor=on?white:muted;
            t.FlatAppearance.BorderColor=on?red:control;t.FlatAppearance.MouseOverBackColor=on?hot:raised;
            t.AccessibleDescription=on?"Selected":descriptions[i];t.Invalidate();
        }
    }
    void SyncSwitches(){
        for(int i=0;i<defaults.Length;i++){
            var c=defaults[i];var sw=switches[i];
            summaries[i].Text=c.Text;
            // A manually painted readout keeps a preset legible without a white disabled drop-down.
            c.Visible=c.Enabled && sw==null;summaries[i].Visible=!c.Visible;
            if(sw==null)continue;
            sw.Enabled=c.Enabled;sw.AccessibleDescription=c.Text;sw.Invalidate();
        }
    }
    static void Symbol(Graphics g,Pen p,int i){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        switch(i){
            case 0:
                g.DrawRectangle(p,-10,-12,20,26);g.DrawLine(p,-4,-16,4,-16);g.FillRectangle(p.Brush,-6,-2,12,12);break;
            case 1:
                g.DrawEllipse(p,-14,-14,28,28);g.DrawLines(p,new[]{new Point(-7,0),new Point(-2,5),new Point(8,-5)});break;
            case 2:
                g.FillPolygon(p.Brush,new[]{new Point(-5,-16),new Point(10,-16),new Point(1,-2),new Point(10,-2),new Point(-9,16),new Point(-3,2),new Point(-11,2)});break;
            case 3:
                g.DrawEllipse(p,-11,-11,22,22);g.FillEllipse(p.Brush,-3,-3,6,6);
                for(int j=0;j<4;j++){g.DrawLine(p,0,-16,0,-8);g.RotateTransform(90);}break;
            default:
                for(int j=-1;j<=1;j++){int x=j==0?7:-7;g.DrawLine(p,-14,10*j,14,10*j);g.FillEllipse(p.Brush,x-4,10*j-4,8,8);}break;
        }
    }
    void ProfileArt(object sender,PaintEventArgs e){
        var rect=((Control)sender).ClientRectangle;var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.FromArgb(6,5,6));
        int h=rect.Height/2,w=rect.Width;
        for(int i=-1;i<5;i++){
            int x=80+i*84;
            using(var brush=new LinearGradientBrush(new Rectangle(x-90,0,184,rect.Height),Color.FromArgb(8,7,8),Color.FromArgb(i==1?98:36,4,9),15f)){
                g.FillPolygon(brush,new[]{new Point(x-83,0),new Point(x-15,0),new Point(x+76,h),new Point(x-15,rect.Height),new Point(x-83,rect.Height),new Point(x+8,h)});
            }
        }
        using(var shadow=new LinearGradientBrush(rect,Color.FromArgb(208,0,0,0),Color.FromArgb(20,0,0,0),0f))g.FillRectangle(shadow,rect);
        using(var font=new Font("Segoe UI",23,FontStyle.Bold))using(var detail=new Font("Segoe UI",12)){
            var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g,"LIVERPOOL",font,new Rectangle(0,h-38,w,47),white,flags);
            TextRenderer.DrawText(g,"PS4   /   Graphics",detail,new Rectangle(0,h+5,w,29),white,flags);
        }
    }
    void BuildGraphics(){
        var pagePanel=pages[2];
        Caption(pagePanel,"Global Gaming Experience",0,0,470,38,11,muted,true);
        var edit=ActionButton(pagePanel,"Edit custom profile",794,1,166,delegate{global.SelectedIndex=4;});
        edit.Height=29;edit.Font=new Font("Segoe UI",9);edit.BackColor=bg;edit.FlatAppearance.BorderSize=1;edit.FlatAppearance.BorderColor=control;
        var header=Card(pagePanel,0,40,960,118);
        var info=Card(header,0,0,238,118);info.BackColor=Color.FromArgb(48,48,48);
        tileTitle=Caption(info,"",13,12,214,26,10,white,true);
        tileInfo=Caption(info,"",13,38,215,63,9,muted);
        for(int i=0;i<5;i++){
            int id=i;
            var tile=tiles[i]=ActionButton(header,tileNames[i],249+i*140,10,140,delegate{global.SelectedIndex=id;});
            tile.Height=98;tile.Padding=new Padding(0,0,0,11);tile.TextAlign=ContentAlignment.BottomCenter;tile.Font=new Font("Segoe UI",10);
            tile.FlatAppearance.BorderSize=1;
            tile.Paint+=delegate(object s,PaintEventArgs e){
                var snap=e.Graphics.Save();e.Graphics.TranslateTransform(tile.Width/2,37);
                using(var pen=new Pen(tile.ForeColor,3))Symbol(e.Graphics,pen,id);
                e.Graphics.Restore(snap);
            };
        }
        adapterName=Caption(pagePanel,"",0,169,944,25,10,white);
        Caption(pagePanel,"Graphics options",0,199,240,23,9,muted,true);
        string[] hints={"Limit the frame rate","Match display refresh","Limit frames in flight","Improve texture clarity","Show a performance HUD","Select the renderer"};
        for(int i=0;i<6;i++){
            int id=i;
            var row=Card(pagePanel,0,231+52*i,474,44);
            var left=Card(row,0,0,238,44);left.BackColor=raised;
            Caption(left,Game.Titles[i],13,2,215,20,9,white,true);
            Caption(left,hints[i],13,21,215,20,8,muted);
            summaries[i]=Caption(row,"",250,4,155,36,9,muted);
            var c=defaults[i]=new ComboBox();AddSelector(row,c,250,8,211);c.Items.AddRange(Game.Labels[i]);
            c.AccessibleName=Game.Titles[i];c.SelectedIndexChanged+=delegate{SaveProfile();};
            if(i!=1 && i!=4)continue;
            var sw=switches[i]=ActionButton(row,"",405,5,55,delegate{c.SelectedIndex=(c.SelectedIndex+1)%3;});
            sw.AccessibleName=Game.Titles[i]+" - Inherit, Off, On";sw.BackColor=panel;
            sw.Paint+=delegate(object sender,PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var brush=new SolidBrush(c.SelectedIndex==2?hot:Color.FromArgb(104,104,104))){
                    g.FillRectangle(brush,16,11,21,12);g.FillEllipse(brush,10,11,12,12);g.FillEllipse(brush,31,11,12,12);
                }
                g.FillEllipse(Brushes.White,c.SelectedIndex==0?19:c.SelectedIndex==2?29:9,9,16,16);
            };
        }
        var previewCard=Card(pagePanel,512,231,372,304);
        var top=Card(previewCard,0,0,372,46);top.BackColor=raised;
        previewTitle=Caption(top,"",15,3,345,40,10,white,true);
        var art=Card(previewCard,0,46,372,179);art.Paint+=ProfileArt;
        Caption(previewCard,"These are launch requests for compatible D3D11 games. Per-game options take priority.",14,227,344,72,9,muted);
    }
}
