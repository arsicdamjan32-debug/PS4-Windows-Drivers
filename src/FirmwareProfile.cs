// SPDX-License-Identifier: MIT
// Read-only decoder for the two NvRead slots in 42EDK II
// Ps4Pkg/Library/Ps4ConfigLib/Ps4ConfigLib.c (v1, 512-byte sectors).
using System;
using System.Globalization;
using System.IO;
using System.Text;

internal sealed class FirmwareProfile {
    const int SlotBytes=32*512,ImageBytes=2*SlotBytes;
    internal string Mode {get;private set;}
    internal int Fixed {get;private set;}
    internal int[] Curve {get;private set;}
    internal int Slot {get;private set;}
    internal int Valid {get;private set;}
    internal ulong Sequence {get;private set;}
    string cpu="Unspecified",gpu="Unspecified",vram="Unspecified",single="Unspecified",io="Unspecified",disk="Unspecified";
    internal string Policy {get{
        return Mode=="curve"?"Custom curve":Mode=="fixed"?"Fixed    "+Fixed+" °C":"Automatic";
    }}
    // Only validated fields reach the report. Exclude paths, boot order,
    // identifiers and arbitrary text, even for a correctly checksummed file.
    internal string Summary {get{
        return "42EDK II saved settings    /    Slot "+(Slot+1)+"    /    Record "+Sequence+"    /    "+Valid+" valid\n"+
            "Fan    "+Policy+(Mode=="curve"?"    /    "+String.Join(", ",Curve)+" at 50, 60, 70, 75, 80 °C":"")+"\n"+
            "CPU target    "+cpu+"    /    GPU target    "+gpu+"    /    VRAM    "+vram+"\n"+
            "Single CPU    "+single+"    /    I/O core    "+io+"    /    Disk NMI    "+disk+"\n"+
            "Saved copy only. The active settings on this boot may differ.";
    }}
    static uint Crc(byte[] b,int at,int size,bool header){
        uint crc=0xffffffff;
        for(int i=0;i<size;i++){
            crc^=header && i>=28?0u:b[at+i];
            for(int bit=0;bit<8;bit++)crc=(crc>>1)^((crc&1)==0?0u:0xedb88320u);
        }
        return ~crc;
    }
    internal static FirmwareProfile Open(string file){
        using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(s.Length!=ImageBytes)throw new InvalidDataException("Select a complete 32 KiB ps4setup.nv copy.");
            byte[] data=new byte[ImageBytes];
            int used=0;
            while(used<data.Length){
                int n=s.Read(data,used,data.Length-used);
                if(n==0)throw new EndOfStreamException("Incomplete 42EDK II settings copy.");
                used+=n;
            }
            return Decode(data);
        }
    }
    internal static FirmwareProfile Decode(byte[] b){
        if(b==null || b.Length!=ImageBytes)throw new InvalidDataException("Invalid 42EDK II settings size.");
        var profile=new FirmwareProfile();int length=0;
        for(int i=0;i<2;i++){
            int pos=i*SlotBytes;
            if(Encoding.ASCII.GetString(b,pos,8)!="PS4SETUP" || BitConverter.ToUInt32(b,pos+8)!=1)continue;
            uint bytes=BitConverter.ToUInt32(b,pos+12);
            if(bytes>=8192 || BitConverter.ToUInt32(b,pos+28)!=Crc(b,pos,32,true) ||
               BitConverter.ToUInt32(b,pos+24)!=Crc(b,pos+512,(int)bytes,false))continue;
            ulong serial=BitConverter.ToUInt64(b,pos+16);
            if(profile.Valid==0 || serial>profile.Sequence){profile.Slot=i;profile.Sequence=serial;length=(int)bytes;}
            profile.Valid++;
        }
        if(profile.Valid==0)throw new InvalidDataException("Neither 42EDK II slot has a valid version, length and checksum.");
        profile.Parse(Encoding.ASCII.GetString(b,profile.Slot*SlotBytes+512,length));
        return profile;
    }
    static InvalidDataException Invalid(){return new InvalidDataException("Unrecognized settings in the newest 42EDK II record. No settings were applied.");}
    static int Number(string text,int low,int high){
        int n;
        if(text.Length>4 || !Int32.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out n) || n<low || n>high)throw Invalid();
        return n;
    }
    static string Flag(string text){
        switch(text){case "on":return "On";case "off":return "Off";default:throw Invalid();}
    }
    // Accept the canonical FormatConfig output for these keys. Unsupported
    // values must never silently turn into measured clocks or safe limits.
    void Parse(string text){
        if(text.IndexOf('\0')>=0)throw Invalid();
        foreach(string line in text.Split('\n')){
            string item=line.Trim(' ','\t','\r');
            if(item.Length==0 || item[0]=='#')continue;
            int eq=item.IndexOf('=');if(eq<=0)continue;
            string key=item.Substring(0,eq).TrimEnd(' ','\t');
            string value=item.Substring(eq+1).TrimStart(' ','\t');
            switch(key){
                case "fan":if(value!="fixed" && value!="auto" && value!="curve")throw Invalid();Mode=value;break;
                case "fan.threshold":Fixed=Number(value,45,85);break;
                case "fan.curve":
                    var fields=value.Split(',');if(fields.Length!=5)throw Invalid();
                    Curve=new int[5];for(int i=0;i<5;i++)Curve[i]=Number(fields[i].Trim(' '),0,100);break;
                case "oc.cpu":
                    if(value=="off"){cpu="Off";break;}
                    int mhz=Number(value,1700,2100);if(mhz%100!=0)throw Invalid();cpu=mhz+" MHz";break;
                case "oc.gpu":gpu=value=="off"?"Off":Number(value,801,1000)+" MHz";break;
                case "gpu.vram":
                    if(value=="auto"){vram="Auto";break;}
                    int mem=Number(value,256,2048);if((mem&(mem-1))!=0)throw Invalid();vram=mem+" MiB";break;
                case "hv.onecpu":single=Flag(value);break;
                case "hv.iocore":io=Flag(value);break;
                case "hv.disknmi":disk=Flag(value);break;
            }
        }
        if(Mode==null || (Mode=="curve" && Curve==null) || (Mode=="fixed" && Fixed==0))throw Invalid();
    }
    static bool InvalidText(string data){
        try{new FirmwareProfile().Parse(data);return false;}catch(InvalidDataException){return true;}
    }
    static bool InvalidImage(byte[] data){
        try{Decode(data);return false;}catch(InvalidDataException){return true;}
    }
    internal static FirmwareProfile Check(Action<bool,string> check){
        // Independent little-endian test vectors, calculated using zlib.crc32.
        byte[] first=Convert.FromBase64String("UFM0U0VUVVABAAAAJQAAAAEAAAAAAAAAx1tEeqW+L2lmYW49YXV0bwpodi5vbmVjcHU9b2ZmCmdwdS52cmFtPWF1dG8K");
        byte[] second=Convert.FromBase64String("UFM0U0VUVVABAAAAgQAAAAIAAAAAAAAA9hMToGPGSpNmYW49Y3VydmUKZmFuLnRocmVzaG9sZD03NQpmYW4uY3VydmU9ODAsNzAsNDAsMCwxMDAKb2MuY3B1PTIxMDAKb2MuZ3B1PW9mZgpncHUudnJhbT01MTIKaHYub25lY3B1PW9uCmh2LmlvY29yZT1vZmYKaHYuZGlza25taT1vbgo=");
        byte[] b=new byte[ImageBytes];
        check(InvalidImage(null) && InvalidImage(new byte[ImageBytes-1]) && InvalidImage(new byte[ImageBytes+1]) && InvalidImage(b),"Reject missing, torn, oversized and empty settings");
        Array.Copy(first,b,32);Array.Copy(first,32,b,512,first.Length-32);
        Array.Copy(b,0,b,SlotBytes,SlotBytes);
        check(Decode(b).Slot==0 && Decode(b).Mode=="auto","Equal 42EDK II sequences select the first slot");
        Array.Copy(second,0,b,SlotBytes,32);Array.Copy(second,32,b,SlotBytes+512,second.Length-32);
        var profile=Decode(b);
        check(profile.Slot==1 && profile.Valid==2 && profile.Sequence==2 && profile.Curve[2]==40 && profile.Summary.Contains("2100 MHz") &&
            profile.Summary.Contains("512 MiB"),"Read newest valid firmware curve and saved clock targets");
        bool protectedBytes=true;
        for(int i=0;i<second.Length;i++){
            int pos=SlotBytes+i+(i<32?0:480);
            b[pos]^=1;var older=Decode(b);b[pos]^=1;
            protectedBytes&=older.Slot==0 && older.Valid==1 && older.Sequence==1;
        }
        check(protectedBytes,"Check every header and payload byte, fall back to the uncorrupted slot");
        foreach(string text in new[]{"fan=auto\0","fan=fixed","fan=curve","fan=full","fan=fixed\nfan.threshold=44","fan=fixed\nfan.threshold=86",
            "fan=curve\nfan.curve=0,1,2,3","fan=curve\nfan.curve=0,1,2,3,101","fan=auto\noc.cpu=2050","fan=auto\noc.gpu=1001",
            "fan=auto\ngpu.vram=300","fan=auto\nhv.onecpu=unknown"})check(InvalidText(text),"Reject unsupported firmware value");
        var fixedFan=new FirmwareProfile();fixedFan.Parse(" # comment\r\nfan = fixed\r\nfan.threshold=55\nboot.order=hidden-id\noc.cpu=off\noc.gpu=914");
        check(fixedFan.Fixed==55 && !fixedFan.Summary.Contains("hidden-id") && fixedFan.Summary.Contains("914 MHz"),"Saved fixed threshold with private keys omitted");
        return profile;
    }
}
