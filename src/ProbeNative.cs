using System;
using System.Runtime.InteropServices;
using System.Text;

// Explicit cdecl is required for the 32-bit build of Gpu.cpp.
internal static partial class Gpu {
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int DrawTest(int host, StringBuilder text);
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int PresentTest(int host, StringBuilder text);
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int Dx12Test(int host,StringBuilder text);
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int Dx9Test(int host,StringBuilder text);
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int VulkanTest(int host, StringBuilder text);
    [DllImport("LiverpoolGpu.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int DxInventory(StringBuilder text);
#if WOW_PROBE
    [STAThread]
    static int Main(string[] args){
        if(IntPtr.Size!=4 || args.Length!=1)return 7;
        switch(args[0]){
            case "--probe-gl":case "--probe-gl-host":case "--probe-vk":case "--probe-vk-host":
            case "--probe-dx":case "--probe-dx-host":case "--probe-dx9":case "--probe-dx9-host":case "--probe-inventory":
                try{return GlProbe.Dispatch(args[0]);}
                catch(Exception e){Console.WriteLine("32-bit probe failed ("+e.GetType().Name+").");return 1;}
            default:return 7;
        }
    }
#endif
}
