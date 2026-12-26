using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Inspect only the main EXE's normal imports. Never map a game image as code
// or load a library to check it. Ignore API sets, paths and arbitrary names.
internal static class GameCheck {
    struct Section { internal uint Address,Size,File; }
    static long Offset(Section[] sections,uint address,int length){
        foreach(var s in sections){
            if(address<s.Address)continue;
            long delta=address-s.Address;
            if(delta+length<=s.Size)return s.File+delta;
        }
        throw new InvalidDataException();
    }
    static readonly Regex runtime=new Regex(@"\A(?:msvcp\d{2,3}(?:_\w{1,8})?|msvcr\d{2,3}|vcruntime\d{2,3}(?:_1)?|concrt140|vcomp\d{2,3}|ucrtbase|d3dx(?:9|10|11)_\d\d|d3dcompiler_\d\d|d3d9|d3d11|d3d12|dxgi|xinput1_[34]|xaudio2_\d|opengl32|vulkan-1|libglesv2|libegl|libcocos2d|glew32|fmod)\.dll\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static string Scan(string exe){
        try{
            using(var r=new BinaryReader(new FileStream(exe,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))){
                var f=r.BaseStream;
                if(r.ReadUInt16()!=0x5a4d)throw new InvalidDataException();
                f.Position=60;f.Position=r.ReadUInt32();
                if(r.ReadUInt32()!=0x4550)throw new InvalidDataException();
                int machine=r.ReadUInt16(),count=r.ReadUInt16();f.Position+=12;
                int length=r.ReadUInt16();f.Position+=2;
                long header=f.Position;
                int magic=r.ReadUInt16();bool x64=magic==0x20b && machine==0x8664;
                if(!x64 && (magic!=0x10b || machine!=0x14c))throw new InvalidDataException();
                int dirs=x64?112:96;
                if(count==0 || count>96 || length<dirs+16)throw new InvalidDataException();
                f.Position=header+dirs-4;
                if(r.ReadUInt32()<2)return "No normal import table.";
                f.Position+=8;uint imports=r.ReadUInt32(),size=r.ReadUInt32();
                if(imports==0 || size==0)return "No normal import table.";
                f.Position=header+length;
                var sections=new Section[count];
                for(int i=0;i<count;i++){
                    f.Position+=12;
                    sections[i]=new Section{Address=r.ReadUInt32(),Size=r.ReadUInt32(),File=r.ReadUInt32()};
                    f.Position+=16;
                }
                var names=new List<string>();var missing=new List<string>();
                string dir=Path.GetDirectoryName(exe);
                string system=x64?Environment.SystemDirectory:Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
                bool ended=false;
                for(uint k=0;k<Math.Min(256u,size/20);k++){
                    f.Position=Offset(sections,checked(imports+k*20),20)+12;
                    uint name=r.ReadUInt32();if(name==0){ended=true;break;}
                    f.Position=Offset(sections,name,1);var raw=r.ReadBytes(64);
                    int n=Array.IndexOf(raw,(byte)0);if(n<5)continue;
                    string dll=Encoding.ASCII.GetString(raw,0,n).ToLowerInvariant();
                    if(!runtime.IsMatch(dll) || names.Contains(dll))continue;
                    names.Add(dll);
                    if(system.Length!=0 && !File.Exists(Path.Combine(dir,dll)) && !File.Exists(Path.Combine(system,dll)))missing.Add(dll);
                }
                if(!ended)return "Incomplete or oversized import list. Check the original game installation.";
                if(names.Count==0)return "No recognized direct graphics or runtime imports. Modules may load later.";
                return "Direct imports    "+String.Join(", ",names)+Environment.NewLine+
                    (system.Length==0?"System folder unavailable.":missing.Count==0?"Listed files found in game or system folder.":"Not found in game or system folder    "+String.Join(", ",missing));
            }
        }catch(Exception){return "Unable to check normal imports. Verify the executable and game installation.";}
    }
}
