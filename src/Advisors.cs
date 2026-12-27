using System;
using System.Drawing;
using System.Windows.Forms;

partial class Dashboard {
    readonly Label[] stageNotes=new Label[4],advice=new Label[3];
    readonly Panel[] milestones=new Panel[4];
    Label advisorSummary,assist;
    TextBox findSetting;
    ListBox matches;
    // Map settings and common failure terms to a working destination.
    static readonly string[] topics={"Overview   /   Stage 0 / 8","Games   /   Check game","Graphics   /   Global profile",
        "Performance   /   Metrics","Cooling   /   Fan response","Driver health   /   Save report","Display   /   Shader cache",
        "Graphics tests   /   Start","Advisors   /   Startup","CPU   /   Scheduling"};
    static readonly string[] keywords={"install update request reset","library launch geometry dash cpu opengl software","settings fps cap vsync sync queue latency filtering",
        "hud overlay capture frame time csv","temperature apu","diagnostics export zip system","refresh resolution hz monitor",
        "opengl wgl vulkan direct3d d3d11 d3d12 dxgi warp diagnostics","wddm acceleration proof advisor",
        "jaguar cpu priority affinity logical cores scheduling l2 cache threads processor"};
    static bool MatchTopic(int i,string query){
        return topics[i].IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 || keywords[i].IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
    }
    void MatchSettings(){
        string query=findSetting.Text.Trim();
        matches.BeginUpdate();matches.Items.Clear();
        // Prefer page titles to keyword matches, e.g. CPU over CPU OpenGL.
        for(int pass=0;pass<2;pass++)for(int i=0;i<topics.Length;i++){
            bool title=topics[i].StartsWith(query,StringComparison.OrdinalIgnoreCase);
            if((pass==0)==title && MatchTopic(i,query))matches.Items.Add(topics[i]);
        }
        if(matches.Items.Count==0)matches.Items.Add("No matching settings");
        matches.SelectedIndex=0;matches.EndUpdate();
        matches.SetBounds(upper.Left+findSetting.Parent.Left+findSetting.Parent.Width-S(287),upper.Bottom,S(287),matches.ItemHeight*Math.Min(7,matches.Items.Count)+2);
        matches.Visible=true;matches.BringToFront();
    }
    void GoToSetting(){
        int n=Array.IndexOf(topics,matches.SelectedItem as string);if(n<0)return;
        matches.Hide();SelectPage(n);tabs[n].Focus();
    }
    void BuildSearch(){
        var box=Block(upper,1142,10,170,36);box.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        box.Paint+=delegate(object sender,PaintEventArgs e){using(var pen=new Pen(findSetting.Focused?hot:Color.FromArgb(65,65,65),S(2)))e.Graphics.DrawRectangle(pen,1,1,box.Width-2,box.Height-2);};
        findSetting=new TextBox{BorderStyle=BorderStyle.None,BackColor=panel,ForeColor=muted,Font=Face(13),Text="Graphics Settings",AccessibleName="Search settings",MaxLength=64};
        box.Controls.Add(findSetting);findSetting.SetBounds(S(14),(box.Height-findSetting.PreferredHeight)/2,box.Width-S(26),findSetting.PreferredHeight);
        tips.SetToolTip(findSetting,"Search settings (Ctrl+K)");
        matches=new ListBox{BackColor=raised,ForeColor=white,Font=Face(15),BorderStyle=BorderStyle.FixedSingle,IntegralHeight=false,Visible=false,TabStop=false,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=S(40)};
        Controls.Add(matches);
        matches.DrawItem+=delegate(object sender,DrawItemEventArgs e){
            if(e.Index<0 || e.Index>=matches.Items.Count)return;
            using(var b=new SolidBrush(e.Index==matches.SelectedIndex?hot:raised))e.Graphics.FillRectangle(b,e.Bounds);
            TextRenderer.DrawText(e.Graphics,(string)matches.Items[e.Index],matches.Font,Rectangle.Inflate(e.Bounds,-S(10),0),white,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        };
        findSetting.Enter+=delegate{findSetting.ForeColor=white;findSetting.Clear();MatchSettings();box.Invalidate();};
        findSetting.TextChanged+=delegate{if(findSetting.Focused)MatchSettings();};
        EventHandler leave=delegate{if(!IsHandleCreated || IsDisposed)return;BeginInvoke((Action)delegate{
            if(IsDisposed || findSetting.Focused || matches.Focused)return;
            matches.Hide();findSetting.Text="Graphics Settings";findSetting.ForeColor=muted;box.Invalidate();
        });};
        findSetting.Leave+=leave;matches.Leave+=leave;
        matches.MouseClick+=delegate(object sender,MouseEventArgs e){if(matches.IndexFromPoint(e.Location)>=0)GoToSetting();};
        KeyEventHandler keys=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Enter)GoToSetting();
            else if(e.KeyCode==Keys.Escape)tabs[page].Focus();
            else if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Up)matches.SelectedIndex=Math.Max(0,Math.Min(matches.Items.Count-1,matches.SelectedIndex+(e.KeyCode==Keys.Up?-1:1)));
            else return;
            e.SuppressKeyPress=true;
        };
        findSetting.KeyDown+=keys;matches.KeyDown+=keys;
        KeyPreview=true;KeyDown+=delegate(object sender,KeyEventArgs e){if(e.Control && e.KeyCode==Keys.K){findSetting.Focus();findSetting.SelectAll();e.SuppressKeyPress=true;}};
        Deactivate+=delegate{if(matches.Visible){matches.Hide();tabs[page].Focus();}};
    }
    void BuildAdvisors(){
        var p=pages[8];
        Caption(p,"Gaming Advisors",0,0,458,41,16,white,true);
        ActionButton(p,"Refresh",656,3,139,RefreshDevice);
        ActionButton(p,"Graphics tests",808,3,152,delegate{SelectPage(7);},true);
        advisorSummary=Caption(p,"",1,44,950,27,10,muted);
        string[] labels={"Display driver","Stage 8 request","Live WDDM","Direct3D 11"};
        for(int i=0;i<4;i++){
            var tile=Card(p,i*242,87,234,92);
            Caption(tile,labels[i],13,8,212,27,10,muted);
            stageNotes[i]=Caption(tile,"",12,36,214,39,13,white,true);
            milestones[i]=Card(tile,0,89,234,3);
        }
        string[] names={"Driver startup","Game compatibility","Vulkan Runtime"};
        string[] actions={"Open Home","Game library","Save report"};
        for(int i=0;i<3;i++){
            int item=i;
            var row=Card(p,0,195+115*i,960,109);var title=Card(row,0,0,217,109);title.BackColor=raised;
            Caption(title,names[i],15,6,196,96,11,white,true);
            advice[i]=Caption(row,"",235,4,534,98,10,muted);
            ActionButton(row,actions[i],790,37,151,delegate{if(item==2)Report();else SelectPage(item);});
        }
    }
    bool Passed(int i){
        string record=outcomes[i];
        if(record==null)return false;
        int split=record.IndexOf("    ",StringComparison.Ordinal);
        return split>=0 && ProbeSucceeded(i,record.Substring(split+4));
    }
    void UpdateAdvisors(){
        if(dev==null || advisorSummary==null)return;
        bool wddm=(live.Caps&4)!=0;
        advisorSummary.Text=dev.BootStatus(live.Caps,live.Power);
        bool requested=dev.Wddm && dev.Stage=="8";
        bool queued=requested && dev.SecondRestartReady;
        bool pending=requested && dev.QueuePending && dev.CurrentEngine;
        string progress=!requested?"Off":wddm?"Active":queued?"Queued":dev.AttemptHeld?"Guarded":
            dev.FirstRestartReady?"Restart needed":pending?"Pending":"Unconfirmed";
        string[] lines={dev.Bound?dev.Service:"Unconfirmed",progress,
            wddm?"Full WDDM":(live.Caps&1)!=0 || (dev.CurrentStart && dev.StartLevel==0)?"Display only":"Unconfirmed",
            Passed(2)?"Passed":outcomes[2]==null?"Untested":"Check results"};
        bool[] ok={dev.Bound,wddm || queued,wddm,Passed(2)};
        for(int i=0;i<4;i++){stageNotes[i].Text=lines[i];milestones[i].BackColor=ok[i]?hot:control;}
        string next=dev.StartupAdvice(live.Caps,live.Power);
        advice[0].Text=next!=""?next:dev.Reason!=""?dev.Reason:"Use Home to review your driver options.";
        advice[1].Text=!wddm?"Confirm live Stage 8 before testing a GPU game. WARP and CPU OpenGL only verify software rendering.":
            outcomes[0]!=null && !Passed(0)?"Open the OpenGL test result. In Games > Check game, undo any local CPU OpenGL override and run the GPU test again.":
            "Run the GPU tests for the game's graphics API. Check game shows detected libraries and recent crash details.";
        advice[2].Text=!System.IO.File.Exists(System.IO.Path.Combine(Environment.SystemDirectory,"vulkan-1.dll"))?
            "No system loader found. Profiled x64 games may use the bundled loader. Install the official runtime for wider support. Run the Vulkan GPU test.":
            "The system loader is present. Run the Vulkan test to check device discovery and the GPU transfer. Open the result for details.";
    }
    internal void CheckNavigation(Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
        check(topics.Length==pages.Length && keywords.Length==pages.Length && MatchTopic(9,"affinity") && MatchTopic(9,"L2"),"Find CPU scheduling and cache settings");
        check(MatchTopic(7,"WGL") && MatchTopic(1,"Geometry Dash") && !MatchTopic(3,"wgl"),"Find graphics and game tools");
        SelectPage(8);check(advice[0].Text.Length>0 && stageNotes[3].Text=="Untested","Advisors require evidence before claiming Direct3D");
        Jump(-1);check(page==7,"Back to graphics tests");Jump(1);check(page==8,"Forward to advisors");
    }
}
