using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class Dashboard {
    // Keep launch settings separate for each PS4 PCI identity. The Windows CPU
    // mask and cache descriptors, never a guessed PS4 core numbering, determine
    // which placement options are safe to offer.
    static readonly string[] cpuIds={"9920","9922","9923","9924"};
    static readonly string[] cpuPriorities={"Windows default","Below normal","Above normal"};
    static readonly string[] cpuPlacements={"All allowed","Free CPU 0","L2 group B","L2 group A","Custom","Free 0 and 1"};
    static readonly string[] cpuBoostModes={"Inherit","Enable","Disable"};
    static readonly string[] cpuPowerModes={"Inherit","High QoS","Eco QoS"};
    const int customCpus=4;
    struct CpuPolicy {
        internal int Priority,Placement,Boost,Power;
        internal ulong Mask;
        internal CpuPolicy(int priority,int placement,int boost=0,int power=0,ulong mask=0){
            Priority=priority;Placement=placement;Boost=boost;Power=power;Mask=mask;
        }
        internal bool Stock {get{return Priority==0 && Placement==0 && Boost==0 && Power==0;}}
        internal bool Valid {get{return (uint)Priority<cpuPriorities.Length && (uint)Placement<cpuPlacements.Length &&
            (uint)Boost<cpuBoostModes.Length && (uint)Power<cpuPowerModes.Length && Mask<=255 && (Placement==customCpus)==(Mask!=0);}}
        internal string Summary {get{return cpuPriorities[Priority]+" / "+cpuPlacements[Placement]+(Placement==customCpus?" "+CpuList(Mask):"")+
            " / Boost "+cpuBoostModes[Boost]+" / Power "+cpuPowerModes[Power];}}
        internal void Place(int placement,ulong mask=0){Placement=placement;Mask=mask;}
    }
    static string CpuPath(string id){
        if(Array.IndexOf(cpuIds,id)<0)throw new InvalidDataException("Unknown PS4 CPU profile.");
        return Path.Combine(Path.GetDirectoryName(db),"cpu-"+id+".txt");
    }
    // Keep v0.8.3 two-digit profiles readable. The versioned record stores the
    // mask separately and rejects malformed or out-of-range settings as a unit.
    static CpuPolicy DecodeCpu(string text){
        if(text.Length==2 && text[0]>='0' && text[0]<='2' && text[1]>='0' && text[1]<='2')
            return new CpuPolicy(text[0]-'0',text[1]-'0');
        ulong mask;
        if(text.Length==12 && text[0]=='2' && text[1]=='|' && text[3]=='|' && text[5]=='|' && text[7]=='|' && text[9]=='|' &&
           UInt64.TryParse(text.Substring(10),System.Globalization.NumberStyles.AllowHexSpecifier,System.Globalization.CultureInfo.InvariantCulture,out mask)){
            var policy=new CpuPolicy(text[2]-'0',text[4]-'0',text[6]-'0',text[8]-'0',mask);
            if(policy.Valid)return policy;
        }
        return new CpuPolicy();
    }
    static CpuPolicy ReadCpuPolicy(string id){
        try{
            var path=CpuPath(id);
            if(!File.Exists(path))return new CpuPolicy();
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,16)){
                if(file.Length!=2 && file.Length!=12)return new CpuPolicy();
                var data=new byte[file.Length];
                if(file.Read(data,0,data.Length)==data.Length)return DecodeCpu(System.Text.Encoding.ASCII.GetString(data));
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return new CpuPolicy();
    }
    static void SaveCpuPolicy(string id,CpuPolicy policy){
        string path=CpuPath(id);
        if(!policy.Valid)throw new InvalidDataException("Invalid CPU profile.");
        if(policy.Stock){if(File.Exists(path))File.Delete(path);return;}
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            string record=String.Format(System.Globalization.CultureInfo.InvariantCulture,"2|{0}|{1}|{2}|{3}|{4:X2}",
                policy.Priority,policy.Placement,policy.Boost,policy.Power,policy.Mask);
            File.WriteAllText(temp,record,System.Text.Encoding.ASCII);
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static bool HasCpuOverride(Game game){return game!=null && (game.Priority!=0 || game.ReserveCpu);}
    static CpuPolicy EffectiveCpuPolicy(Game game,CpuPolicy model){
        // Existing launch profiles own priority and affinity together. Boost
        // and execution speed always come from the current console's profile.
        if(HasCpuOverride(game)){model.Priority=game.Priority;model.Place(game.ReserveCpu?1:0);}
        return model;
    }
    // Windows SDK winnt.h, x64 SYSTEM_LOGICAL_PROCESSOR_INFORMATION with
    // the CACHE_DESCRIPTOR union member. Unsupported layouts stay unrestricted.
    [StructLayout(LayoutKind.Explicit,Size=32)]
    struct CpuEntry {
        [FieldOffset(0)] internal ulong Mask;
        [FieldOffset(8)] internal uint Relation;
        [FieldOffset(16)] internal byte Level;
        [FieldOffset(24)] internal uint Type;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetLogicalProcessorInformation([Out] CpuEntry[] data,ref uint bytes);
    [DllImport("kernel32.dll")] static extern ushort GetActiveProcessorGroupCount();
    static int CpuCount(ulong mask){int count=0;while(mask!=0){mask&=mask-1;count++;}return count;}
    static ulong SharedL2(CpuEntry[] data,int count,ulong allowed){
        ulong first=0,second=0;
        for(int i=0;i<count;i++){
            var entry=data[i];
            // RelationCache, level 2, CacheUnified or CacheData.
            if(entry.Relation!=2 || entry.Level!=2 || (entry.Type!=0 && entry.Type!=2))continue;
            if(CpuCount(entry.Mask)!=4 || (entry.Mask&first)!=0 || second!=0)return 0;
            if(first==0)first=entry.Mask;else second=entry.Mask;
        }
        if(second==0)return 0;
        // Restrict only when the OS exposes both complete groups. Leave CPU 0
        // outside the opt-in group when it belongs to one of those groups.
        if((allowed&(first|second))!=(first|second))return 0;
        return (first&1)==0?first:second;
    }
    static ulong DetectL2(ulong allowed){
        if(IntPtr.Size!=8 || CpuCount(allowed)<8)return 0;
        try{
            if(GetActiveProcessorGroupCount()!=1)return 0;
            uint bytes=0;
            if(GetLogicalProcessorInformation(null,ref bytes) || Marshal.GetLastWin32Error()!=122 ||
               bytes==0 || bytes>65536 || bytes%32!=0)return 0;
            var data=new CpuEntry[bytes/32];
            if(!GetLogicalProcessorInformation(data,ref bytes) || bytes%32!=0 || bytes/32>data.Length)return 0;
            return SharedL2(data,(int)(bytes/32),allowed);
        }catch(EntryPointNotFoundException){return 0;}
    }
    // Zero means leave the child's existing affinity untouched.
    static ulong CpuTarget(int placement,ulong allowed,ulong l2){
        if(placement==1 && (allowed&1)!=0 && CpuCount(allowed)>4)return allowed&~1UL;
        if(placement==2 && CpuCount(l2)==4 && (allowed&l2)==l2 && l2!=allowed)return l2;
        return 0;
    }
    static ulong AllowedCpus(){
        try{using(var process=Process.GetCurrentProcess())return unchecked((ulong)process.ProcessorAffinity.ToInt64());}
        catch(System.ComponentModel.Win32Exception){return 0;}catch(InvalidOperationException){return 0;}
    }
    static string CpuList(ulong mask){
        var s=new System.Text.StringBuilder();
        for(int i=0;i<64;i++)if((mask&(1UL<<i))!=0){if(s.Length>0)s.Append(", ");s.Append(i);}
        return s.Length==0?"Unavailable":s.ToString();
    }
    static ulong CpuTarget(CpuPolicy policy,ulong allowed,ulong l2){
        if(!policy.Valid)return 0;
        if(policy.Placement==customCpus)return (policy.Mask&allowed)==policy.Mask?policy.Mask:0;
        if(policy.Placement==5)return (allowed&3)==3 && CpuCount(allowed)>5 ? allowed&~3UL:0;
        if(policy.Placement==3 && CpuCount(allowed)==8 && CpuCount(l2)==4 && (allowed&l2)==l2)return allowed^l2;
        return CpuTarget(policy.Placement,allowed,l2);
    }
    // Windows SDK processthreadsapi.h. Change only the execution-speed policy
    // of the child. Preserve any pre-existing timer-resolution setting.
    const int processPowerThrottling=4;
    const uint executionSpeed=1;
    [StructLayout(LayoutKind.Sequential)] struct CpuPower {internal uint Version,Control,State;}
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessInformation(IntPtr process,int kind,ref CpuPower data,uint length);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetProcessInformation(IntPtr process,int kind,ref CpuPower data,uint length);
    static CpuPower ReadPower(Process process){
        CpuPower p=new CpuPower{Version=1};
        if(!GetProcessInformation(process.Handle,processPowerThrottling,ref p,12))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return p;
    }
    static CpuPower PowerTarget(CpuPower p,int mode){
        if(mode==1 || mode==2){p.Control|=executionSpeed;p.State=(p.State&~executionSpeed)|(mode==2?executionSpeed:0);}
        return p;
    }
    static bool CanSetPower(){
        try{using(var self=Process.GetCurrentProcess())return ReadPower(self).Version==1;}
        catch(EntryPointNotFoundException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
    }
    sealed class CpuResult {
        readonly System.Text.StringBuilder lines=new System.Text.StringBuilder();
        internal int Passed,Failed;
        internal void Note(string detail){lines.Append("    ").AppendLine(detail);}
        internal void Inspect(string name,Func<string> operation){
            string result;
            try{result=operation();}
            catch(System.ComponentModel.Win32Exception e){result="Windows error "+e.NativeErrorCode;}
            catch(InvalidOperationException){result="process unavailable";}
            catch(InvalidDataException ex){result=ex.Message;}
            catch(ArgumentException){result="setting unavailable";}
            catch(NotSupportedException){result="setting unsupported";}
            catch(EntryPointNotFoundException){result="unavailable on this Windows build";}
            if(result==null){Passed++;result="verified";}else Failed++;
            lines.Append(name).Append("    ").AppendLine(result);
        }
        internal string Outcome {get{return Failed>0?Failed+(Failed==1?" setting unconfirmed":" settings unconfirmed"):
            Passed==0?"Windows defaults":"Verified "+Passed+(Passed==1?" setting":" settings");}}
        internal void RecordDefaults(Process worker){
            worker.Refresh();
            lines.Append("Priority    ").AppendLine(worker.PriorityClass.ToString());
            lines.Append("Priority boost    ").AppendLine(worker.PriorityBoostEnabled?"Enabled":"Disabled");
            lines.Append("Allowed CPUs    ").AppendLine(CpuList(unchecked((ulong)worker.ProcessorAffinity.ToInt64())));
        }
        internal void RecordRestore(CpuResult restore){
            if(restore.Details.Length==0)return;
            Failed+=restore.Failed;lines.AppendLine(restore.Details);
        }
        internal string Details {get{return lines.ToString().TrimEnd();}}
    }
    // Retain the Process returned by Start, never reopen by PID. The creation
    // time guards the launch identity, including when a launcher exits early.
    ChildCpuChanges gameCpuChanges;
    static CpuResult ScheduleChild(Process child,CpuPolicy policy,DateTime? started,out ChildCpuChanges changes){
        if(!policy.Valid)throw new InvalidDataException("Invalid CPU policy.");
        var result=new CpuResult();changes=null;
        if(policy.Stock)return result;
        changes=new ChildCpuChanges(delegate{
            child.Refresh();return !child.HasExited && (!started.HasValue || child.StartTime.ToUniversalTime()==started.Value);
        });
        if(policy.Placement!=0)changes.Apply(result,"Affinity",()=>unchecked((ulong)child.ProcessorAffinity.ToInt64()),
            v=>child.ProcessorAffinity=new IntPtr(unchecked((long)v)),allowed=>{
                ulong l2=policy.Placement==2 || policy.Placement==3?DetectL2(allowed):0;
                ulong mask=CpuTarget(policy,allowed,l2);
                if(mask==0)throw new InvalidDataException("requested CPUs unavailable. Allowed CPUs    "+CpuList(allowed));
                return mask;
            });
        if(policy.Priority!=0)changes.Apply(result,"Priority",()=>child.PriorityClass,v=>child.PriorityClass=v,prior=>{
            if(prior==ProcessPriorityClass.High || prior==ProcessPriorityClass.RealTime)throw new InvalidDataException("leaving elevated game priority unchanged");
            return policy.Priority==1?ProcessPriorityClass.BelowNormal:ProcessPriorityClass.AboveNormal;
        });
        if(policy.Boost!=0)changes.Apply(result,"Priority boost",()=>child.PriorityBoostEnabled,v=>child.PriorityBoostEnabled=v,prior=>policy.Boost==1);
        if(policy.Power!=0)changes.Apply(result,"Execution speed",()=>ExecutionBits(ReadPower(child)),v=>{
            CpuPower settings=ExecutionPolicy(ReadPower(child),v);
            if(!SetProcessInformation(child.Handle,processPowerThrottling,ref settings,12))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        },prior=>ExecutionBits(PowerTarget(new CpuPower{Version=1},policy.Power)));
        if(result.Failed!=0)changes.Restore(result);
        if(changes.Pending==0)changes=null;
        return result;
    }
    string cpuSessionReport="";
    void RestoreChildPolicy(string only=null){
        var changes=gameCpuChanges;
        if(changes==null)return;
        if(active==null || active.HasExited){
            gameCpuChanges=null;cpuSessionReport+="\r\nProcess exited. Process-only changes expired.";return;
        }
        var report=new CpuResult();changes.Restore(report,only);
        if(changes.Pending==0)gameCpuChanges=null;
        if(report.Details.Length==0)return;
        string details=report.Details;
        if(changes.Pending>0 && report.Failed>0)details+="\r\nRestore incomplete. Retry from CPU > Restore or close the game to end process settings.";
        cpuLast+="\r\n"+details;cpuSessionReport+="\r\n"+details;lastGame+="    "+details.Replace("\r\n","    /    ");
    }
    string cpuLast="",cpuLastId="";
    static CpuResult TryCpuSettings(CpuPolicy policy){
        var start=new ProcessStartInfo(Application.ExecutablePath,"--cpu-check-child"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
        using(var worker=Process.Start(start)){
            ChildCpuChanges changes;var result=ScheduleChild(worker,policy,null,out changes);
            if(changes!=null)changes.Restore(result);
            if(policy.Stock)result.RecordDefaults(worker);
            return result;
        }
    }
    void CpuTest(){
        if(!CanEditCpu(dev) || preview || cpuIdentity!=dev.Id)return;
        var policy=EffectiveCpuPolicy(Selected,ReadCpuPolicy(dev.Id));
        var result=TryCpuSettings(policy);cpuLastId=dev.Id;
        cpuLast="Test worker    /    "+result.Outcome+"    /    "+policy.Summary+"\r\n"+result.Details;
        UpdateCpu();
        Details("CPU scheduling test",cpuLast+"\r\n\r\nOnly a temporary Liverpool process received these settings. A game may have different permissions, CPU limits or its own scheduler.");
    }
    void ApplyCpuPolicy(Device current,CpuPolicy policy){
        var result=ScheduleChild(active,policy,launchedUtc,out gameCpuChanges);cpuLastId=current.Id;
        if(result.Failed!=0)PowerCleanup(false);
        cpuLast="Game launch    /    "+result.Outcome+"    /    "+policy.Summary+"\r\n"+result.Details;
        cpuSessionReport=cpuLast;
        lastGame+="    CPU scheduling    "+cpuLast.Replace("\r\n","    /    ");
        if(result.Failed!=0)notice.Text="Windows skipped one or more CPU settings. Check CPU > Last result.";
        if(page==9)UpdateCpu();
        UpdateTestSummary();
    }
    static readonly string[] cpuPresets={"Windows","Game first","Reserve CPU 0","Background"};
    static CpuPolicy CpuPreset(int index,bool energy){
        if(index==1)return new CpuPolicy(2,0,1,energy?1:0);
        if(index==2)return new CpuPolicy(0,1,1,0);
        if(index==3)return new CpuPolicy(1,0,2,energy?2:0);
        return new CpuPolicy();
    }
    readonly Button[] cpuPresetButtons=new Button[4],cpuPriorityButtons=new Button[3],cpuPlacementButtons=new Button[6],
        cpuBoostButtons=new Button[3],cpuPowerButtons=new Button[3],cpuCoreButtons=new Button[8];
    Label cpuModel,cpuUsage,cpuLogical,cpuGroup,cpuState,cpuScope;
    Button cpuRestore,cpuCheck,cpuLastButton,cpuInherit;
    CpuPolicy cpuSelection;
    string cpuIdentity="";
    ulong cpuAllowed,cpuL2;
    bool cpuEnergy;
    // Reuse the 60 samples collected by the main dashboard. This graph has no
    // timer, monitor handle, independent CPU query or second history buffer.
    void PaintCpuTrend(object sender,PaintEventArgs e){
        var plot=(Panel)sender;int w=plot.Width,h=plot.Height;
        if(w<2 || h<5)return;
        var graphics=e.Graphics;
        using(var grid=new Pen(control))using(var line=new Pen(red,2))using(var area=new SolidBrush(Color.FromArgb(45,hot))){
            for(int n=1;n<=3;n++)graphics.DrawLine(grid,0,h*n/4,w,h*n/4);
            graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            PointF last=PointF.Empty;
            for(int n=0;n<records;n++){
                int load=history[(cursor+history.Length-records+n)%history.Length].Cpu;
                if(load<0 || load>100){last=PointF.Empty;continue;}
                float x=(history.Length-records+n)*(w-2f)/(history.Length-1),y=(100-load)*(h-4f)/100f+2;
                var next=new PointF(x,y);
                if(!last.IsEmpty){graphics.FillRectangle(area,last.X,y,x-last.X,h-y);graphics.DrawLine(line,last,next);}
                last=next;
            }
        }
    }
    Panel CpuRow(int y,string title,string hint){
        var row=Card(cpuPages[1],0,y-74,960,43);
        var label=Caption(row,title,16,0,179,43,10,white,true);
        tips.SetToolTip(label,hint);return row;
    }
    void BuildCpu(){
        var p=pages[9];
        var tune=BuildCpuPages(p);
        clocksButton=ActionButton(p,"Clocks",382,3,99,OpenClocks);
        tips.SetToolTip(clocksButton,"View each logical CPU, Windows frequency limits and one-launch power options.");
        cpuRestore=ActionButton(p,"Changes / Restore",490,3,167,OpenCpuRestore);
        ActionButton(p,"Game profiles",666,3,136,delegate{SelectPage(1);});
        cpuCheck=ActionButton(p,"Test settings",811,3,149,CpuTest,true);
        tips.SetToolTip(cpuCheck,"Verify the selected game's settings on a temporary Liverpool process, independent of the GPU.");
        cpuModel=Caption(p,"",0,39,508,30,10,muted);
        cpuSession=Caption(p,"",513,39,147,30,9,compareBlue,true);
        AddSelector(p,cpuGameSelect,666,41,294);
        cpuGameSelect.SelectionChangeCommitted+=delegate{CommitCpuGame();};
        tips.SetToolTip(cpuGameSelect,"Select the game for the next launch. Changing this selection leaves running games alone.");
        string[] titles={"SYSTEM CPU LOAD","ALLOWED LOGICAL CPUs","SHARED L2 GROUPS"};
        var valuesOnPage=new Label[3];
        for(int n=0;n<3;n++){
            var tile=Card(tune,324*n,0,312,66);
            Caption(tile,titles[n],15,3,283,22,9,muted,true);
            valuesOnPage[n]=Caption(tile,"",15,23,n==0?88:283,36,n==0?14:11,white,true);
            if(n==0){
                var plot=Card(tile,108,26,189,30);plot.Paint+=PaintCpuTrend;
                tips.SetToolTip(plot,"System CPU use over the last 60 samples");
                timer.Tick+=delegate{if(page==9 && cpuTab==1 && Visible && WindowState!=FormWindowState.Minimized)plot.Invalidate();};
            }
            Card(tile,0,63,312,3).BackColor=n==0?hot:control;
        }
        cpuUsage=valuesOnPage[0];cpuLogical=valuesOnPage[1];cpuGroup=valuesOnPage[2];
        values[2].TextChanged+=delegate{if(page==9)cpuUsage.Text=values[2].Text;};
        var presets=CpuRow(150,"Quick profiles","Sets priority, priority boost, power preference and affinity for new games on this model.");
        for(int i=0;i<4;i++){
            int index=i;
            cpuPresetButtons[i]=ActionButton(presets,cpuPresets[i],197+i*189,4,181,delegate{SetCpu(CpuPreset(index,cpuEnergy));});
        }
        var priorityRow=CpuRow(198,"Game priority","Changes scheduling priority relative to other normal applications.");
        var boostRow=CpuRow(246,"Priority boost","Allow Windows to temporarily boost a ready thread. This does not change clock speed.");
        var powerRow=CpuRow(294,"Power preference","A process-only Windows scheduling preference. Hardware clocks and fan settings remain under firmware control.");
        for(int i=0;i<3;i++){
            int index=i,x=197+i*252;
            cpuPriorityButtons[i]=ActionButton(priorityRow,cpuPriorities[i],x,4,244,delegate{var s=cpuSelection;s.Priority=index;SetCpu(s);});
            cpuBoostButtons[i]=ActionButton(boostRow,cpuBoostModes[i],x,4,244,delegate{var s=cpuSelection;s.Boost=index;SetCpu(s);});
            cpuPowerButtons[i]=ActionButton(powerRow,cpuPowerModes[i],x,4,244,delegate{var s=cpuSelection;s.Power=index;SetCpu(s);});
        }
        tips.SetToolTip(cpuPriorityButtons[2],"Above normal can delay background tasks. Check audio and frametimes after changing it.");
        tips.SetToolTip(cpuBoostButtons[1],"Allow Windows to boost ready game threads after a wait.");
        tips.SetToolTip(cpuBoostButtons[2],"Disable temporary priority boosts for this game process.");
        var affinity=CpuRow(342,"CPU affinity","Select a placement or click individual CPUs below. L2 groups require two complete cache records from Windows.");
        var order=new[]{0,1,5,3,2};
        for(int i=0;i<order.Length;i++){
            int index=order[i];
            cpuPlacementButtons[index]=ActionButton(affinity,cpuPlacements[index],197+i*151,4,143,delegate{var s=cpuSelection;s.Place(index);SetCpu(s);});
        }
        var cores=CpuRow(390,"Custom CPU mask","Click to include or exclude a logical CPU. Leaving fewer CPUs available can reduce performance.");
        for(int i=0;i<8;i++){
            int index=i;
            cpuCoreButtons[index]=ActionButton(cores,"CPU "+i,197+i*94,4,86,delegate{ToggleCpu(index);});
        }
        var footer=Card(tune,0,367,960,93);Card(footer,0,0,3,93).BackColor=hot;
        cpuScope=Caption(footer,"",16,2,760,44,9,white,true);
        cpuState=Caption(footer,"",16,46,760,44,9,muted);
        cpuInherit=ActionButton(footer,"Use CPU tab",793,7,156,UseModelCpu);
        cpuLastButton=ActionButton(footer,"Last result",793,51,156,delegate{Details("CPU verification",cpuLast);});
    }
    // Scheduling is a Windows process feature. It remains configurable while
    // the console is on Basic Display or the GPU package is being repaired.
    static bool CanEditCpu(Device d){return d!=null && d.Edk && !d.Excluded && Array.IndexOf(cpuIds,d.Id)>=0;}
    void UseModelCpu(){
        if(preview || !HasCpuOverride(Selected) || !CanEditCpu(dev))return;
        var game=Selected;int old=game.Priority;bool wasReserved=game.ReserveCpu;
        game.Priority=0;game.ReserveCpu=false;
        try{Game.Save(db,entries);}catch{game.Priority=old;game.ReserveCpu=wasReserved;throw;}
        loading=true;try{priority.SelectedIndex=0;reserve.Checked=false;}finally{loading=false;}
        UpdateCpu();notice.Text="Selected game will use this console's CPU settings.";
    }
    void ToggleCpu(int index){
        ulong bit=1UL<<index;
        if((cpuAllowed&bit)==0)return;
        ulong mask=CpuTarget(cpuSelection,cpuAllowed,cpuL2);
        mask=(mask==0?cpuAllowed:mask)^bit;
        if(mask==0){notice.Text="Leave at least one logical CPU selected.";return;}
        var s=cpuSelection;
        if(mask==cpuAllowed)s.Place(0);else s.Place(customCpus,mask);
        SetCpu(s);
    }
    void SetCpu(CpuPolicy selection){
        if(!CanEditCpu(dev) || dev.Id!=cpuIdentity || preview)return;
        SaveCpuPolicy(dev.Id,selection);UpdateCpu();
        if(!cpuSelection.Equals(selection))throw new IOException("Windows could not verify the saved CPU profile.");
        notice.Text=HasCpuOverride(Selected)?"Saved. The selected game overrides priority and affinity. Click Use CPU tab to inherit both.":
            "Saved for the next profiled launch. Clean launch skips CPU settings.";
    }
    string CpuReport(){
        if(!CanEditCpu(dev))return "CPU scheduling    Console unavailable";
        return "CPU model profile    "+dev.Id+"    /    "+ReadCpuPolicy(dev.Id).Summary+"    /    Panel CPUs    "+CpuList(AllowedCpus())+
            (cpuLast.Length==0 || cpuLastId!=dev.Id?"":Environment.NewLine+cpuLast)+
            (cpuRuns[0]==null?"":Environment.NewLine+"CPU trial A    "+RunInfo(0,true))+
            (cpuRuns[1]==null?"":Environment.NewLine+"CPU trial B    "+RunInfo(1,true));
    }
    void MarkCpu(Button b,bool enabled,bool chosen){
        b.Enabled=enabled;b.BackColor=chosen && enabled?hot:control;
    }
    void UpdateCpu(){
        if(cpuModel==null)return;
        SyncCpuGame();RefreshCpuWorkspace();
        bool enabled=CanEditCpu(dev);
        string id=enabled?dev.Id:"";
        if(id!=cpuLastId)cpuLast="";
        cpuIdentity=id;
        cpuSelection=enabled && !preview?ReadCpuPolicy(id):new CpuPolicy();
        cpuAllowed=enabled?(preview?0xffUL:AllowedCpus()):0;
        cpuL2=enabled && preview?0xf0UL:DetectL2(cpuAllowed);
        cpuEnergy=enabled && (preview || CanSetPower());
        cpuUsage.Text=values[2].Text;
        cpuLogical.Text=CpuList(cpuAllowed);
        cpuGroup.Text=cpuL2!=0?CpuList(cpuAllowed^cpuL2)+"   /   "+CpuList(cpuL2):"Unavailable";
        cpuModel.Text=enabled?dev.Name+"    /    Jaguar    /    1002:"+id+(preview?"    /    Simulated preview":"    /    Model defaults"):"CPU settings require a supported PS4 with 42EDK II.";
        clocksButton.Enabled=enabled;
        cpuRestore.Enabled=true;
        bool overrides=HasCpuOverride(Selected);
        cpuInherit.Enabled=enabled && overrides;cpuLastButton.Enabled=enabled && cpuLast.Length!=0;
        var effective=EffectiveCpuPolicy(Selected,cpuSelection);
        cpuCheck.Enabled=enabled;
        cpuScope.Text=!enabled?"CPU settings require a supported PS4.":overrides?"Game overrides priority and affinity. Use CPU tab clears both overrides.\n"+effective.Summary:
            "Next profiled launch    /    "+effective.Summary;
        for(int i=0;i<4;i++)MarkCpu(cpuPresetButtons[i],enabled && (i!=2 || CpuTarget(1,cpuAllowed,cpuL2)!=0),cpuSelection.Equals(CpuPreset(i,cpuEnergy)));
        for(int i=0;i<3;i++){
            MarkCpu(cpuPriorityButtons[i],enabled,cpuSelection.Priority==i);
            MarkCpu(cpuBoostButtons[i],enabled,cpuSelection.Boost==i);
            MarkCpu(cpuPowerButtons[i],enabled && (i==0 || cpuEnergy),cpuSelection.Power==i);
        }
        tips.SetToolTip(cpuPowerButtons[1],cpuEnergy?"Request high execution quality of service for the game.":"This Windows build has no readable process power policy.");
        tips.SetToolTip(cpuPowerButtons[2],cpuEnergy?"Request energy-efficient scheduling. Can reduce performance.":"This Windows build has no readable process power policy.");
        for(int i=0;i<cpuPlacementButtons.Length;i++)if(i!=customCpus){
            ulong target=CpuTarget(new CpuPolicy(0,i),cpuAllowed,cpuL2);
            MarkCpu(cpuPlacementButtons[i],enabled && (i==0 || target!=0),cpuSelection.Placement==i);
            tips.SetToolTip(cpuPlacementButtons[i],i==0?"Keep the game process's allowed CPUs.":target!=0?"Use CPUs    "+CpuList(target):"Requires the matching CPU mask or two complete L2 groups.");
        }
        ulong mask=CpuTarget(cpuSelection,cpuAllowed,cpuL2);
        bool unavailable=(cpuSelection.Placement!=0 && mask==0) || (cpuSelection.Power!=0 && !cpuEnergy);
        if(mask==0)mask=cpuAllowed;
        for(int i=0;i<8;i++){
            cpuCoreButtons[i].Visible=i<(preview?8:clocks.Count);
            MarkCpu(cpuCoreButtons[i],enabled && cpuAllowed<=255 && (cpuAllowed&(1UL<<i))!=0,(mask&(1UL<<i))!=0);
        }
        cpuState.Text=!enabled?"Scheduling applies only to games launched from this panel.":unavailable?"A saved CPU option is unavailable. Choose another setting and run Test settings.":
            !LaunchDevice(dev)?"Test settings works now. Game launches need a supported display driver.":
            "Changes apply to new launches. Clean launch skips CPU settings. Test settings works even when GPU checks fail.";
    }
    internal void CheckCpu(Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
        CpuTrialChecks.Run(check);
        CheckCpuWorkspace(check);
        var model=new CpuPolicy(2,2);
        check(EffectiveCpuPolicy(new Game(),model).Placement==2,"Inherit console scheduling profile");
        var game=EffectiveCpuPolicy(new Game{Priority=1},model);
        check(game.Priority==1 && game.Placement==0,"Game priority overrides model affinity");
        game=EffectiveCpuPolicy(new Game{ReserveCpu=true},model);
        check(game.Priority==0 && game.Placement==1,"Game CPU 0 choice overrides model priority");
        check(CpuTarget(1,0xff,0)==0xfe && CpuTarget(1,0x75,0)==0x74,"Leave CPU 0 free without widening sparse child masks");
        check(CpuTarget(1,1,0)==0 && CpuTarget(1,0x0f,0)==0 && CpuTarget(1,0xfe,0)==0,"Preserve restricted CPU sets");
        var entries=new[]{new CpuEntry{Relation=2,Level=2,Mask=0x55},new CpuEntry{Relation=2,Level=2,Mask=0xaa}};
        check(SharedL2(entries,2,0xff)==0xaa && CpuTarget(2,0xff,0xaa)==0xaa,"Use reported noncontiguous L2 groups");
        check(SharedL2(entries,1,0xff)==0 && SharedL2(entries,2,0x7f)==0 && CpuTarget(2,0x7f,0xaa)==0,"Reject missing or partial L2 groups");
        entries[1].Mask=0x55;check(SharedL2(entries,2,0xff)==0,"Reject overlapping L2 groups");
        entries[1].Mask=0xaa;entries[1].Level=3;
        check(SharedL2(entries,2,255)==0,"Reject L3 descriptors as L2 topology");
        entries[1].Level=2;entries[1].Type=1;
        check(SharedL2(entries,2,255)==0,"Reject instruction-only cache placement");
        check(Marshal.SizeOf(typeof(CpuEntry))==32 && CpuCount(0x8000000000000001UL)==2,"Use x64 topology records and full-width masks");
        check(CpuTarget(0,0xff,0xaa)==0 && CpuTarget(3,0xff,0xaa)==0,"Stock and invalid policies preserve Windows mask");
        check(DecodeCpu("21").Equals(new CpuPolicy(2,1)) && DecodeCpu("32").Stock,"Read legacy CPU settings and reject unsupported old priorities");
        check(DecodeCpu("2|2|4|1|2|3B").Equals(new CpuPolicy(2,4,1,2,0x3b)),"Decode custom mask, execution policy and boost");
        foreach(var invalid in new[]{"2|2|4|1|1|00","2|3|4|1|1|7F","2|1|4|4|0|7F","2|1|4|1|4|7F","2|1|5|1|1|11","2|1|4|1|1|FZ"})
            check(DecodeCpu(invalid).Stock,"Reject malformed CPU setting "+invalid);
        check(CpuTarget(new CpuPolicy(0,3),0xff,0xaa)==0x55 && CpuTarget(new CpuPolicy(0,5),0xff,0)==0xfc,"Select alternate L2 group and reserve CPUs 0 and 1");
        check(CpuTarget(new CpuPolicy(0,4,0,0,0x33),0xff,0)==0x33 && CpuTarget(new CpuPolicy(0,4,0,0,0x33),0xfe,0)==0,"Never widen a restricted process mask for a custom selection");
        check(EffectiveCpuPolicy(new Game{ReserveCpu=true},new CpuPolicy(2,4,2,1,0x44)).Equals(new CpuPolicy(0,1,2,1)),"Per-game priority and affinity leave advanced CPU options intact");
        var power=PowerTarget(new CpuPower{Version=1,Control=4,State=4},2);
        check(Marshal.SizeOf(typeof(CpuPower))==12 && power.Control==5 && power.State==5 && PowerTarget(power,1).State==4,"Preserve timer flags while changing process execution speed");
        var basic=Device.Identify(@"PCI\VEN_1002&DEV_9924&REV_01");basic.Marker="MCFG";
        check(CanEditCpu(basic) && !LaunchDevice(basic),"CPU scheduling settings are independent of graphics driver binding");
        basic.Ambiguous=true;check(!CanEditCpu(basic),"Block ambiguous CPU profile selection");
        CheckCpuRestore(check);
        CheckCpuWorker(check);
    }
    internal static void CheckCpuRestore(Action<bool,string> check){
        // Fake process properties run the same compare/apply/undo logic without
        // changing this process or launching any external applications.
        int mask=15,priority=0,boost=1;string writes="";bool same=true;
        var changes=new ChildCpuChanges(()=>same);var result=new CpuResult();
        changes.Apply(result,"Affinity",()=>mask,v=>{mask=v;writes+="A";},v=>14);
        changes.Apply(result,"Priority",()=>priority,v=>{priority=v;writes+="P";},v=>2);
        changes.Apply(result,"Boost",()=>boost,v=>{throw new System.ComponentModel.Win32Exception(5);},v=>0);
        changes.Apply(result,"Skipped",()=>boost,v=>boost=v,v=>0);
        changes.Restore(result);
        check(result.Failed==1 && mask==15 && priority==0 && boost==1 && writes=="APPA","Reverse child CPU changes in order after a denied setting");
        result=new CpuResult();changes.Apply(result,"Priority",()=>priority,v=>priority=v,v=>1);
        priority=2;changes.Restore(result);
        check(priority==2 && result.Details.Contains("external"),"Keep changes made by another owner during play");
        result=new CpuResult();changes.Apply(result,"Affinity",()=>mask,v=>mask=v,v=>14);
        same=false;changes.Restore(result);same=true;changes.Restore(result);
        check(mask==14,"Never restore CPU settings to a different or expired process");
        result=new CpuResult();changes.Apply(result,"Affinity",()=>mask,v=>mask=v,v=>12);
        changes.Restore(result);changes.Restore(result);
        check(mask==14 && result.Failed==0,"Restore the exact child mask once when the panel closes");
        bool forbid=false;
        result=new CpuResult();changes.Apply(result,"Priority",()=>priority,v=>{if(forbid)throw new System.ComponentModel.Win32Exception(5);priority=v;},v=>1);
        forbid=true;changes.Restore(result);forbid=false;changes.Restore(result);
        check(priority==2 && result.Failed==1,"Retry an owned child change after restore was denied");
        result=new CpuResult();changes.Apply(result,"Priority",()=>priority,v=>priority=v,v=>1);
        changes.Apply(result,"Boost",()=>boost,v=>boost=v,v=>0);
        check(changes.Pending==2 && changes.Ledger.Contains("Before 2") && changes.Ledger.Contains("Read back 1"),"Show before, requested and effective values");
        changes.Restore(result,"Priority");check(priority==2 && boost==0 && changes.Pending==1,"Restore one owned process value independently");
        boost=3;changes.Restore(result);check(boost==3 && changes.Pending==0,"Release external overrides without retrying them");
        var p=ExecutionPolicy(new CpuPower{Version=1,Control=5,State=5},0);
        check(p.Control==4 && p.State==4,"Restore only owned execution flags and keep other CPU power controls");
    }
    static void CheckCpuWorker(Action<bool,string> check){
        ulong allowed=AllowedCpus();
        // Only a temporary child receives these changes. Keep the test useful
        // on hosts restricted to a single logical processor or missing QoS.
        var probe=new CpuPolicy(1,CpuCount(allowed)>4 && (allowed&1)!=0?1:0,1);
        if(allowed<=255 && CpuCount(allowed)>1)probe.Place(customCpus,allowed&(allowed-1));
        var report=TryCpuSettings(probe);
        check(report.Failed==0 && report.Passed==(probe.Placement!=0?3:2) && AllowedCpus()==allowed,
            "Read back child scheduling without changing panel affinity    "+report.Outcome+"    "+report.Details.Replace("\r\n"," / "));
    }
}
