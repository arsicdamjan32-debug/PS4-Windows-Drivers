using System;
using System.IO;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Forms;

partial class Dashboard {
    Label cacheSize;Button purge,measure;
    static readonly Regex bucket=new Regex("^[a-f0-9]{2}$",RegexOptions.CultureInvariant);
    static readonly Regex blob=new Regex("^[a-f0-9]{62}$",RegexOptions.CultureInvariant);
    // Mesa disk_cache_os.c on Windows. Only named blobs, never recursive deletion.
    internal static string CacheSummary(string root){
        if(!Directory.Exists(root))return "Shared cache folder absent or unavailable.";
        int count;DateTime latest;
        long bytes=CacheBytes(root,false,out count,out latest);
        return count==0?"No recognized cache files.":count+(count==1?" file":" files")+"    /    "+(bytes/1048576.0).ToString("N2")+" MiB    /    Last write "+latest.ToString("u");
    }
    internal static long CacheBytes(string root,bool clear){
        int count;DateTime latest;
        return CacheBytes(root,clear,out count,out latest);
    }
    static long CacheBytes(string root,bool clear,out int count,out DateTime latest){
        count=0;latest=DateTime.MinValue;
        long total=0;
        if(!Directory.Exists(root))return 0;
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked cache folders are unsupported.");
        foreach(var dir in new DirectoryInfo(root).EnumerateDirectories()){
            if(!bucket.IsMatch(dir.Name) || (dir.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var file in dir.EnumerateFiles()){
                if(!blob.IsMatch(file.Name) || (file.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                if(clear)file.Delete();
                else{
                    total+=file.Length;count++;
                    if(file.LastWriteTimeUtc>latest)latest=file.LastWriteTimeUtc;
                }
            }
        }
        return total;
    }
    async void CheckCache(bool clear){
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"mesa_shader_cache");
        if(clear && (active!=null || !dev.CanRender))return;
        if(clear && MessageBox.Show(this,"Clear shared Mesa shader entries for this Windows user? Close all games first. The next launch may stutter as shaders rebuild.\n\n"+root,"Clear shader cache",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        measure.Enabled=purge.Enabled=false;cacheSize.Text="Checking Mesa files…";
        try{
            long size=await Task.Run(()=>{if(clear)CacheBytes(root,true);return CacheBytes(root,false);});
            cacheSize.Text="Shared Mesa shader files    /    "+(size/1048576.0).ToString("N1")+" MiB";
            purge.Enabled=size>0 && dev.CanRender && active==null;
        }catch(Exception e){cacheSize.Text=e.Message;}
        finally{measure.Enabled=true;}
    }
}
