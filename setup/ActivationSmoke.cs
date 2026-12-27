// Linked into a test-only build by test-activation.ps1. No installer or real
// panel process is used. The UI runs on a separate, never-shown Win32 desktop.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class Dashboard {
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetUserObjectInformation(IntPtr handle,int index,System.Text.StringBuilder value,int bytes,out int required);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct StartupInfo {
        internal int cb;
        internal string reserved,desktop,title;
        internal int x,y,width,height,cols,rows,fill,flags;
        internal short show,reservedBytes;
        internal IntPtr reservedData,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { internal IntPtr process,thread;internal int pid,tid; }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string exe,System.Text.StringBuilder args,IntPtr sa,IntPtr ta,bool inherit,
        int flags,IntPtr env,string dir,ref StartupInfo info,out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr handle,out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle,int code);

    static readonly string testDir=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string outputLog=Path.Combine(testDir,"activation.log");
    static bool simulateExplorer, firstSetup, completed;
    static void Record(string message){ File.AppendAllText(outputLog,message+Environment.NewLine); }
    static void Abort(Exception error){ Record("FAIL "+error); Environment.Exit(1); }
    static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
        Record("PASS "+message);
    }

    [STAThread] public static int Main(string[] args){
        if(args.Length>1 || (args.Length==1 && args[0]!="--tray" && args[0]!="--setup" && args[0]!="--no-shell"))return 2;
        string name=new DirectoryInfo(testDir).Name;
        var current=new System.Text.StringBuilder(256);int bytes;
        if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,current,current.Capacity*2,out bytes))Abort(new Win32Exception());
        if(current.ToString()!=name)return RunPrivate(name,String.Join(" ",args));
        firstSetup=args.Length==1 && args[0]=="--setup";
        simulateExplorer=args.Length==0 || args[0]!="--no-shell";
        if(!simulateExplorer)args=new[]{"--tray"};
        db=Path.Combine(testDir,"profiles.json");
        Application.ThreadException+=delegate(object sender,System.Threading.ThreadExceptionEventArgs e){Abort(e.Exception);};
        try{return App.Main(args);}catch(Exception e){Abort(e);return 1;}
    }
    static int RunPrivate(string name,string args){
        // Secondary launches join the same desktop to exercise real HWND_MESSAGE
        // routing. Each test build gets its own desktop, endpoint and mutex.
        var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0xC7,IntPtr.Zero);
        if(desktop==IntPtr.Zero)Abort(new Win32Exception());
        try{
            var info=new StartupInfo{cb=Marshal.SizeOf(typeof(StartupInfo)),desktop=name};ProcessInfo process;
            var cmd=new System.Text.StringBuilder("\""+Application.ExecutablePath+"\" "+args);
            if(!CreateProcess(Application.ExecutablePath,cmd,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,testDir,ref info,out process))Abort(new Win32Exception());
            try{
                if(WaitForSingleObject(process.process,30000)!=0){
                    TerminateProcess(process.process,1);WaitForSingleObject(process.process,1000);
                    Abort(new TimeoutException("Message loop failed to exit"));
                }
                int code;
                if(!GetExitCodeProcess(process.process,out code))Abort(new Win32Exception());
                return code;
            }finally{CloseHandle(process.thread);CloseHandle(process.process);}
        }finally{CloseDesktop(desktop);}
    }

    readonly Timer steps=new Timer{Interval=125};
    int phase;
    Process relay;
    public Dashboard():this(true,false){
        StartTray();
        steps.Tick+=delegate{try{Dispatch();}catch(Exception e){Abort(e);}};
        FormClosed+=delegate{Check(completed,"panel closed cleanly");steps.Dispose();};
        steps.Start();
    }
    void Launch(string args){
        relay=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){UseShellExecute=false,WorkingDirectory=testDir});
    }
    void TrayClick(MouseButtons button){
        typeof(NotifyIcon).GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic)
            .Invoke(tray,new object[]{new MouseEventArgs(button,1,0,0,0)});
    }
    void ClickX(){
        foreach(Control item in captionBar.Controls){
            var button=item as Button;
            if(button!=null && (button.AccessibleName??"").StartsWith(simulateExplorer?"Hide in tray":"Exit Liverpool",StringComparison.Ordinal)){
                button.PerformClick();return;
            }
        }
        throw new Exception("Missing close button");
    }
    void Dispatch(){
        if(relay!=null){
            if(!relay.HasExited)return;
            Check(relay.ExitCode==0,"shortcut process exited at step "+phase);
            relay.Dispose();relay=null;return;
        }
        int setups=0;Form dialog=null;
        foreach(Form f in Application.OpenForms)if(f.Modal && f.Text.Contains("GPU setup")){setups++;dialog=f;}
        if(!simulateExplorer){
            Check(!TrayReady && Visible,"--tray shows panel without Explorer");
            completed=true;steps.Stop();ClickX();return;
        }
        if(firstSetup){
            if(phase==0){
                if(setups==0)return;
                Check(setups==1 && Visible,"--setup on first launch");phase++;dialog.Close();return;
            }
            Check(setups==0 && Visible,"setup dismissal leaves panel open");
            completed=true;steps.Stop();Close();return;
        }
        switch(phase++){
        case 0:
            Check(TrayReady && !Visible,"--tray starts hidden");
            TrayClick(MouseButtons.Right);Check(!Visible,"right click alone leaves panel hidden");
            TrayClick(MouseButtons.Left);break;
        case 1:
            Check(Visible,"single left click opens panel");ClickX();Check(!Visible,"X hides in tray");Launch("--tray");break;
        case 2: Check(!Visible,"second --tray keeps panel hidden");Launch("");break;
        case 3: Check(Visible,"shortcut restores hidden panel");WindowState=FormWindowState.Minimized;Launch("");break;
        case 4: Check(Visible && WindowState==FormWindowState.Normal,"shortcut restores minimized panel");ClickX();Launch("--setup");break;
        case 5: Check(Visible && setups==1,"setup shortcut restores hidden panel and opens setup");Launch("--setup");break;
        case 6: Check(setups==1,"repeated setup keeps one dialog");dialog.Close();break;
        case 7: Check(setups==0,"setup window closed");ClickX();break;
        case 8:
            Check(!Visible,"tray exit while hidden");completed=true;steps.Stop();
            foreach(ToolStripItem item in tray.ContextMenuStrip.Items)if(item.Text=="Exit"){item.PerformClick();return;}
            throw new Exception("Missing Exit action");
        default:throw new Exception("Unexpected test step");
        }
    }
}
