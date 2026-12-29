using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// Run in a separate copy of the panel. An ICD load failure or user-mode crash
// must leave the diagnostic UI alive. Never probe a game directory.
internal sealed class GlProbe : Form {
    const uint DrawSwapGl=0x25; // PFD_DRAW_TO_WINDOW | PFD_DOUBLEBUFFER | PFD_SUPPORT_OPENGL
    const int OwnDC=0x20;
    protected override CreateParams CreateParams { get { var p=base.CreateParams;p.ClassStyle|=OwnDC;return p; } }
    protected override bool ShowWithoutActivation { get { return true; } }
    [StructLayout(LayoutKind.Explicit,Size=40)] struct PixelFormat {
        [FieldOffset(0)] internal ushort Size;
        [FieldOffset(2)] internal ushort Version;
        [FieldOffset(4)] internal uint Flags;
        [FieldOffset(8)] internal byte Type;
        [FieldOffset(9)] internal byte ColorBits;
        [FieldOffset(16)] internal byte AlphaBits;
        [FieldOffset(23)] internal byte DepthBits;
        [FieldOffset(24)] internal byte StencilBits;
    }
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] static extern int ChoosePixelFormat(IntPtr dc,ref PixelFormat fmt);
    [DllImport("gdi32.dll",SetLastError=true)] static extern int DescribePixelFormat(IntPtr dc,int idx,uint size,out PixelFormat fmt);
    [DllImport("gdi32.dll",SetLastError=true)] static extern bool SetPixelFormat(IntPtr dc,int idx,ref PixelFormat fmt);
    [DllImport("gdi32.dll",SetLastError=true)] static extern bool SwapBuffers(IntPtr dc);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll")] static extern void SetLastError(uint code);
    [DllImport("opengl32.dll",SetLastError=true)] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32.dll",SetLastError=true)] static extern bool wglMakeCurrent(IntPtr dc,IntPtr gl);
    [DllImport("opengl32.dll",SetLastError=true)] static extern bool wglDeleteContext(IntPtr gl);
    [DllImport("opengl32.dll")] static extern IntPtr glGetString(uint name);
    [DllImport("opengl32.dll")] static extern uint glGetError();
    [DllImport("opengl32.dll")] static extern void glClearColor(float r,float g,float b,float a);
    [DllImport("opengl32.dll")] static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] static extern void glViewport(int x,int y,int width,int height);
    [DllImport("opengl32.dll")] static extern void glReadPixels(int x,int y,int w,int h,uint fmt,uint type,out uint pixel);
    static string TextOf(uint key){return Marshal.PtrToStringAnsi(glGetString(key))??"unknown";}
    // A clear can pass without a usable GLSL compiler or draw path.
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
    delegate void InfoLog(uint id,int maxLength,out int length,StringBuilder text);
    static T Entry<T>(string name) where T:class {
        IntPtr ptr=wglGetProcAddress(name);
        long addr=ptr.ToInt64();
        if(addr==-1 || (addr>=0 && addr<=3))throw new EntryPointNotFoundException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr,typeof(T));
    }
    static bool Compiled(uint id,bool program){
        int ok;
        Entry<Query>(program?"glGetProgramiv":"glGetShaderiv")(id,program?0x8B82u:0x8B81u,out ok);
        if(ok!=0)return true;
        var text=new StringBuilder(384);
        int n;
        Entry<InfoLog>(program?"glGetProgramInfoLog":"glGetShaderInfoLog")(id,text.Capacity,out n,text);
        Console.WriteLine("{0} failed. {1}",program?"glLinkProgram":"glCompileShader",text);
        return false;
    }
    static bool Program(){
        uint program=Entry<ProgramId>("glCreateProgram")();
        if(program==0){Console.WriteLine("glCreateProgram returned zero.");return false;}
        var src=new[]{"#version 110\nvoid main(){gl_Position=gl_Vertex;gl_FrontColor=gl_Color;}",
                      "#version 110\nvoid main(){gl_FragColor=gl_Color;}"};
        for(int i=0;i<2;i++){
            uint shader=Entry<Shader>("glCreateShader")(i==0?0x8B31u:0x8B30u);
            if(shader==0){Console.WriteLine("glCreateShader returned zero.");return false;}
            IntPtr p=Marshal.StringToHGlobalAnsi(src[i]);
            try{Entry<Source>("glShaderSource")(shader,1,ref p,IntPtr.Zero);}finally{Marshal.FreeHGlobal(p);}
            Entry<Operation>("glCompileShader")(shader);
            if(!Compiled(shader,false))return false;
            Entry<Attach>("glAttachShader")(program,shader);
            Entry<Operation>("glDeleteShader")(shader);
        }
        Entry<Operation>("glLinkProgram")(program);
        if(!Compiled(program,true))return false;
        Entry<Operation>("glUseProgram")(program);
        Entry<Operation>("glDeleteProgram")(program); // Released with this one-shot context.
        uint error=glGetError();
        if(error!=0)Console.WriteLine("GLSL setup error 0x{0:X4}",error);
        return error==0;
    }

    // Flush before native calls so a hang or an ICD crash leaves its last step
    // in the parent. The .NET Framework can otherwise report a stale Win32 error.
    static void Step(string name){
        Console.WriteLine("@step "+name);Console.Out.Flush();SetLastError(0);
    }
    static readonly string IcdName=IntPtr.Size==4?"ps4gpu_gl32.dll":"ps4gpu_gl.dll";
    static bool IcdLoaded(){return GetModuleHandle(IcdName)!=IntPtr.Zero;}
    static int Failed(int code,string call){
        int error=Marshal.GetLastWin32Error();
        Console.WriteLine("{0} failed ({1}). PS4 ICD loaded {2}.",call,
            error==0?"no Win32 error supplied":"0x"+error.ToString("X8")+" "+new Win32Exception(error).Message,IcdLoaded());
        return code;
    }
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GlDeviceId(IntPtr dc,StringBuilder status);
    static bool IsSoftware(string renderer){
        return renderer.IndexOf("softpipe",StringComparison.OrdinalIgnoreCase)>=0 ||
               renderer.IndexOf("llvmpipe",StringComparison.OrdinalIgnoreCase)>=0 ||
               renderer.IndexOf("GDI Generic",StringComparison.OrdinalIgnoreCase)>=0;
    }
    // Verify the actual renderer string built by si_init_renderer_string and
    // the window's live miniport, including the two original Liverpool IDs.
    internal static bool Ps4Renderer(string renderer,bool icd,uint device){
        if(!icd || String.IsNullOrEmpty(renderer) || IsSoftware(renderer))return false;
        string name=device==0x9924?"AMD Gladius (PlayStation 4 Pro)":device==0x9923?"AMD Liverpool (PlayStation 4 Slim)":
            device==0x9922 || device==0x9920?"AMD Liverpool (PlayStation 4)":null;
        return name!=null && renderer.StartsWith(name+" (radeonsi, liverpool,",StringComparison.OrdinalIgnoreCase);
    }
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate uint PresentCount(uint index);
    static PresentCount Presenter(){
        IntPtr module=GetModuleHandle(IcdName);
        if(module==IntPtr.Zero)return null;
        IntPtr ptr=GetProcAddress(module,"PS4WglPresentCount");
        if(ptr==IntPtr.Zero)return null;
        var read=(PresentCount)Marshal.GetDelegateForFunctionPointer(ptr,typeof(PresentCount));
        return read(0)==0x50534701?read:null;
    }
    internal static bool Complete(uint start,uint queued,uint gpu,uint gdi,uint rejected,uint skipped,bool requireGpu){
        // A fresh process has only one test window. Require all queued frames
        // through our second swap, with no hidden errors or occluded presents.
        return queued>=start && queued-start>=2 && (ulong)gpu+gdi==queued && rejected==0 && skipped==0 && (!requireGpu || gdi==0);
    }
    static int ConfirmPresents(PresentCount read,uint start){
        Step("WGL window completion");
        bool strict=Environment.GetEnvironmentVariable("PS4_GL_BRIDGE_ONLY")=="1";
        var elapsed=Stopwatch.StartNew();
        while(elapsed.ElapsedMilliseconds<3000 && read(4)==0 && read(6)==0 && (ulong)read(2)+read(3)<read(1)){
            Application.DoEvents();System.Threading.Thread.Sleep(5);
        }
        uint queued=read(1),gpu=read(2),gdi=read(3),rejected=read(4),hr=read(5),skipped=read(6);
        Console.WriteLine("WGL queued {0}, GPU bridge {1}, GDI copies {2}, rejected {3}, skipped {4}, last error 0x{5:X8}.",queued,gpu,gdi,rejected,skipped,hr);
        if(!Complete(start,queued,gpu,gdi,rejected,skipped,strict))return 11;
        Console.WriteLine("WGL presentation confirmed.");return 0;
    }
    static int Draw(IntPtr dc,Size size,bool host){
        Step("glGetString");
        string version=TextOf(0x1F02),renderer=TextOf(0x1F01);
        bool software=IsSoftware(renderer),icd=IcdLoaded();
        Console.WriteLine((IntPtr.Size==4?"OpenGL x86 ":"OpenGL x64 ")+"{0} / {1} / PS4 ICD loaded {2}{3}",version,renderer,icd,software?" / CPU rendering":"");
        PresentCount count=null;
        if(!host){
            if(!icd || software){Console.WriteLine("Check the matching PS4 ICD and live WDDM Stage 8.");return 10;}
            Step("PS4 WGL adapter check");
            var status=new StringBuilder(512);
            uint id=GlDeviceId(dc,status);
            Console.WriteLine(status.ToString());
            if(!Ps4Renderer(renderer,icd,id))return 10;
            count=Presenter();
            if(count==null){Console.WriteLine("Update the PS4 OpenGL ICD. WGL completion counters unavailable.");return 11;}
        }
        if(version.Length<2 || version[0]<'2' || version[0]>'9')return 4;
        Step("GLSL program");
        try{if(!Program())return 8;}
        catch(EntryPointNotFoundException ex){Console.WriteLine("wglGetProcAddress failed for "+ex.Message);return 8;}
        uint start=count==null?0:count(1);
        glViewport(0,0,size.Width,size.Height);
        for(int i=0;i<2;i++){
            Step("GLSL draw and readback");
            glClearColor(0,1,0,1);glClear(0x4000);
            glColor3f(i,0,1-i);glBegin(4);
            glVertex2f(-1,-1);glVertex2f(1,-1);glVertex2f(0,1);glEnd();
            uint pixel;glReadPixels(size.Width/2,size.Height/2,1,1,0x1908,0x1401,out pixel);
            uint error=glGetError();
            if(error!=0 || (pixel&0xffffff)!=(i==0?0xff0000u:0xffu)){
                Console.WriteLine("Frame {0} error 0x{1:X4} pixel 0x{2:X8} size {3}",i,error,pixel,size);return 5;
            }
            Step("SwapBuffers");
            if(!SwapBuffers(dc))return Failed(6,"SwapBuffers");
            Application.DoEvents();
        }
        return host?0:ConfirmPresents(count,start);
    }
    // ChoosePixelFormat can prefer a closer GDI format over an available ICD
    // format. Inspect the advertised hardware options before committing the DC.
    const uint generic=0x40; // PFD_GENERIC_FORMAT
    internal static int IcdRank(uint flags,int type,int color,int depth,int stencil,int minDepth,int minStencil){
        if(type!=0 || (flags&(DrawSwapGl|generic))!=DrawSwapGl || color<24 || depth<16)return 0;
        // The two-triangle probe has no stencil dependency. Prefer full depth,
        // but retain a usable ICD if the only exact match is a GDI format.
        return depth>=minDepth && stencil>=minStencil?2:1;
    }
    static int PreferIcd(IntPtr dc,int chosen,PixelFormat request){
        PixelFormat fmt;
        int count=DescribePixelFormat(dc,chosen,request.Size,out fmt);
        if(count<=0 || count>4096 || (fmt.Flags&generic)==0)return chosen;
        int best=0;
        for(int i=1;i<=count;i++){
            if(DescribePixelFormat(dc,i,request.Size,out fmt)==0)continue;
            int rank=IcdRank(fmt.Flags,fmt.Type,fmt.ColorBits,fmt.DepthBits,fmt.StencilBits,request.DepthBits,request.StencilBits);
            if(rank==2){best=i;break;}
            if(rank==1 && best==0)best=i;
        }
        if(best==0)return chosen;
        Console.WriteLine("Windows chose generic PFD #{0}. Trying ICD PFD #{1}.",chosen,best);
        return best;
    }
    int Attempt(PixelFormat request,ref int previous,bool host){
        Show();Application.DoEvents();
        IntPtr hwnd=Handle;
        Step("GetDC");
        IntPtr dc=GetDC(hwnd);
        if(dc==IntPtr.Zero)return Failed(1,"GetDC");
        int result=3;
        IntPtr context=IntPtr.Zero;
        bool current=false;
        try{
            Step("ChoosePixelFormat");
            int idx=ChoosePixelFormat(dc,ref request);
            if(idx==0)return Failed(2,"ChoosePixelFormat");
            if(!host)idx=PreferIcd(dc,idx,request);
            if(idx==previous)return 2; // The alternate request mapped to the same rejected format.
            previous=idx;
            PixelFormat actual;
            Step("DescribePixelFormat");
            if(DescribePixelFormat(dc,idx,request.Size,out actual)==0)return Failed(2,"DescribePixelFormat");
            Console.WriteLine("PFD #{0} RGBA {1}/{2} Z{3} S{4} flags 0x{5:X}.",idx,actual.ColorBits,actual.AlphaBits,actual.DepthBits,actual.StencilBits,actual.Flags);
            if(actual.Type!=0 || (actual.Flags&DrawSwapGl)!=DrawSwapGl){Console.WriteLine("No double-buffered RGBA window format.");return 2;}
            Step("SetPixelFormat");
            if(!SetPixelFormat(dc,idx,ref actual))return Failed(2,"SetPixelFormat");
            Step("wglCreateContext");
            context=wglCreateContext(dc);
            if(context==IntPtr.Zero)return Failed(3,"wglCreateContext");
            Step("wglMakeCurrent");
            current=wglMakeCurrent(dc,context);
            result=current?Draw(dc,ClientSize,host):Failed(3,"wglMakeCurrent");
        }finally{
            if(current){
                Step("wglMakeCurrent(NULL)");
                if(!wglMakeCurrent(IntPtr.Zero,IntPtr.Zero))result=Failed(9,"wglMakeCurrent(NULL)");
            }
            if(context!=IntPtr.Zero){
                Step("wglDeleteContext");
                if(!wglDeleteContext(context))result=Failed(9,"wglDeleteContext");
            }
            ReleaseDC(hwnd,dc);
        }
        return result;
    }
    internal static int Test(bool host){
        // Let the Windows OpenGL dispatcher initialize before GDI chooses a PFD.
        // Keep this module reference for the lifetime of the short-lived child.
        Step("LoadLibraryEx(opengl32)");
        IntPtr runtime=LoadLibraryEx(Path.Combine(Environment.SystemDirectory,"opengl32.dll"),IntPtr.Zero,0x800);
        if(runtime==IntPtr.Zero)return Failed(7,"LoadLibraryEx(opengl32)");
        if(GetModuleHandle("opengl32.dll")!=runtime){Console.WriteLine("Unexpected local OpenGL runtime.");return 7;}
        int previous=0,first=0;
        // Each window can have its pixel format set only once. Prefer the format
        // exercised by SoftGL and retry the older 24/16 format on a fresh HWND.
        foreach(var request in new[]{
            new PixelFormat{Size=40,Version=1,Flags=DrawSwapGl,ColorBits=32,AlphaBits=8,DepthBits=24,StencilBits=8},
            new PixelFormat{Size=40,Version=1,Flags=DrawSwapGl,ColorBits=24,DepthBits=16}}){
            using(var form=new GlProbe{FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,ClientSize=new Size(64,64),StartPosition=FormStartPosition.CenterScreen}){
                int result=form.Attempt(request,ref previous,host);
                if(result!=2 && result!=3)return result;
                if(first==0)first=result;
            }
        }
        return first;
    }
    // The pinned native probes share a D3D11 adapter check. Change only its
    // advice for D3D12. A real D3D11 UMD query in the inventory stays intact.
    internal static string AdapterFailure(string probe,string text){
        if(probe=="dx12")text=text.Replace("PS4 D3D11 needs full WDDM.","PS4 D3D12 needs full WDDM.")
            .Replace("Check D3D11 driver registration.","Check D3D12 driver registration.");
        if(probe=="dx9")text=text.Replace("PS4 D3D11 needs full WDDM.","PS4 D3D9 needs full WDDM.")
            .Replace("Check D3D11 driver registration.","Check D3D9 driver registration.");
        // The native 512-WCHAR result can end partway through an adapter name,
        // especially when a private Vulkan loader also reported a Win32 error.
        int list=text.LastIndexOf(" / DXGI [",StringComparison.Ordinal);
        if(list>=0 && !text.EndsWith("]",StringComparison.Ordinal))
            text=text.TrimEnd(' ', ',')+" ... (adapter list truncated)]";
        return text;
    }
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    internal static int Dispatch(string option){
        SetErrorMode(3); // No critical-error or crash dialog blocking our child.
        if(option=="--probe-gl" || option=="--probe-gl-host")return Test(option=="--probe-gl-host");
        var msg=new System.Text.StringBuilder(512);
        int result;
        switch(option){
            case "--probe-vk": result=Gpu.VulkanTest(0,msg);break;
            case "--probe-vk-host": result=Gpu.VulkanTest(1,msg);break;
            case "--probe-inventory": result=Gpu.DxInventory(msg);break;
            case "--probe-draw": result=Gpu.DrawTest(0,msg);break;
            case "--probe-dx":case "--probe-dx-host":{
                int target=option=="--probe-dx"?0:1;
                result=Gpu.DrawTest(target,msg);
                if(result!=1)break;
                string draw=msg.ToString();msg.Clear();
                result=Gpu.PresentTest(target,msg);
                Console.WriteLine(draw+"    /    "+msg.ToString());return result==1?0:1;
            }
            case "--probe-dx12": result=Gpu.Dx12Test(0,msg);break;
            case "--probe-dx12-host": result=Gpu.Dx12Test(1,msg);break;
            case "--probe-dx12-warp": result=Gpu.Dx12Test(2,msg);break;
            case "--probe-dx9": result=Gpu.Dx9Test(0,msg);break;
            case "--probe-dx9-host": result=Gpu.Dx9Test(1,msg);break;
            case "--probe-warp": result=Gpu.PresentTest(2,msg);break;
            default:return 7;
        }
        Console.WriteLine(result==1?msg.ToString():AdapterFailure(option.Substring("--probe-".Length),msg.ToString()));
        return result==1?0:1;
    }
#if !WOW_PROBE
    // This comparison launches only the kit's native test. The panel never loads
    // its app-local DLL pair, and --probe-gl-soft is deliberately not dispatched.
    static string Software(){
        string dir=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\SoftwareGL"));
        string[] names={"SoftGL.exe","opengl32.dll","ps4gpu_gl.dll"};
        var held=new FileStream[names.Length];
        try{
            var manifest=Assembly.GetExecutingAssembly().GetManifestResourceStream("softgl.sha256");
            if(manifest==null)return "Unavailable. This panel has no embedded SoftwareGL catalog.";
            string[] lines;
            using(var reader=new StreamReader(manifest))lines=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length!=names.Length)return "Failed. Incomplete SoftwareGL catalog.";
            for(int i=0;i<names.Length;i++){
                string file=Path.Combine(dir,names[i]);
                if(!File.Exists(file))return "Unavailable. Extract the matching SoftwareGL folder beside Panel.";
                // Keep read-only handles until the child exits. Only the explicitly
                // named files are allowed, and the hashes come from the panel.
                held[i]=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
                string expected=Gpu.Digest(file)+"  "+names[i];
                if(!Array.Exists(lines,line=>line.Equals(expected,StringComparison.OrdinalIgnoreCase)))
                    return "Failed. SoftwareGL catalog mismatch for "+names[i]+".";
            }
            return Execute(new ProcessStartInfo(Path.Combine(dir,names[0]),"direct"),"gl-soft");
        }catch(IOException){return "Unavailable. Check the matching SoftwareGL folder beside Panel.";}
        catch(UnauthorizedAccessException){return "Unavailable. Cannot read the SoftwareGL files.";}
        catch(Win32Exception ex){return "Failed to start SoftGL.exe. Win32 error "+ex.NativeErrorCode+".";}
        finally{foreach(var stream in held)if(stream!=null)stream.Dispose();}
    }
    internal static string RunChild(string probe="gl",ProcessStartInfo game=null,bool wow=false){
        if(!wow)return probe=="gl-soft"?Software():Execute(new ProcessStartInfo(Application.ExecutablePath,"--probe-"+probe),probe,game);
        if(probe!="gl" && probe!="vk" && probe!="dx" && probe!="dx9" && probe!="gl-host" && probe!="vk-host" && probe!="dx-host" && probe!="dx9-host")
            return "Unavailable. 32-bit probes cover OpenGL, Vulkan, Direct3D 11 and Direct3D 9.";
        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Win32");
        string[] names={"Probe.exe","LiverpoolGpu.dll"};
        var held=new FileStream[names.Length];
        try{
            var manifest=Assembly.GetExecutingAssembly().GetManifestResourceStream("probe32.sha256");
            if(manifest==null)return "Unavailable. Extract the panel with its 32-bit probe catalog.";
            using(var reader=new StreamReader(manifest)){
                for(int i=0;i<names.Length;i++){
                    string path=Path.Combine(dir,names[i]);
                    held[i]=File.OpenRead(path);
                    if(!String.Equals(reader.ReadLine(),Gpu.Digest(path)+"  "+names[i],StringComparison.OrdinalIgnoreCase))
                        return "Failed. Mismatched 32-bit probe component. Extract the matching kit.";
                }
                if(reader.ReadLine()!=null)return "Failed. Unexpected 32-bit probe catalog.";
            }
            return Execute(new ProcessStartInfo(Path.Combine(dir,names[0]),"--probe-"+probe),probe,game);
        }catch(IOException){return "Unavailable. Check the matching Panel\\Win32 folder.";}
        catch(UnauthorizedAccessException){return "Unavailable. Cannot read 32-bit probe files.";}
        catch(Win32Exception e){return "Failed to run x86 probe. Check WOW64 and .NET Framework. Win32 error "+e.NativeErrorCode+".";}
        finally{foreach(var f in held)if(f!=null)f.Dispose();}
    }
    internal static void PrepareEnvironment(ProcessStartInfo info,string probe,ProcessStartInfo game=null){
        bool software=probe=="gl-soft",gl=probe=="gl" || probe=="gl-host";
        RenderOptions.Clean(info);
        if(software || gl)Game.ConfigureGl(info,probe=="gl");
        if(game!=null && !software)RenderOptions.CopyToProbe(game,info);
        if(probe=="dx" || probe=="dx12" || probe=="dx9" || probe=="draw")info.EnvironmentVariables["AMDGPU_WDDM_RENDER_ON_CPU"]="0";
    }
    static string Execute(ProcessStartInfo info,string probe,ProcessStartInfo game=null){
        bool software=probe=="gl-soft";
        info.UseShellExecute=false;info.RedirectStandardOutput=true;info.RedirectStandardError=software;
        info.WorkingDirectory=Environment.SystemDirectory;info.CreateNoWindow=true;
        bool gl=probe=="gl" || probe=="gl-host";
        PrepareEnvironment(info,probe,game);
        using(var proc=Process.Start(info)){
            var output=proc.StandardOutput.ReadToEndAsync();
            var errors=software?proc.StandardError.ReadToEndAsync():null;
            bool timeout=!proc.WaitForExit(20000);
            if(timeout){
                try{proc.Kill();}catch(InvalidOperationException){}
                proc.WaitForExit(1000);
            }
            string text=output.Wait(1000)?output.Result.Trim():"";
            string last="";
            if(gl){
                var details=new StringBuilder();
                foreach(string line in text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                    if(line.StartsWith("@step ",StringComparison.Ordinal))last=line.Substring(6);
                    else details.Append(line).Append(' ');
                }
                text=details.ToString().Trim();
                if(last.Length!=0)last=" During "+last+".";
            }
            if(timeout)return "Timeout after 20 seconds."+last+" "+text;
            int code=proc.ExitCode;
            // The separately pinned WOW64 probe may predate the formatter.
            if(code==1 && !gl && !software)text=AdapterFailure(probe,text);
            if(software){
                if(code==0 && text.Contains("softpipe") && text.Contains("PASS bootstrap"))
                    return "Passed    CPU rendering only. "+text.Split('\n')[0].Trim()+". GLSL draw, readback and swaps passed.";
                string detail=errors.Wait(1000)?errors.Result.Trim():"";
                return "Failed    CPU OpenGL test exit 0x"+code.ToString("X8")+". "+(detail.Length>384?detail.Substring(0,384):detail);
            }
            string[] reason={"Pixel readback and swap calls passed (GLSL)","No display context","Pixel format failed","WGL setup failed","OpenGL 2.0 unavailable","Pixel test failed","Swap failed","OpenGL component unavailable","GLSL compilation or link failed","WGL cleanup failed","Failed    PS4 OpenGL hardware route unconfirmed.","Failed    WGL presentation incomplete."};
            string status=gl && code>=0 && code<reason.Length?reason[code]:
                code==0?"Passed":code==1?"Failed":"Probe exit 0x"+code.ToString("X8")+"."+last;
            return status+"    "+text;
        }
    }
#endif
}
