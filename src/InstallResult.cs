using System;
using System.ComponentModel;

// The elevated process must not write a log to a caller-supplied path. Send
// phase + error through the existing process handle, even across UAC. No
// successful Newdev call is inferred from a previous binding or a log file.
internal static class InstallResult {
    internal enum Step { Prepare=1, Signing, Check, Windows, Inspect, Publish, Verify, Commit, Restore, Finish }
    const int Tag=0x4C000000, RebootFlag=0x01000000;
    internal const int PreviousState=Tag|10, NotReady=Tag|11, ExistingRequest=Tag|12;
    internal static int WithRestart(int exit,bool reboot){
        if(!reboot)return exit;
        if(exit==0)return 3;
        return exit==Install.InstalledRequest?Tag|RebootFlag|exit:exit|RebootFlag;
    }
    internal static int Result(int exit){
        if((exit>>24)!=((Tag|RebootFlag)>>24))return exit;
        int result=exit&~RebootFlag;
        if(result==(Tag|Install.InstalledRequest))return Install.InstalledRequest;
        return result==PreviousState || result==NotReady || result==ExistingRequest || Phase(result)>=Step.Inspect?result:exit;
    }
    internal static bool RestartRequired(int exit){return exit==3 || Result(exit)!=exit;}
    internal static bool Completed(int exit){return exit==0 || exit==3 || exit==Install.InstalledRequest;}
    internal static bool AfterWindows(int exit){
        exit=Result(exit);
        return Completed(exit) || exit==PreviousState || exit==NotReady || exit==ExistingRequest || Phase(exit)>=Step.Inspect;
    }
    // Preserve Win32, SetupAPI and common CLR HRESULTs, including native
    // codes 1, 2, 3 and 8 which overlap Liverpool's original exit values.
    static readonly uint[] Facility={0,0x80070000,0x80130000,0xe0000000,0x80000000,0x80090000,0xc0000000,0x800b0000};
    internal static int Failure(Step step,int error){
        int facility=Array.IndexOf(Facility,(uint)error&0xffff0000u);
        return Tag | ((int)step<<20) | ((facility<0?15:facility)<<16) | (error&0xffff);
    }
    internal static int Failure(Step step,Exception ex){
        var native=ex as Win32Exception;
        return Failure(step,native==null?ex.HResult:native.NativeErrorCode);
    }
    internal static Step Phase(int exit){
        int step=(exit>>20)&15;
        return (exit>>24)==(Tag>>24) && step>=1 && step<=(int)Step.Finish?(Step)step:0;
    }
    internal static string Detail(int exit){
        exit=Result(exit);
        switch(exit){
            case 0:return "Windows accepted the package";
            case 2:return "Cancelled";
            case 3:return "Windows requested a restart";
            case Install.InstalledRequest:return "Stage 8 written";
            case PreviousState:return "Stage 8 skipped because prior driver state exists";
            case NotReady:return "Stage 8 skipped because the first startup could not be verified";
            case ExistingRequest:return "Stage 8 skipped because previous request data exists";
        }
        Step step=Phase(exit);
        if(step==0)return "Unexpected installer exit 0x"+exit.ToString("X8");
        string[] labels={"","Package preparation","Local signing","Pre-install checks","Windows driver update",
            "First startup check","Stage 8 request write","Stage 8 verification","Stage 8 save","Stage 0 restore","Setup cleanup"};
        int facility=(exit>>16)&15;uint low=(uint)exit&0xffff;
        return labels[(int)step]+" failed ("+(facility<Facility.Length?"0x"+(Facility[facility]|low).ToString("X8"):
            "low word 0x"+low.ToString("X4"))+")";
    }
}
