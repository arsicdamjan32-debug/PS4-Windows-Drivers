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
    static readonly string[] cpuPlacements={"All allowed CPUs","Leave CPU 0 free","One L2 group"};
    struct CpuPolicy {
        internal int Priority,Placement;
        internal CpuPolicy(int priority,int placement){Priority=priority;Placement=placement;}
        internal bool Stock {get{return Priority==0 && Placement==0;}}
        internal string Summary {get{return cpuPriorities[Priority]+"   /   "+cpuPlacements[Placement];}}
    }
    static string CpuPath(string id){
        if(Array.IndexOf(cpuIds,id)<0)throw new InvalidDataException("Unknown PS4 CPU profile.");
        return Path.Combine(Path.GetDirectoryName(db),"cpu-"+id+".txt");
    }
    static CpuPolicy ReadCpuPolicy(string id){
        try{
            var path=CpuPath(id);
            if(!File.Exists(path))return new CpuPolicy();
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,2)){
                int priority=file.ReadByte()-'0',placement=file.ReadByte()-'0';
                if((uint)priority<=2 && (uint)placement<=2 && file.ReadByte()==-1)return new CpuPolicy(priority,placement);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return new CpuPolicy();
    }
    static void SaveCpuPolicy(string id,CpuPolicy policy){
        string path=CpuPath(id);
        if((uint)policy.Priority>2 || (uint)policy.Placement>2)throw new InvalidDataException("Invalid CPU profile.");
        if(policy.Stock){if(File.Exists(path))File.Delete(path);return;}
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,new[]{(byte)('0'+policy.Priority),(byte)('0'+policy.Placement)});
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static CpuPolicy EffectiveCpuPolicy(Game game,CpuPolicy model){
        // An explicit per-game choice owns both fields. Preserve existing game profiles.
        return game.Priority!=0 || game.ReserveCpu ? new CpuPolicy(game.Priority,game.ReserveCpu?1:0) : model;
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
    void ApplyCpuPolicy(Device current,Game game){
        var policy=EffectiveCpuPolicy(game,ReadCpuPolicy(current.Id));
        if(policy.Stock){lastGame+="    CPU scheduling    Windows defaults";UpdateTestSummary();return;}
        bool skipped=false;
        string affinity="inherited",level="inherited";
        if(policy.Placement!=0){
            affinity="unchanged";
            try{
                // Never widen a child mask inherited from Windows or a job object.
                active.Refresh();
                ulong allowed=unchecked((ulong)active.ProcessorAffinity.ToInt64());
                ulong mask=CpuTarget(policy.Placement,allowed,policy.Placement==2?DetectL2(allowed):0);
                if(mask!=0){active.ProcessorAffinity=new IntPtr(unchecked((long)mask));affinity=CpuList(mask);}
                else skipped=true;
            }catch(InvalidOperationException){skipped=true;}catch(System.ComponentModel.Win32Exception){skipped=true;}
        }
        if(policy.Priority!=0){
            level="unchanged";
            try{
                active.PriorityClass=policy.Priority==1?ProcessPriorityClass.BelowNormal:ProcessPriorityClass.AboveNormal;
                level=cpuPriorities[policy.Priority];
            }catch(InvalidOperationException){skipped=true;}catch(System.ComponentModel.Win32Exception){skipped=true;}
        }
        lastGame+="    CPU priority    "+level+"    /    Affinity    "+affinity;
        if(skipped)notice.Text="Windows skipped one or more CPU settings. Check Last launch.";
        UpdateTestSummary();
    }

    readonly Button[] cpuPriorityButtons=new Button[3],cpuPlacementButtons=new Button[3];
    Label cpuModel,cpuUsage,cpuLogical,cpuGroup,cpuPriorityHint,cpuPlacementHint;
    Button cpuRestore;
    CpuPolicy cpuSelection;
    string cpuIdentity="";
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
    void BuildCpu(){
        var p=pages[9];
        Caption(p,"CPU scheduling",0,0,430,42,16,white,true);
        cpuRestore=ActionButton(p,"Reset CPU settings",600,4,175,delegate{SetCpu(new CpuPolicy());});
        ActionButton(p,"Game profiles",787,4,173,delegate{SelectPage(1);},true);
        cpuModel=Caption(p,"",0,42,955,34,10,muted);
        string[] titles={"SYSTEM CPU LOAD","ALLOWED LOGICAL CPUs","SHARED L2 GROUP"};
        var valuesOnPage=new Label[3];
        for(int n=0;n<3;n++){
            var tile=Card(p,324*n,88,312,91);
            Caption(tile,titles[n],16,8,283,27,9,muted,true);
            valuesOnPage[n]=Caption(tile,"",15,34,n==0?88:283,44,15,white,true);
            if(n==0){
                var plot=Card(tile,108,30,189,42);plot.Paint+=PaintCpuTrend;
                tips.SetToolTip(plot,"System CPU use over the last 60 samples");
                timer.Tick+=delegate{if(page==9 && WindowState!=FormWindowState.Minimized)plot.Invalidate();};
            }
            Card(tile,0,88,312,3).BackColor=n==0?hot:control;
        }
        cpuUsage=valuesOnPage[0];cpuLogical=valuesOnPage[1];cpuGroup=valuesOnPage[2];
        values[2].TextChanged+=delegate{if(page==9)cpuUsage.Text=values[2].Text;};
        for(int row=0;row<2;row++){
            var block=Card(p,0,193+132*row,960,119);
            var heading=Card(block,0,0,238,119);heading.BackColor=raised;
            Caption(heading,row==0?"Game priority":"CPU affinity",16,5,205,51,12,white,true);
            Caption(heading,row==0?"Scheduling preference":"Logical processor selection",16,51,204,53,10,muted);
            var hint=Caption(block,"",255,59,684,54,10,muted);
            if(row==0)cpuPriorityHint=hint;else cpuPlacementHint=hint;
            for(int i=0;i<3;i++){
                int index=i;
                if(row==0)cpuPriorityButtons[i]=ActionButton(block,cpuPriorities[i],255+232*i,16,221,
                    delegate{SetCpu(new CpuPolicy(index,cpuSelection.Placement));});
                else cpuPlacementButtons[i]=ActionButton(block,cpuPlacements[i],255+232*i,16,221,
                    delegate{SetCpu(new CpuPolicy(cpuSelection.Priority,index));});
            }
        }
        var footer=Card(p,0,458,960,76);Card(footer,0,0,3,76).BackColor=hot;
        Caption(footer,"Profile scope",16,4,166,66,11,white,true);
        Caption(footer,"Changes apply to new game launches on this model. Selecting a priority or leaving CPU 0 free in Game profiles overrides both settings. Clean launch skips CPU changes.",189,3,754,70,10,muted);
    }
    void SetCpu(CpuPolicy selection){
        if(!LaunchDevice(dev) || dev.Id!=cpuIdentity || preview)return;
        SaveCpuPolicy(dev.Id,selection);UpdateCpu();
        notice.Text="Saved for "+dev.Name+". Changes apply on the next profiled launch.";
    }
    string CpuReport(){
        if(!LaunchDevice(dev))return "CPU scheduling    Console unavailable";
        return "CPU model profile    "+dev.Id+"    /    "+ReadCpuPolicy(dev.Id).Summary+"    /    Panel CPUs    "+CpuList(AllowedCpus());
    }
    void UpdateCpu(){
        if(cpuModel==null)return;
        bool enabled=LaunchDevice(dev);
        cpuIdentity=enabled?dev.Id:"";
        cpuSelection=enabled && !preview?ReadCpuPolicy(dev.Id):new CpuPolicy();
        // Off-screen UI captures use simulated topology, never the build PC's CPU count.
        ulong allowed=enabled?(preview?0xffUL:AllowedCpus()):0,l2=enabled && preview?0xf0UL:DetectL2(allowed);
        cpuUsage.Text=values[2].Text;
        cpuLogical.Text=allowed!=0?CpuCount(allowed).ToString():"Unavailable";
        cpuGroup.Text=l2!=0?"CPUs "+CpuList(l2):"Unavailable";
        cpuModel.Text=enabled?dev.Name+"     /     AMD Jaguar     /     PCI 1002:"+dev.Id+(preview?"     /     Simulated preview":""):"Connect a supported PS4 with a working display driver to edit CPU settings.";
        cpuRestore.Enabled=enabled && !cpuSelection.Stock;
        for(int i=0;i<3;i++){
            cpuPriorityButtons[i].Enabled=enabled;
            cpuPlacementButtons[i].Enabled=enabled && (i==0 || CpuTarget(i,allowed,l2)!=0);
            cpuPriorityButtons[i].BackColor=cpuSelection.Priority==i?hot:control;
            cpuPlacementButtons[i].BackColor=cpuSelection.Placement==i?hot:control;
        }
        cpuPriorityHint.Text=cpuSelection.Priority==2?"Prioritize the game over normal tasks. Test for audio glitches or input lag.":
            cpuSelection.Priority==1?"Give other normal tasks preference. Useful when running a game in the background.":
            "Let Windows manage the game process priority. Only the game launched here is affected.";
        cpuPlacementHint.Text=!enabled?"Affinity options depend on the logical CPUs available to the game.":
            !cpuPlacementButtons[cpuSelection.Placement].Enabled?"Saved affinity unavailable. The game keeps its Windows CPU mask.":
            cpuSelection.Placement==1?"Exclude logical CPU 0 from the game. Other processes can still use any available CPU.":
            cpuSelection.Placement==2?"Try one group of four CPUs for lightly threaded games. This can slow down games that use more threads.":
            "Keep the allowed CPU mask. One L2 group needs two complete groups reported by Windows.";
        tips.SetToolTip(cpuLogical,"Allowed logical CPUs    "+CpuList(allowed));
        tips.SetToolTip(cpuGroup,l2==0?"Needs two complete four-CPU L2 groups in the Windows topology.":"Optional L2 group    "+CpuList(l2));
    }
    internal void CheckCpu(Action<bool,string> check){
        if(!preview)throw new InvalidOperationException();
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
    }
}
