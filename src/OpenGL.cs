using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Run in a separate copy of the panel. An ICD load failure or user-mode crash
// must leave the diagnostic UI alive. Never ship or replace system opengl32.dll.
internal sealed class GlProbe : Form {
    protected override CreateParams CreateParams { get { var p=base.CreateParams;p.ClassStyle|=32;return p; } } // CS_OWNDC
    [StructLayout(LayoutKind.Explicit,Size=40)] struct PixelFormat {
        [FieldOffset(0)] internal ushort Size;
        [FieldOffset(2)] internal ushort Version;
        [FieldOffset(4)] internal uint Flags;
        [FieldOffset(9)] internal byte ColorBits;
        [FieldOffset(23)] internal byte DepthBits;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int ChoosePixelFormat(IntPtr dc,ref PixelFormat fmt);
    [DllImport("gdi32.dll")] static extern bool SetPixelFormat(IntPtr dc,int idx,ref PixelFormat fmt);
    [DllImport("gdi32.dll")] static extern bool SwapBuffers(IntPtr dc);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("opengl32.dll")] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32.dll")] static extern bool wglMakeCurrent(IntPtr dc,IntPtr gl);
    [DllImport("opengl32.dll")] static extern bool wglDeleteContext(IntPtr gl);
    [DllImport("opengl32.dll")] static extern IntPtr glGetString(uint name);
    [DllImport("opengl32.dll")] static extern uint glGetError();
    [DllImport("opengl32.dll")] static extern void glClearColor(float r,float g,float b,float a);
    [DllImport("opengl32.dll")] static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] static extern void glReadPixels(int x,int y,int w,int h,uint fmt,uint type,out uint pixel);
    static string TextOf(uint key){return Marshal.PtrToStringAnsi(glGetString(key))??"unknown";}
    internal static int Test(){
        using(var f=new GlProbe{FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,ClientSize=new Size(64,64),StartPosition=FormStartPosition.CenterScreen}){
            f.Show();Application.DoEvents();IntPtr hwnd=f.Handle,dc=GetDC(hwnd),gl=IntPtr.Zero;
            if(dc==IntPtr.Zero)return 1;
            try{
                var fmt=new PixelFormat{Size=40,Version=1,Flags=0x25,ColorBits=24,DepthBits=16};
                int idx=ChoosePixelFormat(dc,ref fmt);
                if(idx==0 || !SetPixelFormat(dc,idx,ref fmt))return 2;
                gl=wglCreateContext(dc);if(gl==IntPtr.Zero || !wglMakeCurrent(dc,gl))return 3;
                string version=TextOf(0x1F02);
                bool icd=GetModuleHandle("ps4gpu_gl.dll")!=IntPtr.Zero;
                Console.WriteLine("OpenGL x64 {0} / {1} / PS4 ICD loaded {2}",version,TextOf(0x1F01),icd);
                if(version.Length<2 || version[0]<'2' || version[0]>'9')return 4;
                for(int i=0;i<2;i++){
                    glClearColor(i,0,1-i,1);glClear(0x4000);
                    uint pixel;glReadPixels(32,32,1,1,0x1908,0x1401,out pixel);
                    if(glGetError()!=0 || (pixel&0xffffff)!=(i==0?0xff0000u:0xffu))return 5;
                    if(!SwapBuffers(dc))return 6;
                    Application.DoEvents();
                }
                return 0;
            }finally{
                if(gl!=IntPtr.Zero){wglMakeCurrent(IntPtr.Zero,IntPtr.Zero);wglDeleteContext(gl);}
                ReleaseDC(hwnd,dc);
            }
        }
    }
    internal static string RunChild(){
        var info=new ProcessStartInfo(Application.ExecutablePath,"--probe-gl"){UseShellExecute=false,RedirectStandardOutput=true,WorkingDirectory=Environment.SystemDirectory,CreateNoWindow=true};
        using(var proc=Process.Start(info)){
            var output=proc.StandardOutput.ReadToEndAsync();
            if(!proc.WaitForExit(15000)){
                try{proc.Kill();}catch(InvalidOperationException){}
                return "OpenGL x64 probe timed out after 15 seconds.";
            }
            string[] reason={"Pixel readback and swap calls passed","No display context","Pixel format failed","WGL context failed","OpenGL 2.0 unavailable","Pixel test failed","Swap failed","OpenGL component unavailable"};
            int code=proc.ExitCode;
            string text=output.Wait(1000)?output.Result.Trim():"";
            return (code>=0 && code<reason.Length?reason[code]:"Probe exit 0x"+code.ToString("X8"))+"    "+text;
        }
    }
}
partial class Dashboard {
    Button glButton;string lastGl="";
    async void ProbeGl(){
        if(active!=null || drawing || installing){notice.Text="Close the game or finish the current driver test first.";return;}
        var current=dev;glButton.Enabled=false;notice.Text="Checking x64 OpenGL in a separate process...";
        try{
            string value=await Task.Run(()=>GlProbe.RunChild());
            if(IsDisposed || current.Instance!=dev.Instance || current.Version!=dev.Version || current.Service!=dev.Service)return;
            lastGl=value;notice.Text=value;
            MessageBox.Show(this,value+Environment.NewLine+"A working desktop or software renderer alone cannot confirm PS4 acceleration.","OpenGL test");
        }catch(Exception e){if(!IsDisposed)notice.Text=lastGl=e.Message;}finally{if(!IsDisposed)glButton.Enabled=true;}
    }
}
