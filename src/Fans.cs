using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace Pulso;

internal sealed record Fan(DisplayItem Item,int? Rpm);
internal sealed record FanSample(Fan[] Fans,string Status);

internal sealed class FanMeter : IDisposable
{
    // Interfaccia AWCC: Thermal_Information elenca i dispositivi e legge il tachimetro.
    const string Method="Thermal_Information";
    ManagementObject? device;
    (int Id,DisplayItem Item)[] channels=Array.Empty<(int,DisplayItem)>();
    DateTime retryAfter;
    string status="Ricerca delle ventole…";

    uint ReadInfo(int operation,int index=0)
    {
        using var input=device!.GetMethodParameters(Method);
        input["arg2"]=(uint)(operation | (index<<8));
        using var output=device.InvokeMethod(Method,input,null);
        return output?["argr"] is uint value?value:uint.MaxValue;
    }
    void Discover()
    {
        using var query=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM AWCCWmiMethodFunction WHERE Active=TRUE");
        using var instances=query.Get();
        foreach (ManagementObject item in instances) { device=item; break; }
        if(device==null) return;
        var found=new List<(int,DisplayItem)>();
        var ids=new HashSet<int>();
        // Nell'elenco AWCC le ventole precedono sensori termici e profili.
        for(int i=0;i<32;i++)
        {
            uint id=ReadInfo(3,i);
            if(id==0 || id>=0x90 || !ids.Add((int)id)) break;
            found.Add(((int)id,new DisplayItem("awcc:"+id,"Ventola "+(i+1))));
        }
        channels=found.ToArray();
        if(channels.Length==0) Disconnect();
    }
    void Disconnect()
    {
        device?.Dispose();
        device=null;
        retryAfter=DateTime.UtcNow.AddMinutes(1);
    }
    public FanSample Sample()
    {
        try
        {
            if(device==null && DateTime.UtcNow>=retryAfter)
            {
                retryAfter=DateTime.UtcNow.AddMinutes(1);
                status="Nessun tachimetro Alienware disponibile.";
                Discover();
            }
            if(device!=null)
            {
                var readings=channels.Select(c=>{
                    uint rpm=ReadInfo(5,c.Id);
                    return new Fan(c.Item,rpm<65535?(int)rpm:null);
                }).ToArray();
                return new(readings,"");
            }
        }
        catch(Exception ex) when(ex is ManagementException or UnauthorizedAccessException or COMException)
        {
            bool denied=ex is UnauthorizedAccessException || ex is ManagementException { ErrorCode: ManagementStatus.AccessDenied };
            status=denied?"Per leggere i tachimetri Alienware, avvia Pulso come amministratore.":"Nessun tachimetro Alienware disponibile.";
            Disconnect();
        }
        return new(channels.Select(c=>new Fan(c.Item,null)).ToArray(),status);
    }
    public void Dispose() => device?.Dispose();
}
