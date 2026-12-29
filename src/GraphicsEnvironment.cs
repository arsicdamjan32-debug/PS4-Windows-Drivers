using System;
using System.Text;

internal static class GraphicsEnvironment {
    static readonly string[] cleared={"MESA_GL_VERSION_OVERRIDE","MESA_GLSL_VERSION_OVERRIDE","MESA_LOADER_DRIVER_OVERRIDE",
        "LIBGL_ALWAYS_SOFTWARE","GALLIUM_DRIVER","PS4_GL_REQUIRE_GPU","PS4_GL_GDI","PS4_GL_BRIDGE_ONLY"};
    static readonly string[] preserved={"VK_DRIVER_FILES","VK_ICD_FILENAMES","VK_ADD_DRIVER_FILES",
        "VK_LOADER_DRIVERS_SELECT","VK_LOADER_DRIVERS_DISABLE","VK_LAYER_PATH","VK_ADD_LAYER_PATH","VK_INSTANCE_LAYERS"};
    static bool Present(Func<string,string> read,string name){return !String.IsNullOrEmpty(read(name));}
    internal static string Warning(Func<string,string> read){
        bool versions=Present(read,cleared[0]) || Present(read,cleared[1]),vulkan=false;
        foreach(string name in preserved)vulkan|=Present(read,name);
        return (versions?"Forced OpenGL version variables are set. Version strings cannot establish OpenGL 4.6 support.":"")+
            (vulkan?(versions?" ":"")+"Vulkan driver or layer overrides are set and preserved for Liverpool children.":"");
    }
    internal static string Describe(Func<string,string> read){
        var text=new StringBuilder();
        text.AppendLine("Known graphics environment");
        text.AppendLine("Status reflects this Liverpool process. Only known variable names and presence are shown. Values stay hidden.");
        string warning=Warning(read);
        if(warning.Length>0)text.AppendLine(warning);
        else text.AppendLine("No forced OpenGL version or Vulkan driver/layer overrides detected in this process.");
        text.AppendLine();
        foreach(string name in cleared)text.AppendLine(name+"    "+(Present(read,name)?"set":"unset")+"    /    inherited value cleared");
        foreach(string name in preserved)text.AppendLine(name+"    "+(Present(read,name)?"set":"unset")+"    /    inherited value preserved");
        text.AppendLine();
        text.AppendLine("Liverpool clears the listed inherited GL values for its games and probes. Profile settings may set their own values afterward.");
        text.AppendLine("External launches keep their inherited environment. This view cannot inspect another launcher's settings.");
        return text.ToString();
    }
    internal static string Advice(string loaders,Func<string,string> read){
        string warning=Warning(read);
        return loaders+". "+(warning.Length>0?warning+" Open Runtime details to review.":
            "Run GPU tests for x64 or Run x86 for older games. Verified launches can try the bundled loader when a system file is missing.");
    }
}

partial class Dashboard {
    void ShowGraphicsEnvironment(){
        Details("Graphics runtime and environment","System Vulkan loader files    "+LoaderState()+Environment.NewLine+
            "A present file still needs a successful graphics test for the game's architecture."+Environment.NewLine+Environment.NewLine+
            GraphicsEnvironment.Describe(Environment.GetEnvironmentVariable));
    }
}
