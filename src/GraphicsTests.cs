using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

partial class Dashboard {
    // GPU probes occupy the first five slots. Direct3D 9 uses its own HAL
    // draw and readback test. D3D11 and WARP cannot validate that route.
    const int HardwareTests=5,WarpTest=5,CpuGlTest=6;
    static readonly string[] apiNames={"OpenGL","Vulkan","Direct3D 11","Direct3D 12","Direct3D 9","D3D11 WARP","CPU OpenGL"};
    static readonly string[] apiCodes={"gl","vk","dx","dx12","dx9","warp","gl-soft"};
    readonly string[] outcomes=new string[apiNames.Length],wowOutcomes=new string[HardwareTests];
    internal static bool WowTestAvailable(int i){return i>=0 && i<HardwareTests && i!=3;}
    readonly bool[] showingWow=new bool[apiNames.Length];
    Button runWow;
    string ProbeDetails(int i){
        var x64=outcomes[i];var x86=WowTestAvailable(i)?wowOutcomes[i]:null;
        if(x64==null && x86==null)return apiResults[i].Text;
        return (x64==null?"":"x64    "+x64)+(x86==null?"":(x64==null?"":"\n\n")+"x86    "+x86);
    }
    readonly Label[] apiResults=new Label[apiNames.Length];
    readonly Button[] testButtons=new Button[apiNames.Length+1];
    Label gameOutcome,bootLabel;
    string inventory="";
    bool probing;
    int deviceGeneration;
    void ClearTests(){
        deviceGeneration++;inventory="";Array.Clear(wowOutcomes,0,wowOutcomes.Length);Array.Clear(showingWow,0,showingWow.Length);
        for(int i=0;i<outcomes.Length;i++){outcomes[i]=null;apiResults[i].Text="Not tested";apiResults[i].ForeColor=muted;}
    }
    void UpdateBootLabels(){
        string current=dev.BootStatus(live.Caps,live.Power);
        bootLabel.Text=current;
        if(page==8)UpdateAdvisors();
        string next=dev.StartupAdvice(live.Caps,live.Power);
        assist.Text=next!=""?next:"Select a result for details. WARP and CPU OpenGL use software rendering.";
        if(dev.Wddm && dev.Bound){
            status.Text="1002:"+dev.Id+"    /    "+current;
            if(dev.Stage=="8" && next.Length!=0)result.Text=next;
        }
    }
    void UpdateTestSummary(){
        gameOutcome.Text=lastGame==""?"Use Games > Check game for recent errors or Clean launch to skip saved options.":lastGame;
    }
    void Details(string title,string text){
        using(var dialog=new Form{Text=title,ClientSize=new Size(660,310),BackColor=bg,StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
            dialog.Controls.Add(new TextBox{Text=text.Replace("\r\n","\n").Replace("\n",Environment.NewLine),Bounds=new Rectangle(16,16,628,226),ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Font=new Font("Segoe UI",10),ForeColor=white,BackColor=panel,BorderStyle=BorderStyle.None});
            dialog.CancelButton=ActionButton(dialog,"Close",518,257,123,delegate{dialog.Close();},true);
            dialog.ShowDialog(this);
        }
    }
    void BuildTests(){
        var p=pages[7];
        Caption(p,"Graphics tests",0,0,190,42,16,white,true);
        runWow=ActionButton(p,"Run x86",199,4,112,delegate{Probe(-2);});
        tips.SetToolTip(runWow,"Run the 32-bit OpenGL, Vulkan, D3D11 and D3D9 tests. Select a result to compare x86 and x64. D3D12 is x64 only.");
        ActionButton(p,"Advisors",324,4,136,delegate{SelectPage(8);});
        ActionButton(p,"Startup details",472,4,146,delegate{Details("Startup details",bootLabel.Text+"\n"+dev.PnpStatus+"\n\n"+dev.StartupAdvice(live.Caps,live.Power)+"\n"+dev.StageState+"\n"+dev.StartReport+"\n"+dev.EngineReport+"\n"+dev.Components+"\n"+dev.RecoveryReport+"\n"+DriverReport()+"\n"+inventory);});
        testButtons[apiNames.Length]=ActionButton(p,"Run GPU tests",631,4,153,delegate{Probe(-1);},true);
        ActionButton(p,"Save report",796,4,164,Report);
        bootLabel=Caption(p,"",1,41,954,25,10,white);
        assist=Caption(p,"",1,65,954,22,9,muted);
        string[] details={"Installed WGL / GLSL","Draw + 4 presents","Draw + 12 presents","Draw + readback","HAL draw + 4 presents","CPU comparison","Bundled softpipe"};
        for(int i=0;i<apiNames.Length;i++){
            int id=i;
            var line=Card(p,0,92+50*i,960,45);
            var title=Card(line,0,0,166,45);title.BackColor=raised;
            Caption(title,apiNames[i],12,0,151,24,11,white,true);
            Caption(title,details[i],12,23,151,21,9,muted);
            var l=apiResults[i]=Caption(line,"",184,1,647,43,9,muted);
            var accent=Card(line,166,0,3,45);
            l.TextChanged+=delegate{accent.BackColor=l.Text=="Running..."?hot:(showingWow[id]?wowOutcomes[id]:outcomes[id])==null?control:Passed(id,showingWow[id])?Color.FromArgb(83,188,151):Color.Salmon;};
            l.Cursor=Cursors.Hand;l.Click+=delegate{Details(apiNames[id],ProbeDetails(id));};
            testButtons[i]=ActionButton(line,"Run",848,5,95,delegate{Probe(id);});
        }
        var summary=Card(p,0,453,960,81);
        Caption(summary,"Last launch",14,2,450,26,10,white,true);
        gameOutcome=Caption(summary,"",14,26,926,50,9,muted);
        gameOutcome.Cursor=Cursors.Hand;gameOutcome.Click+=delegate{Details("Last launch",gameOutcome.Text);};
        UpdateTestSummary();
    }
    internal static string BriefResult(int id,string value){
        if(id==0 && value.Contains("GDI Generic"))return "Windows supplied GDI Generic (CPU OpenGL). Check Stage 8 and the PS4 OpenGL driver in Startup details.";
        if(id==1 && value.Contains("vkEnumeratePhysicalDevices") && value.Contains("-3"))return "Vulkan loaded, but device discovery failed (-3). Check live WDDM and the Vulkan driver.";
        if(id==2 && value.Contains("only software"))return "Only software adapters were found. Open Advisors to check the PS4 driver startup.";
        return value;
    }
    static async Task<string> RunDiagnostic(string command,System.Diagnostics.ProcessStartInfo game=null,bool wow=false){
        try{return await Task.Run(()=>GlProbe.RunChild(command,game,wow));}
        catch(Exception ex){return "Probe unavailable ("+ex.GetType().Name+")";}
    }
    void SetTesting(bool value){
        probing=value;
        if(IsDisposed || Disposing)return;
        foreach(var b in testButtons)b.Enabled=!value;
        runWow.Enabled=!value;
        LaunchState();arm.Enabled=!value && !installing && Install.StageTarget(dev,true);
        reset.Enabled=!value && !installing && Install.StageTarget(dev,false) && !dev.ResetPending;
        if(!value){
            foreach(var label in apiResults)if(label.Text=="Waiting" || label.Text=="Running...")label.Text="Skipped";
            if(page==8)UpdateAdvisors();
        }
    }
    static bool ProbeSucceeded(int i,string value){
        if(i==0)return value.StartsWith("Pixel readback and swap calls passed",StringComparison.Ordinal) && value.Contains("PS4 ICD loaded True") && value.Contains("WGL presentation confirmed.");
        if(!value.StartsWith("Passed    ",StringComparison.Ordinal))return false;
        if(i==1)return value.Contains("GPU readback passed") && value.Contains("4 draws and presents / 230400 pixels verified");
        if(i==2)return value.Contains("D3D11 via DXVK + RADV") && value.Contains("1843200 pixels") && value.Contains("accepted 12 presents");
        if(i==3)return value.Contains("D3D12 via VKD3D + RADV") && value.Contains("230400 pixels verified");
        if(i==4)return value.Contains("PS4 D3D9 HAL") && value.Contains("230400 pixels verified") && value.Contains("accepted 4 presents");
        return i>=HardwareTests && i<apiNames.Length;
    }
    // Launch preflight uses exactly the same isolated tests as this page. A
    // previous pass, CPU comparison or free-form diagnostic text never suffices.
    async Task<string> ProbeOne(int i,int generation,System.Diagnostics.ProcessStartInfo game=null,bool wow=false){
        if(wow && !WowTestAvailable(i))throw new InvalidOperationException("This 32-bit API is unavailable.");
        string arch=wow?"x86":"x64";
        notice.Text="Testing "+arch+" "+apiNames[i]+" in a separate process...";
        showingWow[i]=wow;
        var records=wow?wowOutcomes:outcomes;
        records[i]=null;apiResults[i].Text="Running...";apiResults[i].ForeColor=white;
        if(game==null && i<HardwareTests){
            var test=new Game{Exe=Application.ExecutablePath};
            test.Options[5]=1; // never turn a hardware test into a CPU comparison
            game=test.BuildInfo(profiles[global.SelectedIndex],ApiSettings);
        }
        string value=await RunDiagnostic(apiCodes[i],game,wow);
        if(IsDisposed || Disposing || generation!=deviceGeneration)return null;
        records[i]=DateTime.UtcNow.ToString("u")+"    "+value;
        apiResults[i].Text=arch+"    "+BriefResult(i,value);
        apiResults[i].ForeColor=ProbeSucceeded(i,value)?white:Color.Salmon;
        return value;
    }
    async void Probe(int target){
        if(active!=null || probing || drawing || installing){notice.Text="Finish the game, installation or current test first.";return;}
        try{RefreshDevice();}catch(Exception e){Error(e);return;}
        int generation=deviceGeneration;
        SetTesting(true);
        try{
            bool wow=target==-2;
            int tests=wow?wowOutcomes.Length:target<0?HardwareTests:apiNames.Length;
            if(target<0){
                for(int n=0;n<tests;n++){
                    if(wow && !WowTestAvailable(n))continue;
                    showingWow[n]=wow;(wow?wowOutcomes:outcomes)[n]=null;apiResults[n].Text="Waiting";apiResults[n].ForeColor=muted;
                }
                notice.Text="Reading DXGI and kernel adapter state...";
                string value=await RunDiagnostic("inventory");
                if(IsDisposed || Disposing || generation!=deviceGeneration)return;
                inventory=value;
                if(inventory.StartsWith("Timeout")){notice.Text="Adapter query timed out. Save a report before retrying.";return;}
            }
            for(int i=0;i<tests;i++){
                if(target>=0 && target!=i)continue;
                if(wow && !WowTestAvailable(i))continue;
                string value=await ProbeOne(i,generation,null,wow);
                if(value==null)return;
                if(value.StartsWith("Timeout")){
                    notice.Text="Timed out. Further tests stopped. Save the report and check driver health.";return;
                }
            }
            notice.Text="Tests finished. Save report includes results, game exit details and driver health.";
        }catch(Exception e){if(!IsDisposed)Error(e);}finally{
            SetTesting(false);
        }
    }
}
