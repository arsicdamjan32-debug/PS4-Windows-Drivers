// SPDX-License-Identifier: MIT
using System;
using System.IO;

// A single per-panel buffer. This runs once per game present, including
// clocks sampled by the previous 1 Hz poll. Adapter rates are logged only
// on separate summary rows. All fields are invariant-culture ASCII.
internal sealed class FrameCsv {
    readonly char[] row=new char[256];
    int used;
    void Number(ulong n){
        int start=used;
        do{row[used++]=(char)('0'+n%10);n/=10;}while(n>0);
        for(int i=start,j=used-1;i<j;i++,j--){char hold=row[i];row[i]=row[j];row[j]=hold;}
    }
    void Comma(){row[used++]=',';}
    void Sample(int n){
        Comma();
        if(n<0)row[used++]='-';
        Number((ulong)(n<0?-(long)n:n));
    }
    internal void Write(TextWriter dest,long qpc,long frequency,double ms,int load,int temp,int cpu,int ram,
        bool valid,ulong presents,int engine,int memory,int vram,int game,string source){
        if(qpc<0 || frequency<=0 || !(ms>0 && ms<3000) || source==null || source.Length>8)return;
        used=0;Number((ulong)qpc);Comma();Number((ulong)frequency);Comma();
        ulong value=(ulong)(ms*10000.0+0.5);
        Number(value/10000);row[used++]='.';
        for(ulong div=1000;div!=0;div/=10)row[used++]=(char)('0'+(value/div)%10);
        Sample(load);Sample(temp);Sample(cpu);Sample(ram);Comma();if(valid)Number(presents);
        Sample(engine);Sample(memory);Sample(vram);Sample(game);Comma();
        source.CopyTo(0,row,used,source.Length);used+=source.Length;
        for(int i=0;i<12;i++)Comma();
        row[used++]='\r';row[used++]='\n';dest.Write(row,0,used);
    }
    internal static void Check(Action<bool,string> check){
        var writer=new FrameCsv();
        using(var text=new StringWriter(System.Globalization.CultureInfo.InvariantCulture)){
            writer.Write(text,139,10000000,16.6666667,79,694,32,89,true,1234,911,1700,1010,77,"Vulkan");
            check(text.ToString()=="139,10000000,16.6667,79,694,32,89,1234,911,1700,1010,77,Vulkan,,,,,,,,,,,,\r\n","Exact frame CSV, adapter columns reserved");
            text.GetStringBuilder().Clear();
            writer.Write(text,0,1,0.005,-1,-1,-1,-1,false,0,-1,-1,-1,-1,"WGL GDI");
            check(text.ToString().StartsWith("0,1,0.0050,-1,-1,-1,-1,,-1,-1,-1,-1,WGL GDI,"),"Missing sensors and sub-ms CSV timing");
            text.GetStringBuilder().Clear();
            writer.Write(text,Int64.MaxValue,Int64.MaxValue,2999.99999,Int32.MinValue,Int32.MinValue,Int32.MinValue,
                Int32.MinValue,true,UInt64.MaxValue,Int32.MinValue,Int32.MinValue,Int32.MinValue,Int32.MinValue,"WGL GDI");
            var columns=text.ToString().Split(',');
            check(columns.Length==25 && columns[2]=="3000.0000" && columns[3]=="-2147483648" && columns[7]=="18446744073709551615","Bound CSV row with full-width sensor values");
        }
    }
}
