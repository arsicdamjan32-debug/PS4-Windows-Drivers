// Synthetic environment dictionaries and child process descriptions only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

internal static class GraphicsEnvironmentChecks {
    static readonly string[] versions={"MESA_GL_VERSION_OVERRIDE","MESA_GLSL_VERSION_OVERRIDE"};
    static readonly string[] vulkan={"VK_DRIVER_FILES","VK_ICD_FILENAMES","VK_ADD_DRIVER_FILES",
        "VK_LOADER_DRIVERS_SELECT","VK_LOADER_DRIVERS_DISABLE","VK_LAYER_PATH","VK_ADD_LAYER_PATH","VK_INSTANCE_LAYERS"};
    static Func<string,string> Read(Dictionary<string,string> values){
        return name=>{string value;return values.TryGetValue(name,out value)?value:null;};
    }
    internal static void Run(Action<bool,string> check){
        const string privateValue="PRIVATE-GRAPHICS-VALUE-C:\\private\\driver.json";
        var values=new Dictionary<string,string>{{versions[0],privateValue},{versions[1],"460"},
            {vulkan[0],privateValue},{"UNRELATED_PRIVATE_VARIABLE",privateValue}};
        string detail=GraphicsEnvironment.Describe(Read(values)),warning=GraphicsEnvironment.Warning(Read(values));
        check(detail.Contains(versions[0]+"    set    /    inherited value cleared") &&
            detail.Contains(versions[1]+"    set    /    inherited value cleared") &&
            warning.Contains("OpenGL 4.6 support"),"Diagnose both forced GL version names without claiming support");
        check(detail.Contains(vulkan[0]+"    set    /    inherited value preserved") && warning.Contains("Vulkan") &&
            warning.Contains("preserved"),"Explain preserved Vulkan driver and layer overrides");
        string advisor=GraphicsEnvironment.Advice("x64 present    /    x86 missing",Read(values));
        check(advisor.Contains("OpenGL 4.6 support") && advisor.Contains("Vulkan") && advisor.Contains("Runtime details") && advisor.Length<400,
            "Advisors show bounded GL-version and Vulkan-override guidance");
        check(!detail.Contains(privateValue) && !detail.Contains("460") && !detail.Contains("UNRELATED_PRIVATE_VARIABLE") && detail.Length<4096 &&
            detail.Contains("External launches keep their inherited environment"),"Environment details hide values and unrelated variables within a bounded report");
        check(values.Count==4 && values[versions[0]]==privateValue && values[vulkan[0]]==privateValue,
            "Environment diagnostics leave supplied values unchanged");
        foreach(string name in versions){
            var one=new Dictionary<string,string>{{name,privateValue}};
            check(GraphicsEnvironment.Warning(Read(one)).Contains("OpenGL 4.6 support"),"Warn for inherited "+name);
        }
        foreach(string name in vulkan){
            var one=new Dictionary<string,string>{{name,privateValue}};
            check(GraphicsEnvironment.Warning(Read(one)).Contains("Vulkan") &&
                GraphicsEnvironment.Describe(Read(one)).Contains(name+"    set    /    inherited value preserved"),
                "Diagnose inherited "+name);
        }
        values.Clear();values[versions[0]]="";
        check(GraphicsEnvironment.Warning(Read(values))=="" &&
            GraphicsEnvironment.Describe(Read(values)).Contains(versions[0]+"    unset"),"Empty graphics overrides produce no warning");
        var before=new Dictionary<string,string>();
        foreach(string name in versions)before[name]=Environment.GetEnvironmentVariable(name);
        foreach(string name in vulkan)before[name]=Environment.GetEnvironmentVariable(name);
        string actual=GraphicsEnvironment.Describe(Environment.GetEnvironmentVariable);
        check(actual.Contains("Known graphics environment") && actual.Length<4096,
            "Read the actual process environment through the bounded report");
        var game=new Game{Exe=Application.ExecutablePath};
        var info=game.BuildInfo(new[]{6,2,2,2,0,1},new int[RenderOptions.Count]);
        foreach(string name in versions)check(!info.EnvironmentVariables.ContainsKey(name),"Game BuildInfo removes inherited "+name);
        foreach(string name in vulkan)check(info.EnvironmentVariables[name]==before[name],"Game BuildInfo preserves inherited "+name);
        foreach(string probe in new[]{"gl","gl-host","gl-soft","vk","dx","dx9","dx12"}){
            var child=new ProcessStartInfo();
            foreach(string name in versions)child.EnvironmentVariables[name]=privateValue;
            foreach(string name in vulkan)child.EnvironmentVariables[name]=privateValue;
            GlProbe.PrepareEnvironment(child,probe,info);
            bool cleaned=true;foreach(string name in versions)cleaned&=!child.EnvironmentVariables.ContainsKey(name);
            bool kept=true;foreach(string name in vulkan)kept&=child.EnvironmentVariables[name]==privateValue;
            check(cleaned && kept,"Actual "+probe+" probe preparation clears GL versions and preserves Vulkan overrides");
        }
        bool unchanged=true;foreach(var item in before)unchanged&=Environment.GetEnvironmentVariable(item.Key)==item.Value;
        check(unchanged,"Graphics reports and child preparation leave the parent environment unchanged");
    }
}
