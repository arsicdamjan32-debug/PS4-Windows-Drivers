using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

partial class Dashboard {
    // A user chooses a specific game folder. The pair affects every application
    // in that folder until explicitly removed, including launches from Steam.
    // No game code is loaded, and this action never requests elevation.
    static string SoftwareFolder {get{return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\SoftwareGL"));}}
    static string SoftwareState {get{return Path.GetDirectoryName(db);}}
    static bool HasSoftwareReceipt(string exe){return File.Exists(SoftGlFiles.Receipt(SoftwareState,exe));}
    static bool ImportsOpenGl(string report){
        const string prefix="Direct imports    ";
        if(!report.StartsWith(prefix,StringComparison.Ordinal))return false;
        string first=report.Split('\r','\n')[0];
        return Array.Exists(first.Substring(prefix.Length).Split(','),s=>s.Trim().Equals("opengl32.dll",StringComparison.OrdinalIgnoreCase));
    }
    void ChangeSoftwareGl(Game game,bool undo){
        if(preview || game==null || game!=Selected || active!=null || installing || probing || drawing)return;
        string exe=game.Exe;
        string message=undo?
            "Remove Liverpool's two CPU OpenGL files from this game folder? Changed or replaced files will be left alone.":
            "Use CPU rendering for this x64 game? This can be slow and may not fix startup.\n\n"+
            "Liverpool will add two verified Mesa files. They stay in this folder and can affect all apps here, even when launched from Steam. " +
            "To undo, select this game and choose Check game > Undo CPU OpenGL.\n\n"+
            "Continue only for a trusted game that allows local graphics libraries. Do not use this with anti-cheat, online protection or integrity checks.";
        message+="\n\nClose the game first.\n"+exe+"\n\nopengl32.dll and ps4gpu_gl.dll";
        if(MessageBox.Show(this,message,undo?"Undo CPU OpenGL":"Add CPU OpenGL",MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        using(var files=new SoftGlFiles(exe,SoftwareState)){
            if(undo)files.Remove();
            else files.Add(SoftwareFolder,SoftGlFiles.Catalog());
        }
        notice.Text=undo?"CPU OpenGL removed. Launch normally to use the installed driver.":
            "CPU OpenGL added. Launch normally. To remove it, choose Check game > Undo CPU OpenGL.";
    }

    sealed class SoftGlFiles : IDisposable {
        // Publish the dependency first and the frontend last. Undo in reverse.
        static readonly string[] names={"ps4gpu_gl.dll","opengl32.dll"};
        const uint Read=0x80000000,Write=0x40000000,Delete=0x10000,OpenExisting=3,CreateNew=1;
        const uint NoFollow=0x00200000,DirectoryHandle=0x02000000;
        const string Prefix="Liverpool CPU OpenGL 1";
        readonly List<SafeFileHandle> locks=new List<SafeFileHandle>();
        readonly string exe,folder,receipt;
        [StructLayout(LayoutKind.Sequential,Pack=4)]
        struct FileInfoNative {
            internal uint Attributes;
            internal long Created,Accessed,Written;
            internal uint Volume,LengthHigh,LengthLow,Links,IdHigh,IdLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoNative metadata);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,uint capacity,uint flags);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,byte[] info,uint size);
        static Exception SystemError(){return new IOException("CPU OpenGL file operation failed. "+new Win32Exception(Marshal.GetLastWin32Error()).Message);}
        static string Digest(Stream input){
            input.Position=0;
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
        }
        internal static string Receipt(string state,string target){
            using(var key=new MemoryStream(Encoding.UTF8.GetBytes(Path.GetFullPath(target).ToUpperInvariant())))
                return Path.Combine(state,"softgl-"+Digest(key)+".txt");
        }
        internal static string[] Catalog(){
            var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("softgl.sha256");
            if(source==null)throw new IOException("This panel is missing the SoftwareGL catalog.");
            using(var reader=new StreamReader(source))return reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        }
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static bool Under(string path,string root){
            return !String.IsNullOrEmpty(root) && (Same(path,root) || path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase));
        }
        static void SafeTarget(string path){
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string panel=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if(path.Length<=3 || Under(path,windows) || Under(path,panel) || Under(path,SoftwareFolder) ||
               Same(path,Path.GetDirectoryName(panel)) || Same(path,profile) || Same(path,Path.GetDirectoryName(profile)) ||
               Same(path,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) || Same(path,Path.Combine(profile,"Downloads")))
                throw new IOException("Choose a dedicated game directory outside Windows, the panel and shared folders.");
            foreach(var key in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
                    Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ApplicationData}){
                string root=Environment.GetFolderPath(key);
                if(root.Length!=0 && (Same(path,root) || Under(path,Path.Combine(root,"Microsoft")) ||
                   Under(path,Path.Combine(root,"WindowsApps")) || Under(path,Path.Combine(root,"Common Files"))))
                    throw new IOException("Choose a dedicated local game folder.");
            }
        }
        // Pin the directory chain against rename while publishing or undoing.
        // Open the reparse point itself and reject aliases, junctions and links.
        void Pin(string path){
            string root=Path.GetPathRoot(path);
            if(root.Length!=3 || root[1]!=':' || root[2]!='\\' || path.IndexOf(':',2)>=0 || new DriveInfo(root).DriveType!=DriveType.Fixed)
                throw new IOException("CPU OpenGL needs a fixed local drive.");
            string current=root;
            foreach(string part in path.Substring(root.Length).Split('\\')){
                if(part.Length==0 || part.TrimEnd(' ','.')!=part)throw new IOException("Unsupported folder name.");
                current=Path.Combine(current,part);
                var h=CreateFile(current,0x80,3,IntPtr.Zero,OpenExisting,NoFollow|DirectoryHandle,IntPtr.Zero);
                if(h.IsInvalid)throw SystemError();
                locks.Add(h);
                Metadata(h,true);
            }
            var canonical=new StringBuilder(1024);
            uint length=GetFinalPathNameByHandle(locks[locks.Count-1],canonical,(uint)canonical.Capacity,0);
            if(length==0 || length>=canonical.Capacity || !Same(canonical.ToString(),@"\\?\"+path))
                throw new IOException("Use the full local folder name without links or drive aliases.");
        }
        static string Metadata(SafeFileHandle h,bool folder){
            FileInfoNative info;
            if(!GetFileInformationByHandle(h,out info))throw SystemError();
            if((info.Attributes&0x400)!=0 || ((info.Attributes&0x10)!=0)!=folder || (!folder && info.Links!=1))
                throw new IOException("CPU OpenGL cannot use links, junctions or shared file identities.");
            return info.Volume.ToString("X8")+info.IdHigh.ToString("X8")+info.IdLow.ToString("X8")+info.Created.ToString("X16");
        }
        internal SoftGlFiles(string target,string state){
            try{
                exe=Path.GetFullPath(target);
                if(!Same(exe,target) || !Same(Path.GetExtension(exe),".exe") || exe.IndexOf(':',2)>=0)
                    throw new IOException("Select the full path of a local game executable.");
                folder=Path.GetDirectoryName(exe);
                SafeTarget(folder);
                Pin(folder);
                // The state folder already exists when the game library is saved.
                Pin(state);
                receipt=Receipt(state,exe);
                Process[] running=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
                foreach(Process process in running)process.Dispose();
                if(running.Length!=0)throw new IOException("Close the game before changing CPU OpenGL.");
            }catch{Dispose();throw;}
        }
        public void Dispose(){foreach(var h in locks)h.Dispose();locks.Clear();}
        static FileStream Open(string path,bool create=false,bool remove=false){
            var h=CreateFile(path,Read|(create?Write:0U)|(create||remove?Delete:0U),create||remove?0U:1U,
                IntPtr.Zero,create?CreateNew:OpenExisting,NoFollow,IntPtr.Zero);
            if(h.IsInvalid){
                if(remove && Marshal.GetLastWin32Error()==2)return null;
                throw SystemError();
            }
            try{
                Metadata(h,false);
                return new FileStream(h,create?FileAccess.ReadWrite:FileAccess.Read);
            }catch{h.Dispose();throw;}
        }
        static void CheckGame(FileStream image,string path){
            var binary=new BinaryReader(image);
            if(binary.ReadUInt16()!=0x5a4d)throw new IOException("Expected a game executable.");
            image.Position=60;image.Position=binary.ReadUInt32();
            if(binary.ReadUInt32()!=0x4550 || binary.ReadUInt16()!=0x8664 || GameType(path)!="64-bit" || !ImportsOpenGl(GameCheck.Scan(path)))
                throw new IOException("This option requires an x64 executable that directly imports opengl32.dll.");
        }
        static void Retire(FileStream file){
            // Delete by the same exclusive handle whose identity and bytes were
            // checked. Never re-open the name to delete a possible replacement.
            if(!SetFileInformationByHandle(file.SafeFileHandle,4,new byte[]{1},1))throw SystemError();
        }
        static void Publish(FileStream file,string target){
            // Windows x64 FILE_RENAME_INFO, ReplaceIfExists=FALSE and no root
            // handle. A late collision fails without replacing either file.
            byte[] path=Encoding.Unicode.GetBytes(target);
            var info=new byte[24+path.Length];
            BitConverter.GetBytes(path.Length).CopyTo(info,16);path.CopyTo(info,20);
            if(!SetFileInformationByHandle(file.SafeFileHandle,3,info,(uint)info.Length))throw SystemError();
        }
        internal void Add(string source,string[] catalog){
            Pin(source);
            using(var image=Open(exe)){
                CheckGame(image,exe);
                foreach(string name in names){
                    string target=Path.Combine(folder,name);
                    if(File.Exists(target) || Directory.Exists(target))throw new IOException(name+" is already present. No existing file will be replaced.");
                }
                var staged=new FileStream[2];
                FileStream record=null;
                try{
                    // Only write to unique temporary names until both outputs
                    // match the panel's embedded catalog. No paths come from it.
                    string data=Prefix+"\n"+Path.GetFileName(receipt)+"\n";
                    for(int i=0;i<names.Length;i++){
                        string name=names[i];
                        using(var input=Open(Path.Combine(source,name))){
                            string hash=Digest(input);
                            if(!Array.Exists(catalog,line=>Same(line,hash+"  "+name)))
                                throw new IOException("The bundled "+name+" does not match this panel. Extract the complete kit again.");
                            var output=staged[i]=Open(Path.Combine(folder,".liverpool-"+Guid.NewGuid().ToString("N")+".tmp"),true);
                            input.Position=0;input.CopyTo(output);output.Flush(true);
                            if(Digest(output)!=hash)throw new IOException("The copied file failed verification.");
                            data+=Metadata(output.SafeFileHandle,false)+" "+hash+"\n";
                        }
                    }
                    // Flush the receipt first so an interrupted publish can
                    // still be undone. Close the OpenGL frontend last.
                    record=Open(receipt,true);
                    byte[] bytes=Encoding.ASCII.GetBytes(data);
                    record.Write(bytes,0,bytes.Length);record.Flush(true);
                    for(int i=0;i<names.Length;i++)Publish(staged[i],Path.Combine(folder,names[i]));
                }catch{
                    for(int i=staged.Length-1;i>=0;i--)if(staged[i]!=null)Retire(staged[i]);
                    if(record!=null)Retire(record);
                    throw;
                }finally{
                    foreach(var output in staged)if(output!=null)output.Dispose();
                    if(record!=null)record.Dispose();
                }
            }
        }
        internal void Remove(){
            // No packaged runtime or current game version is required for undo.
            // The receipt supplies identities and hashes, never deletion paths.
            using(var record=Open(receipt,false,true)){
                if(record==null || record.Length>512)throw new IOException("Missing or invalid Liverpool CPU OpenGL receipt.");
                var lines=new StreamReader(record,Encoding.ASCII).ReadToEnd().Split('\n');
                if(lines.Length!=5 || lines[0]!=Prefix || lines[1]!=Path.GetFileName(receipt) || lines[4]!="")
                    throw new IOException("The Liverpool CPU OpenGL receipt does not match this game.");
                var owned=new FileStream[2];
                try{
                    for(int i=0;i<names.Length;i++){
                        var file=owned[i]=Open(Path.Combine(folder,names[i]),false,true);
                        if(file==null)continue; // Missing, including an interrupted installation.
                        if(lines[i+2]!=Metadata(file.SafeFileHandle,false)+" "+Digest(file))
                            throw new IOException(names[i]+" has changed or been replaced. No game files were removed.");
                    }
                    for(int i=owned.Length-1;i>=0;i--)if(owned[i]!=null)Retire(owned[i]);
                    Retire(record);
                }finally{foreach(var file in owned)if(file!=null)file.Dispose();}
            }
        }
    }

    // The checks operate on a private fixture. Only inert text is copied as DLL
    // data. A renamed copy of the kit's x64 test supplies an actual import table,
    // and is never started.
    internal static void CheckSoftwareGl(string root,Action<bool,string> check){
        string scratch=Path.Combine(Path.GetFullPath(root),"softgl-"+Guid.NewGuid().ToString("N"));
        string game=Path.Combine(scratch,"Game"),kit=Path.Combine(scratch,"Kit");
        Directory.CreateDirectory(game);Directory.CreateDirectory(kit);
        string exe=Path.Combine(game,"Fixture"+Guid.NewGuid().ToString("N")+".exe");
        string gl=Path.Combine(game,"opengl32.dll"),icd=Path.Combine(game,"ps4gpu_gl.dll");
        string receipt=SoftGlFiles.Receipt(scratch,exe);
        var catalog=new List<string>();
        Func<Action,bool> rejected=action=>{try{action();return false;}catch(IOException){return true;}};
        Action install=delegate{using(var files=new SoftGlFiles(exe,scratch))files.Add(kit,catalog.ToArray());};
        Action undo=delegate{using(var files=new SoftGlFiles(exe,scratch))files.Remove();};
        try{
            File.Copy(Path.Combine(SoftwareFolder,"SoftGL.exe"),exe);
            foreach(string name in new[]{"opengl32.dll","ps4gpu_gl.dll"}){
                string test=Path.Combine(kit,name);File.WriteAllText(test,"fixture "+name);
                catalog.Add(Gpu.Digest(test)+"  "+name);
            }
            string original=Gpu.Digest(exe);
            File.WriteAllText(gl,"existing file");
            check(rejected(install) && !File.Exists(icd) && File.ReadAllText(gl)=="existing file","CPU OpenGL refuses existing files");
            File.Delete(gl);
            string saved=catalog[0];catalog[0]="invalid";
            check(rejected(install) && Directory.GetFiles(game).Length==1 && !File.Exists(receipt),"CPU OpenGL rolls back a mismatched package");
            catalog[0]=saved;install();
            check(File.Exists(receipt) && File.ReadAllText(gl)=="fixture opengl32.dll" && File.ReadAllText(icd)=="fixture ps4gpu_gl.dll" && Gpu.Digest(exe)==original,"CPU OpenGL installs only a verified pair");
            File.AppendAllText(gl," changed");
            check(rejected(undo) && File.Exists(icd) && File.Exists(receipt),"CPU OpenGL retains modified files");
            File.WriteAllText(gl,"fixture opengl32.dll");
            File.Move(gl,gl+".original");File.Copy(gl+".original",gl);
            check(rejected(undo) && File.Exists(gl) && File.Exists(icd),"CPU OpenGL retains an identical replacement");
            File.Delete(gl);File.Move(gl+".original",gl);undo();
            check(!File.Exists(receipt) && Directory.GetFiles(game).Length==1 && Gpu.Digest(exe)==original,"CPU OpenGL undo preserves game");
            install();File.Delete(gl);undo();
            check(!File.Exists(receipt) && !File.Exists(icd),"CPU OpenGL undo tolerates a missing file");
            File.WriteAllText(exe,"invalid image");
            check(rejected(install) && !File.Exists(gl) && !File.Exists(icd),"CPU OpenGL rejects invalid game image");
        }finally{
            foreach(string file in new[]{exe,gl,icd,gl+".original",receipt,Path.Combine(kit,"opengl32.dll"),Path.Combine(kit,"ps4gpu_gl.dll")})File.Delete(file);
            Directory.Delete(game);Directory.Delete(kit);Directory.Delete(scratch);
        }
    }
}
