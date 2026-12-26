using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

partial class Dashboard {
    static readonly string[] apiNames={"OpenGL","Vulkan","Direct3D 11","D3D11 WARP"};
    static readonly string[] apiCodes={"gl","vk","dx","warp"};
    readonly string[] outcomes=new string[4];
    readonly Label[] apiResults=new Label[4];
    readonly Button[] testButtons=new Button[5];
    Label gameOutcome;
    bool probing;
    int deviceGeneration;
    void ClearTests(){
        deviceGeneration++;
        for(int i=0;i<outcomes.Length;i++){outcomes[i]=null;apiResults[i].Text="Not tested";apiResults[i].ForeColor=muted;}
    }
    void UpdateTestSummary(){
        gameOutcome.Text=lastGame==""?"No game started this session. Use Games > Clean launch to test without your saved options.":lastGame;
    }
    void BuildTests(){
        var p=pages[7];
        Caption(p,"Graphics tests",0,0,300,44,16,white,true);
        testButtons[4]=ActionButton(p,"Run all tests",631,5,153,delegate{Probe(4);},true);
        ActionButton(p,"Save report",796,5,164,Report);
        Caption(p,"64-bit tests run in separate processes. Only a PS4 hardware result indicates acceleration. WARP uses the CPU.",1,45,954,25,9,muted);
        string[] details={"GLSL draw and swap","Buffer readback","Windowed presentation","Software comparison"};
        for(int i=0;i<apiNames.Length;i++){
            int id=i;
            var line=Card(p,0,82+87*i,960,79);
            var title=Card(line,0,0,187,79);title.BackColor=raised;
            Caption(title,apiNames[i],14,9,168,30,11,white,true);
            Caption(title,details[i],14,38,171,29,9,muted);
            apiResults[i]=Caption(line,"",201,3,635,73,9,muted);
            testButtons[i]=ActionButton(line,"Run",848,22,95,delegate{Probe(id);});
        }
        var summary=Card(p,0,434,960,100);
        Caption(summary,"Last launch",14,5,450,27,10,white,true);
        gameOutcome=Caption(summary,"",14,30,926,66,9,muted);
        UpdateTestSummary();
    }
    async void Probe(int target){
        if(active!=null || probing || drawing || installing){notice.Text="Finish the game, installation or current test first.";return;}
        int generation=deviceGeneration;
        probing=true;LaunchState();
        foreach(var b in testButtons)b.Enabled=false;
        try{
            for(int i=0;i<apiNames.Length;i++){
                if(target!=4 && target!=i)continue;
                notice.Text="Testing "+apiNames[i]+" in a separate process...";
                apiResults[i].Text="Running...";apiResults[i].ForeColor=white;
                string command=apiCodes[i],value;
                try{value=await Task.Run(()=>GlProbe.RunChild(command));}
                catch(Exception ex){value="Probe unavailable ("+ex.GetType().Name+")";}
                if(IsDisposed || Disposing || generation!=deviceGeneration)return;
                outcomes[i]=DateTime.UtcNow.ToString("u")+"    "+value;
                apiResults[i].Text=value;
                bool passed=value.StartsWith("Passed") || value.StartsWith("Pixel readback");
                apiResults[i].ForeColor=passed?white:Color.Salmon;
                if(value.StartsWith("Timeout")){
                    notice.Text="Timed out. Further tests stopped. Save the report and check driver health.";return;
                }
            }
            notice.Text="Tests finished. Save report includes results, game exit details and driver health.";
        }finally{
            probing=false;
            if(!IsDisposed && !Disposing){foreach(var b in testButtons)b.Enabled=true;LaunchState();}
        }
    }
}
