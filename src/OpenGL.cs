using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Run in a separate copy of the panel. An ICD load failure or user-mode crash
// must leave the diagnostic UI alive. The installed-driver test runs from Panel, away from game DLLs.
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
    // A clear can pass without a usable GLSL compiler or draw path. Exercise
    // the GL 2.0 compatibility context with a minimal program and two swaps.
    [DllImport("opengl32.dll",ExactSpelling=true)] static extern IntPtr wglGetProcAddress(string name);
    [DllImport("opengl32.dll")] static extern void glBegin(uint mode);
    [DllImport("opengl32.dll")] static extern void glVertex2f(float x,float y);
    [DllImport("opengl32.dll")] static extern void glColor3f(float r,float g,float b);
    [DllImport("opengl32.dll")] static extern void glEnd();
    delegate uint Shader(uint kind);
    delegate uint ProgramId();
    delegate void Source(uint id,int count,ref IntPtr text,IntPtr length);
    delegate void Operation(uint id);
    delegate void Attach(uint program,uint shader);
    delegate void Query(uint id,uint key,out int status);
    static T Entry<T>(string name) where T:class {
        IntPtr ptr=wglGetProcAddress(name);
        long addr=ptr.ToInt64();
        if(addr==-1 || (addr>=0 && addr<=3))throw new EntryPointNotFoundException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr,typeof(T));
    }
    static bool Program(){
        uint program=Entry<ProgramId>("glCreateProgram")();
        if(program==0)return false;
        var src=new[]{"#version 110\nvoid main(){gl_Position=gl_Vertex;gl_FrontColor=gl_Color;}",
                      "#version 110\nvoid main(){gl_FragColor=gl_Color;}"};
        int ok;
        for(int i=0;i<2;i++){
            uint shader=Entry<Shader>("glCreateShader")(i==0?0x8B31u:0x8B30u);
            if(shader==0)return false;
            IntPtr p=Marshal.StringToHGlobalAnsi(src[i]);
            try{Entry<Source>("glShaderSource")(shader,1,ref p,IntPtr.Zero);}finally{Marshal.FreeHGlobal(p);}
            Entry<Operation>("glCompileShader")(shader);
            Entry<Query>("glGetShaderiv")(shader,0x8B81,out ok);
            if(ok==0)return false;
            Entry<Attach>("glAttachShader")(program,shader);
            Entry<Operation>("glDeleteShader")(shader);
        }
        Entry<Operation>("glLinkProgram")(program);
        Entry<Query>("glGetProgramiv")(program,0x8B82,out ok);
        if(ok==0)return false;
        Entry<Operation>("glUseProgram")(program);
        Entry<Operation>("glDeleteProgram")(program); // Released with this one-shot context.
        return glGetError()==0;
    }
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
                string renderer=TextOf(0x1F01);
                bool software=renderer.IndexOf("softpipe",StringComparison.OrdinalIgnoreCase)>=0 || renderer.IndexOf("llvmpipe",StringComparison.OrdinalIgnoreCase)>=0 || renderer=="GDI Generic";
                Console.WriteLine("OpenGL x64 {0} / {1} / PS4 ICD loaded {2}{3}",version,renderer,icd,software?" / CPU rendering":"");
                if(version.Length<2 || version[0]<'2' || version[0]>'9')return 4;
                if(!Program())return 8;
                for(int i=0;i<2;i++){
                    glClearColor(0,1,0,1);glClear(0x4000);
                    glColor3f(i,0,1-i);glBegin(4);
                    glVertex2f(-1,-1);glVertex2f(1,-1);glVertex2f(0,1);glEnd();
                    uint pixel;glReadPixels(f.ClientSize.Width/2,f.ClientSize.Height/2,1,1,0x1908,0x1401,out pixel);
                    uint error=glGetError();
                    if(error!=0 || (pixel&0xffffff)!=(i==0?0xff0000u:0xffu)){
                        Console.WriteLine("Frame {0} error 0x{1:X4} pixel 0x{2:X8} size {3}",i,error,pixel,f.ClientSize);return 5;
                    }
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
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    internal static int Dispatch(string option){
        SetErrorMode(3); // No critical-error or crash dialog blocking our child.
        if(option=="--probe-gl")return Test();
        var msg=new System.Text.StringBuilder(512);
        int result;
        switch(option){
            case "--probe-vk": result=Gpu.VulkanTest(0,msg);break;
            case "--probe-vk-host": result=Gpu.VulkanTest(1,msg);break;
            case "--probe-draw": result=Gpu.DrawTest(0,msg);break;
            case "--probe-dx": result=Gpu.PresentTest(0,msg);break;
            case "--probe-dx-host": result=Gpu.PresentTest(1,msg);break;
            case "--probe-warp": result=Gpu.PresentTest(2,msg);break;
            default:return 7;
        }
        Console.WriteLine(msg.ToString());return result==1?0:1;
    }
    internal static string RunChild(string probe="gl"){
        var info=new ProcessStartInfo(Application.ExecutablePath,"--probe-"+probe){UseShellExecute=false,RedirectStandardOutput=true,WorkingDirectory=Environment.SystemDirectory,CreateNoWindow=true};
        using(var proc=Process.Start(info)){
            var output=proc.StandardOutput.ReadToEndAsync();
            if(!proc.WaitForExit(20000)){
                try{proc.Kill();}catch(InvalidOperationException){}
                return "Timeout after 20 seconds. Check the driver before retrying.";
            }
            string[] reason={"Pixel readback and swap calls passed (GLSL)","No display context","Pixel format failed","WGL context failed","OpenGL 2.0 unavailable","Pixel test failed","Swap failed","OpenGL component unavailable","GLSL compilation or link failed"};
            int code=proc.ExitCode;
            string text=output.Wait(1000)?output.Result.Trim():"";
            string status=probe=="gl" && code>=0 && code<reason.Length?reason[code]:
                code==0?"Passed":code==1?"Failed":"Probe exit 0x"+code.ToString("X8");
            return status+"    "+text;
        }
    }
}
