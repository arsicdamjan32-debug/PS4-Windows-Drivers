using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

// A profile affects only our child processes. Older game records simply omit
// this array. The original six option indices never change during migration.
internal static class RenderOptions {
    internal const int Count=7;
    static readonly int[] fps={0,0,24,30,40,45,48,50,60,72,75,90,100,120,144,165,180,200,240};
    static readonly string[] rateLabels=Array.ConvertAll(fps,x=>x+" FPS");
    internal static readonly string[] Title={"OpenGL frame cap","OpenGL swap interval","OpenGL queue","OpenGL MSAA","OpenGL presentation","Vulkan frame cap","Vulkan presentation"};
    internal static readonly string[] Help={
        "Use the shared frame cap or set a separate OpenGL target. The driver combines this deadline with the swap interval.",
        "Let the game choose, request immediate swaps, or wait one to four refresh periods. A Windows default of 1 Hz uses a 60 Hz estimate.",
        "Choose one to three queued frames. Shorter queues reduce buffering. Longer queues may improve throughput.",
        "Overrides the pixel formats advertised by the PS4 OpenGL driver. Some games cannot create a context with forced MSAA. Try Application first.",
        "GPU bridge only stops CPU presentation copies. Auto permits fallback. GDI uses a CPU copy after GPU rendering for compatibility.",
        "Limit each native Vulkan swap chain separately. D3D11 and D3D12 use the DirectX profile instead.",
        "GPU bridge only requires a compatible GPU window. Auto allows a GDI copy if necessary. GDI copy forces that compatibility path."};
    internal static readonly string[][] Labels={rateLabels,new[]{"Follow vertical sync","Application","Immediate","1 refresh","2 refreshes","3 refreshes","4 refreshes"},
        new[]{"Follow frame queue","Driver default","1 frame","2 frames","3 frames"},new[]{"Application","Application","4x","8x"},
        new[]{"Follow graphics route","Auto","GPU bridge only","GDI copy"},rateLabels,new[]{"Follow graphics route","Auto","GPU bridge only","GDI copy"}};
    static RenderOptions(){rateLabels[0]="Follow frame cap";rateLabels[1]="Uncapped";}
    internal static readonly string[] Keys={"PS4_GL_REQUIRE_GPU","PS4_GL_QUEUE","PS4_GL_FPS","WGL_SWAP_INTERVAL","WGL_FORCE_MSAA",
        "PS4_GL_GDI","PS4_GL_BRIDGE_ONLY","PS4_WSI_BRIDGE","PS4_WSI_FPS"};
    internal static void Validate(int[] a){
        if(a==null || a.Length!=Count)throw new InvalidDataException("Incomplete OpenGL or Vulkan profile.");
        for(int i=0;i<Count;i++)if(a[i]<0 || a[i]>=Labels[i].Length)throw new InvalidDataException("Invalid "+Title[i]+" option.");
    }
    internal static void Clean(ProcessStartInfo info){
        info.EnvironmentVariables.Remove(PresentChannel.Variable);
        foreach(string name in Game.Names)info.EnvironmentVariables.Remove("AMDGPU_WDDM_"+name);
        foreach(string key in Keys)info.EnvironmentVariables.Remove(key);
        Game.ConfigureGl(info,false);
    }
    // The preflight must use the same driver knobs, without inheriting the
    // game's working directory, arguments, DLL search path or unrelated state.
    internal static void CopyToProbe(ProcessStartInfo game,ProcessStartInfo probe){
        foreach(string key in Keys)CopyKey(game,probe,key);
        foreach(string name in Game.Names)CopyKey(game,probe,"AMDGPU_WDDM_"+name);
        CopyKey(game,probe,"GALLIUM_DRIVER");
    }
    static void CopyKey(ProcessStartInfo game,ProcessStartInfo probe,string key){
        string v=game.EnvironmentVariables[key];
        if(v==null)probe.EnvironmentVariables.Remove(key);else probe.EnvironmentVariables[key]=v;
    }
    internal static void Apply(ProcessStartInfo info,int[] shared,int[] game,int[] defaults){
        Validate(game);if(defaults!=null)Validate(defaults);
        var selected=(int[])game.Clone();
        if(defaults!=null)for(int i=0;i<Count;i++)if(selected[i]==0)selected[i]=defaults[i];
        bool gpu=shared[5]==0;
        if(gpu)Game.ConfigureGl(info,true);
        var env=info.EnvironmentVariables;
        int gl=selected[0]==0?shared[0]:fps[selected[0]],vk=selected[5]==0?shared[0]:fps[selected[5]];
        int swap=selected[1]==0?shared[1]:selected[1]-2,queue=selected[2]==0?shared[2]:selected[2]-1;
        if(gl>0)env["PS4_GL_FPS"]=gl.ToString(CultureInfo.InvariantCulture);
        if(vk>0)env["PS4_WSI_FPS"]=vk.ToString(CultureInfo.InvariantCulture);
        if(swap>=0)env["WGL_SWAP_INTERVAL"]=swap.ToString(CultureInfo.InvariantCulture);
        if(queue>0)env["PS4_GL_QUEUE"]=queue.ToString(CultureInfo.InvariantCulture);
        if(selected[3]>=2)env["WGL_FORCE_MSAA"]=selected[3]==2?"4":"8";
        int glCopy=selected[4]==0 && gpu?2:selected[4],vkCopy=selected[6]==0 && gpu?2:selected[6];
        if(glCopy==2)env["PS4_GL_BRIDGE_ONLY"]="1";
        if(glCopy==3)env["PS4_GL_GDI"]="1";
        if(vkCopy!=0)env["PS4_WSI_BRIDGE"]=vkCopy==2?"only":vkCopy==3?"0":"auto";
    }
    internal static string Describe(ProcessStartInfo info){
        var e=info.EnvironmentVariables;
        return "GL  "+(e["PS4_GL_FPS"]??"no cap")+" / interval "+(e["WGL_SWAP_INTERVAL"]??"app")+" / queue "+(e["PS4_GL_QUEUE"]??"auto")+
            " / MSAA "+(e["WGL_FORCE_MSAA"]??"app")+" / "+(e["PS4_GL_GDI"]=="1"?"GDI":e["PS4_GL_BRIDGE_ONLY"]=="1"?"GPU only":"auto")+
            "     Vulkan  "+(e["PS4_WSI_FPS"]??"no cap")+" / "+(e["PS4_WSI_BRIDGE"]=="only"?"GPU only":e["PS4_WSI_BRIDGE"]=="0"?"GDI":"auto");
    }
    internal static int[] Parse(string[] parts){
        if(parts.Length!=7 && parts.Length!=7+Count)throw new InvalidDataException("Invalid graphics defaults.");
        var parsed=new int[Count];
        for(int i=7;i<parts.Length;i++)parsed[i-7]=Int32.Parse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture);
        Validate(parsed);return parsed;
    }
}

partial class Dashboard {
    readonly ComboBox[] apiDefaults=new ComboBox[RenderOptions.Count];
    int[] apiCustom=new int[RenderOptions.Count];
    readonly int[] apiBase=new int[RenderOptions.Count];
    int[] ApiSettings {get{return global.SelectedIndex==4?apiCustom:apiBase;}}
    Panel apiOptions,profilePreview;Label apiHeading,gameGraphics;Button editApi;
    void CopyPreset(){
        profiles[4]=(int[])profiles[global.SelectedIndex].Clone();
        apiCustom=(int[])ApiSettings.Clone();
    }
    void SetRenderOption(int index,int option){
        if(changing || option<0 || global.SelectedIndex<0)return;
        if(global.SelectedIndex!=4){CopyPreset();apiCustom[index]=option;global.SelectedIndex=4;}
        else {apiCustom[index]=option;SaveProfile();}
    }
    void UpdateGameGraphics(){
        if(gameGraphics==null || global.SelectedIndex<0)return;
        var game=Selected;
        editApi.Enabled=game!=null;
        if(game==null){gameGraphics.Text="OpenGL and Vulkan follow your global profile.";return;}
        var info=game.BuildInfo(profiles[global.SelectedIndex],ApiSettings);
        gameGraphics.Text=RenderOptions.Describe(info);
        tips.SetToolTip(gameGraphics,gameGraphics.Text);
    }
    static string[] RenderLabels(int i,bool perGame){
        string[] labels=(string[])RenderOptions.Labels[i].Clone();
        if(perGame)labels[0]="Inherit";
        else if(i==3)labels[0]="Driver default";
        return labels;
    }
    void BuildApiOptions(Control p){
        apiHeading=GraphicText(p,"OpenGL and Vulkan",804,381,560,32,12,optionInk);
        apiOptions=Block(p,804,437,732,424);apiOptions.BackColor=bg;
        for(int i=0;i<apiDefaults.Length;i++){
            int j=i;
            var row=Block(apiOptions,0,i*60,732,54);RoundPanel(row);
            var left=Block(row,0,0,365,54);left.BackColor=raised;
            var label=GraphicText(left,RenderOptions.Title[i],12,0,333,54,15,white);
            var box=apiDefaults[i]=new ComboBox();AddSelector(row,box,S(382),Math.Max(2,(S(54)-28)/2),S(330));
            box.AccessibleName=RenderOptions.Title[i];box.Items.AddRange(RenderLabels(i,false));
            box.SelectedIndexChanged+=delegate{SetRenderOption(j,box.SelectedIndex);};
            label.Cursor=Cursors.Help;label.Click+=delegate{Details(RenderOptions.Title[j],RenderOptions.Help[j]);};
            tips.SetToolTip(label,RenderOptions.Help[i]);tips.SetToolTip(box,RenderOptions.Help[i]);
        }
    }
    internal Form RenderEditor(Game g){
        var dialog=new Form{Text="Game graphics",BackColor=bg,ForeColor=white,ClientSize=new Size(752,542),AutoScaleMode=AutoScaleMode.None,
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
        Caption(dialog,Path.GetFileName(g.Exe),22,9,690,34,15,white,true);
        Caption(dialog,"OpenGL and Vulkan    /    Inherit follows your global profile. Changes apply at the next launch.",22,44,708,27,10,muted);
        var picks=new ComboBox[RenderOptions.Count];var values=(int[])g.Render.Clone();
        var help=Caption(dialog,"",22,414,702,65,10,white);
        for(int i=0;i<picks.Length;i++){
            int j=i;
            var row=Card(dialog,22,76+i*48,708,44);var left=Card(row,0,0,354,44);left.BackColor=raised;
            var name=Caption(left,RenderOptions.Title[i],14,0,324,44,10,white,true);
            var pick=picks[i]=new ComboBox();AddSelector(row,pick,368,8,326);pick.Items.AddRange(RenderLabels(j,true));
            pick.AccessibleName=RenderOptions.Title[j];pick.SelectedIndex=values[j];
            pick.SelectedIndexChanged+=delegate{values[j]=pick.SelectedIndex;help.Text=RenderOptions.Help[j];};
            pick.Enter+=delegate{help.Text=RenderOptions.Help[j];};name.MouseEnter+=delegate{help.Text=RenderOptions.Help[j];};
            foreach(var ctrl in new Control[]{name,pick})tips.SetToolTip(ctrl,RenderOptions.Help[j]);
        }
        ActionButton(dialog,"Inherit all",22,486,135,delegate{foreach(var box in picks)box.SelectedIndex=0;});
        ActionButton(dialog,"GPU only",168,486,135,delegate{picks[4].SelectedIndex=2;picks[6].SelectedIndex=2;help.Text="Require GPU window copies for both APIs. Also select Require PS4 GPU in the main game profile for hardware verification.";});
        dialog.CancelButton=ActionButton(dialog,"Cancel",450,486,130,delegate{dialog.Close();});
        dialog.AcceptButton=ActionButton(dialog,"Save",592,486,138,delegate{RenderOptions.Validate(values);dialog.Tag=values;dialog.DialogResult=DialogResult.OK;},true);
        return dialog;
    }
    void EditRenderSettings(){
        var game=Selected;if(game==null)return;
        using(var dialog=RenderEditor(game))if(dialog.ShowDialog(this)==DialogResult.OK && Selected==game){
            game.Render=(int[])dialog.Tag;Save();UpdateGameGraphics();notice.Text="Saved OpenGL and Vulkan settings for "+Path.GetFileName(game.Exe)+".";
        }
    }
}
