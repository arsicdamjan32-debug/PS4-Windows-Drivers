using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("Liverpool Graphics")]
[assembly: AssemblyProduct("Liverpool Graphics")]
[assembly: AssemblyCompany("Liverpool community project")]
[assembly: AssemblyVersion("0.9.1.0")]
[assembly: AssemblyFileVersion("0.9.1.0")]

// The wizard runs this read-only check before offering shortcuts. Results are
// for navigation only. Driver consent always starts a fresh hardware scan.
internal static class SetupProbe {
    internal const int Offline=100, Ambiguous=101, Unavailable=102, NoRuntime=103;
    internal static int Describe(Device d){
        if(d.Ambiguous)return Ambiguous;
        if(!d.Found || d.Excluded)return Offline;
        int id;
        if(!int.TryParse(d.Id,out id) || (id!=9920 && id!=9922 && id!=9923 && id!=9924))return Offline;
        return id+(d.Edk?10000:0)+(d.TestMode?20000:0)+(d.Firmware?40000:0);
    }
    [DllImport("LiverpoolGpu.dll")] static extern int PrimaryMode(out Dashboard.Mode mode);
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckRuntime(){
        // Confirm the assemblies and native imports used on a normal start.
        // A stripped image can advertise .NET 4.8 but still omit these files.
        var serializer=new JavaScriptSerializer();
        if(serializer.Serialize(1)!="1")throw new InvalidDataException();
        using(var zip=new System.IO.Compression.ZipArchive(new MemoryStream(),System.IO.Compression.ZipArchiveMode.Create)){}
        Dashboard.Mode mode;PrimaryMode(out mode);
    }
    internal static int Run(){
        try{CheckRuntime();}catch(Exception){return NoRuntime;}
        try{return Describe(Device.Scan());}catch(Exception){return Unavailable;}
    }
}
