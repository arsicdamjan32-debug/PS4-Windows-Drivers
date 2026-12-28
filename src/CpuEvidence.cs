using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class Dashboard {
    // Presence is only a hint. A loader, a second renderer or an unused ICD
    // may be resident. Never count a module as completed hardware work.
    static readonly HashSet<string> graphicsNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "ps4gpu_gl.dll","ps4gpu_gl32.dll","ps4gpuumd.dll","vulkan_radeon.dll","vulkan_radeon32.dll",
        "amdgpu_wddm_dxvk.dll","amdgpu_wddm_dxvk32.dll","amdgpu_wddm_vkd3d.dll",
        "amdgpu_wddm_radv_d3d11.dll","amdgpu_wddm_radv_d3d1132.dll","amdgpu_wddm_radv_d3d12.dll",
        "bc250d3d_radeonsi.dll","bc250d3d_radeonsi32.dll","d3d10warp.dll",
        "dxgi.dll","d3d9.dll","d3d11.dll","d3d12.dll","vulkan-1.dll","opengl32.dll"
    };
    internal static bool KnownGraphicsName(string name){return graphicsNames.Contains(name);}
    internal static string ReadGameModules(int pid,DateTime started){
        if(pid<=0)return "Launch a game directly through Liverpool to check its modules.";
        try{
            using(var process=Process.GetProcessById(pid)){
                if(process.HasExited || process.StartTime.ToUniversalTime()!=started)return "Game process changed. Refresh after launching again.";
                var names=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(ProcessModule m in process.Modules)using(m){
                    if(KnownGraphicsName(m.ModuleName))names.Add(m.ModuleName);
                }
                if(process.HasExited)return "Game exited while reading modules.";
                return names.Count==0?"No recognized graphics module in this process.":String.Join(", ",names);
            }
        }catch(ArgumentException){return "Game exited. Launch the game EXE directly.";}
        catch(InvalidOperationException){return "Game process unavailable.";}
        catch(System.ComponentModel.Win32Exception e){return "Cannot read module names. Windows error "+e.NativeErrorCode+".";}
        catch(NotSupportedException){return "Module data unavailable on this system.";}
    }
    string CaptureHealth(){
        var h=clocks.History;
        bool recent=h.Size!=0 && CurrentSample(h.Tick(h.Size-1),Stopwatch.GetTimestamp(),h.Frequency);
        string source=Capturing && frames.Count>0?SourceName+"    /    "+frames.Count+" recent intervals":TraceHint();
        string lost=Capturing?(traceLost+(present==null?0:present.Lost)).ToString():"No active capture";
        return "CPU history    /    "+h.Size+" of "+CpuHistory.Capacity+" samples    /    "+(recent?"Current":"Waiting for a recent reading")+
            "\nFrequency    /    "+(recent && clocks.Valid?clocks.Summary:"No current Windows estimate")+
            "\nGame CPU    /    "+CpuEquivalent(RecentGameCpu)+"    /    Direct game process only"+
            "\n\nFrame source    /    "+source+"\nDiscarded events    /    "+lost+
            "\nDirect channel    /    "+(DirectCapture?"Enabled":"Inactive")+"    /    ETW    /    "+(trace!=IntPtr.Zero?"Active":traceError==0?"Inactive":"Windows error "+traceError)+
            "\nCSV    /    "+(log!=null?"Recording, dropped rows "+log.Dropped:closingLog!=null?"Finishing, dropped rows "+closingLog.Dropped:"Inactive")+
            "\n\nDisplay driver    /    "+(dev.Bound?dev.Service+" "+dev.Version:"No verified binding")+
            "\n"+dev.BootStatus(live.Caps,live.Power)+"\n\nPresents measure application activity. Use Graphics Tests for adapter and pixel checks. HDMI timing and shader execution require separate evidence.";
    }
    void OpenCpuEvidence(bool shaders){
        using(var dialog=CpuEvidence(shaders))dialog.ShowDialog(this);
    }
    internal Form CpuEvidence(bool shaders){
        string title=shaders?"Shader workers and cache":"Capture diagnostics";
        var dialog=CpuSheet(title,810,502);
        Caption(dialog,title,18,9,514,39,16,white,true);
        var stamp=Caption(dialog,"",537,10,251,33,9,compareBlue,true);stamp.TextAlign=ContentAlignment.MiddleRight;
        var body=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,
            Font=new Font("Segoe UI",10),ForeColor=white,BackColor=panel,AccessibleName=title,Bounds=new Rectangle(22,63,766,363)};
        dialog.Controls.Add(body);
        Button refresh=null;
        // Manual refresh only. Keep library I/O out of the capture and timer paths.
        Action update=async delegate{
            if(dialog.IsDisposed)return;
            stamp.Text=preview?"SIMULATED PREVIEW":DateTime.Now.ToString("T")+"    /    Snapshot";
            string detail;
            if(!shaders)detail=CaptureHealth();
            else{
                int session=launchSerial;
                var game=active;
                int pid=game==null?0:game.Id;
                DateTime started=launchedUtc;
                string label=game==null || playing==null?"No active game":Path.GetFileName(playing.Exe)+"    /    "+launchType+(plain?"    /    Clean launch":"    /    Profiled");
                string modules="Unavailable",cache="Not measured";
                if(!preview && !CpuWatching){
                    refresh.Enabled=false;body.Text="Checking graphics modules and shared Mesa files...";
                    try{
                        modules=await Task.Run(()=>ReadGameModules(pid,started));
                        if(dialog.IsDisposed || !dialog.Visible)return;
                        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        if(String.IsNullOrEmpty(local))cache="Local application data is unavailable.";
                        else cache=await Task.Run(()=>CacheSummary(Path.Combine(local,"mesa_shader_cache")));
                    }catch(Exception e){cache="Reading unavailable ("+e.GetType().Name+")";}
                    finally{if(!dialog.IsDisposed)refresh.Enabled=true;}
                    if(dialog.IsDisposed || !dialog.Visible)return;
                    if(session!=launchSerial || game!=active || (game!=null && game.HasExited)){
                        body.Text="The game changed. Refresh to inspect the current session.";return;
                    }
                }else if(CpuWatching)cache="Paused during a CPU recording. Refresh after recording.";
                detail="Game    /    "+label+"\nDriver    /    "+(dev.Bound?dev.Service+" "+dev.Version:"No verified binding")+
                    "\nLoaded graphics modules    /    "+modules+
                    "\nLoaded files alone cannot identify the active renderer or its version."+
                    "\n\nWorker count and compilation state    /    Unavailable. Provider defaults retained."+
                    "\nShared Mesa files    /    %LOCALAPPDATA%\\mesa_shader_cache\n"+cache+
                    "\nFile activity can come from other games. Pipeline and game caches are separate."+
                    "\n\nTo compare runs, open CPU > Test > Settings. Label the first pass, then replay the same scene with Warm replay. Compare loading and gameplay separately. A slower first pass alone cannot prove shader compilation. No cache files or compiler settings are changed here.";
            }
            body.Text=detail.Replace("\r\n","\n").Replace("\n",Environment.NewLine);body.Select(0,0);
        };
        refresh=ActionButton(dialog,"Refresh",22,447,153,update,true);
        dialog.CancelButton=ActionButton(dialog,"Close",641,447,147,delegate{dialog.Close();});
        dialog.Shown+=delegate{((Button)dialog.CancelButton).Select();update();};
        return dialog;
    }
}
