using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// For report export only. SetupAPI describes the historical Windows update,
// never the current binding, the helper's exit code or a Stage 8 receipt.
internal static class SetupLog {
    internal static string Summary(Device d){
        return Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"INF\setupapi.dev.log"),d);
    }
    internal static string Read(string path,Device d){
        if(d==null || !d.Found || d.Ambiguous || d.Excluded)return "";
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                // Bound both memory and work even if another install is appending.
                long size=file.Length,offset=Math.Max(0L,(size-524288)&~1L);
                int first=file.ReadByte(),second=file.ReadByte();
                Encoding encoding=first==255 && second==254?Encoding.Unicode:
                    first==254 && second==255?Encoding.BigEndianUnicode:Encoding.UTF8;
                file.Position=offset;
                var bytes=new byte[(int)(size-offset)];
                int used=0;
                while(used<bytes.Length){
                    int n=file.Read(bytes,used,bytes.Length-used);
                    if(n==0)return ""; // Rotated or truncated during the read.
                    used+=n;
                }
                return Parse(encoding.GetString(bytes).TrimStart('\uFEFF'),d);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return "";
    }
    static string Parse(string text,Device d){
        const string prefix="[Device Install (UpdateDriverForPlugAndPlayDevices) - ";
        string hardware=d.Hardware.Length>0?d.Hardware:d.Instance;
        string last="",line,package="",version="",end="",restart="";
        bool match=false;
        using(var reader=new StringReader(text))while((line=reader.ReadLine())!=null){
            if(line.StartsWith(">>>",StringComparison.Ordinal)){
                string header=line.Substring(3).Trim();
                if(!header.StartsWith("[",StringComparison.Ordinal))continue;
                match=false;
                if(!header.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || !header.EndsWith("]",StringComparison.Ordinal))continue;
                string id=header.Substring(prefix.Length,header.Length-prefix.Length-1);
                match=Device.Identify(id).Id==d.Id && hardware.StartsWith(id,StringComparison.OrdinalIgnoreCase) &&
                    (hardware.Length==id.Length || hardware[id.Length]=='&' || hardware[id.Length]=='\\');
                package=version=end=restart="";
                continue;
            }
            if(!match || line.Length>4096)continue;
            line=line.Trim();
            // Emit only an allowlist of fields. Never include the path, user,
            // device instance, command line, free text or intermediate warnings.
            if(line.StartsWith("ndv: INF path:",StringComparison.OrdinalIgnoreCase)){
                var file=Regex.Match(line,@"\\(ps4gpu|ps4dod)\.inf""?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                if(!file.Success){match=false;continue;}
                package="SetupAPI (last matching update)    "+file.Groups[1].Value.ToLowerInvariant()+".inf    ";
                last=package+"incomplete";
                continue;
            }
            if(package.Length==0)continue;
            if(line.StartsWith("ndv:",StringComparison.Ordinal)){
                var v=Regex.Match(line,@"^ndv:\s+Driver Version\s+-\s+([0-9]{1,5}(?:\.[0-9]{1,5}){3})$");
                if(v.Success)version=v.Groups[1].Value+"    ";
            }else if(line.StartsWith("dvi:",StringComparison.Ordinal) && line.Contains("Install Device: Restarting device completed.")){
                restart="    Device restart completed";
            }else if(line.StartsWith("<<<",StringComparison.Ordinal)){
                var time=Regex.Match(line,@"^<<<\s+Section end ([0-9]{4}/[0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{3})?)$");
                if(time.Success){end=time.Groups[1].Value;continue;}
                var status=Regex.Match(line,@"^<<<\s+\[Exit status: (SUCCESS|SUCCESS_REBOOT_REQUIRED|FAILURE(?:\(0x[0-9A-Fa-f]{1,8}\))?)\]$");
                if(status.Success && end!="")last=package+version+end+"    "+status.Groups[1].Value+restart;
                else last=package+"unconfirmed";
                match=false;
            }
        }
        return last;
    }
    internal static void Check(Action<bool,string> check){
        var pro=Device.Identify(@"PCI\VEN_1002&DEV_9924&REV_12\1");
        const string header=">>>  [Device Install (UpdateDriverForPlugAndPlayDevices) - PCI\\VEN_1002&DEV_9924&REV_12]\n";
        const string body=" cmd: private\n ndv: INF path: C:\\private\\ps4gpu.inf\n! sig: private\n ndv:   Driver Version - 1.1.0.8\n dvi:  Install Device: Restarting device completed.\n";
        const string end="<<<  Section end 2026/01/01 11:45:00.123\n<<<  [Exit status: SUCCESS]\n";
        string ok=header+body+end;
        check(Parse(ok,pro)=="SetupAPI (last matching update)    ps4gpu.inf    1.1.0.8    2026/01/01 11:45:00.123    SUCCESS    Device restart completed","Export only allowlisted Windows update evidence");
        check(Parse(ok+ok.Replace("9924","9923").Replace("SUCCESS","FAILURE"),pro)==Parse(ok,pro),"Ignore a different console in the SetupAPI tail");
        check(Parse(ok+header+end,pro)==Parse(ok,pro),"Never combine different SetupAPI sections");
        check(Parse(ok+header+body,pro).EndsWith("incomplete"),"Avoid stale success during a partial update");
        check(Parse(ok+ok.Replace("ps4gpu","ps4dod").Replace("SUCCESS","FAILURE(0xe0000228)"),pro).Contains("FAILURE(0xe0000228)"),"Retain the latest Windows update failure");
    }
}
