using System;
using System.ComponentModel;
using System.IO;

// A one-launch choice references two plans already installed by Windows or
// the user. No plan creation and no writes to hidden processor settings.
internal sealed class PowerChoice {
    internal readonly Guid Original,Selected;
    internal readonly string CurrentName,Name;
    readonly uint min,max;
    readonly uint? limit;
    internal static uint? Frequency(IPowerPlans api,Guid id){
        try{return api.Read(id,GamePower.Frequency);}
        catch(Win32Exception ex){if(ex.NativeErrorCode==2 || ex.NativeErrorCode==50)return null;throw;}
    }
    internal PowerChoice(IPowerPlans api,Guid current,Guid target){
        if(current==Guid.Empty || target==Guid.Empty || current==target)throw new InvalidDataException("Choose a different existing plan.");
        Original=current;Selected=target;
        CurrentName=api.Name(current);Name=api.Name(target);
        min=api.Read(target,GamePower.Min);max=api.Read(target,GamePower.Max);limit=Frequency(api,target);
        if(min>max || max>100 || String.IsNullOrWhiteSpace(Name) || String.IsNullOrWhiteSpace(CurrentName))
            throw new InvalidDataException("Invalid Windows processor policy or plan name.");
    }
    internal string Settings {get{return "AC min "+min+"%    /    max "+max+"%    /    "+(!limit.HasValue?"MHz cap unavailable":limit==0?"No MHz cap":limit+" MHz cap");}}
    public override string ToString(){return Name+"    /    "+Selected.ToString("N").Substring(0,8);}
    internal string Preview {get{return CurrentName+"  ("+Original+")\nSwitch to    "+Name+"  ("+Selected+")\n"+Settings;}}
    internal void Validate(IPowerPlans api,bool applied){
        if(!api.CanSwitch() || !api.OnAc())throw new IOException("Windows must allow plan changes and confirm AC power.");
        if(api.Name(Original)!=CurrentName || api.Name(Selected)!=Name || api.Read(Selected,GamePower.Min)!=min ||
            api.Read(Selected,GamePower.Max)!=max || Frequency(api,Selected)!=limit || api.Active()!=(applied?Selected:Original))
            throw new IOException("Windows changed a plan or did not confirm the choice. Review CPU > Clocks.");
    }
}
