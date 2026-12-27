using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Keep shortcut activation separate from the privileged command-line entry
// points. These two messages can only reveal an existing window or setup UI.
internal sealed class PanelActivation : NativeWindow, IDisposable {
    const string InstanceName=@"Local\Liverpool.Graphics.Panel";
    const string Endpoint="Liverpool.Graphics.Panel.Activation.v1";
    const int Reveal=0x8001, RevealSetup=0x8002;
    static readonly IntPtr MessageOnly=new IntPtr(-3); // HWND_MESSAGE
    Dashboard window;
    bool pending,pendingSetup;

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string className,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);

    PanelActivation(){CreateHandle(new CreateParams{Parent=MessageOnly,Caption=Endpoint});}
    public void Dispose(){DestroyHandle();}

    static int Forward(bool setup){
        // A shortcut can arrive between mutex creation and window creation.
        // The endpoint is created before device enumeration and UI startup.
        for(int i=0;i<40;i++){
            var target=FindWindowEx(MessageOnly,IntPtr.Zero,null,Endpoint);
            if(target==IntPtr.Zero){Thread.Sleep(50);continue;}
            int pid;
            if(GetWindowThreadProcessId(target,out pid)==0)continue;
            try{
                using(var p=Process.GetProcessById(pid)){
                    if(!String.Equals(p.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))break;
                    AllowSetForegroundWindow(pid);
                }
            }catch(ArgumentException){continue;}
            catch(InvalidOperationException){continue;}
            catch(System.ComponentModel.Win32Exception){break;}
            if(PostMessage(target,setup?RevealSetup:Reveal,IntPtr.Zero,IntPtr.Zero))return 0;
        }
        MessageBox.Show("Another copy of Liverpool is still open. Choose Exit from its tray menu, then try this shortcut again.","Liverpool");
        return 1;
    }

    protected override void WndProc(ref Message m){
        if((m.Msg==Reveal || m.Msg==RevealSetup) && m.WParam==IntPtr.Zero && m.LParam==IntPtr.Zero){
            if(window==null){pending=true;pendingSetup|=m.Msg==RevealSetup;}
            else window.ShowPanel(m.Msg==RevealSetup);
            return;
        }
        base.WndProc(ref m);
    }

    internal static int Run(string[] args){
        bool tray=args.Length==1 && args[0]=="--tray";
        bool setup=args.Length==1 && args[0]=="--setup";
        bool first;
        using(var mutex=new Mutex(false,InstanceName,out first)){
            if(!first)return tray?0:Forward(setup);
            using(var endpoint=new PanelActivation())
            using(var dashboard=new Dashboard()){
                endpoint.window=dashboard;
                if(setup || endpoint.pending)
                    dashboard.BeginInvoke((MethodInvoker)delegate{dashboard.ShowPanel(setup || endpoint.pendingSetup);});
                if(tray && dashboard.TrayReady){
                    // Run(Form) shows the main window automatically. A tray
                    // launch must stay hidden until a deliberate activation.
                    dashboard.FormClosed+=delegate{Application.ExitThread();};
                    Application.Run();
                }else Application.Run(dashboard);
            }
        }
        return 0;
    }
}
