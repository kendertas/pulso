using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace Pulso;

internal sealed record DiskRate(DisplayItem Item, double? Read, double? Write);

internal sealed class DiskRates : IDisposable
{
    const uint MoreData = 0x800007D2;
    const uint DoubleFormat = 0x200;
    IntPtr query, reads, writes;
    string[] previousNames = Array.Empty<string>();
    readonly Dictionary<string,string> deviceIds = new();

    void UpdateDeviceIds(string[] names)
    {
        if (previousNames.SequenceEqual(names)) return;
        previousNames=names;
        deviceIds.Clear();
        if (names.Length==0) return;
        try
        {
            using var search=new ManagementObjectSearcher("SELECT Index, PNPDeviceID FROM Win32_DiskDrive");
            using var rows=search.Get();
            foreach (ManagementObject row in rows)
            {
                using (row)
                    if (row["Index"]?.ToString() is string index && row["PNPDeviceID"] is string id && id.Length>0)
                        deviceIds[index]=id;
            }
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or COMException)
        { /* I contatori Windows restano utilizzabili con il loro nome di istanza. */ }
    }

    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, UIntPtr user, out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q,string path,UIntPtr user,out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint format, ref uint size, out uint count, IntPtr buffer);
    [StructLayout(LayoutKind.Explicit,Size=16)] struct CounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Value;
    }
    [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public CounterValue Value; }

    public DiskRates()
    {
        if (PdhOpenQuery(null,UIntPtr.Zero,out query) != 0) return;
        PdhAddEnglishCounter(query,@"\PhysicalDisk(*)\Disk Read Bytes/sec",UIntPtr.Zero,out reads);
        PdhAddEnglishCounter(query,@"\PhysicalDisk(*)\Disk Write Bytes/sec",UIntPtr.Zero,out writes);
        PdhCollectQueryData(query);
    }
    static Dictionary<string,double?> Values(IntPtr counter)
    {
        var result = new Dictionary<string,double?>();
        uint size = 0;
        if (counter == IntPtr.Zero || PdhGetFormattedCounterArray(counter,DoubleFormat,ref size,out _,IntPtr.Zero) != MoreData) return result;
        var buf = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            if (PdhGetFormattedCounterArray(counter,DoubleFormat,ref size,out uint n,buf) != 0) return result;
            for (int i=0; i<n; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buf+i*Marshal.SizeOf<Item>());
                var name = Marshal.PtrToStringUni(item.Name);
                if (string.IsNullOrEmpty(name) || !char.IsDigit(name[0])) continue;
                result[name] = item.Value.Status <= 1 && double.IsFinite(item.Value.Value) && item.Value.Value >= 0 ? item.Value.Value / 1_000_000 : null;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return result;
    }
    public DiskRate[] Sample()
    {
        if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return Array.Empty<DiskRate>();
        var read = Values(reads);
        var write = Values(writes);
        var names=read.Keys.Union(write.Keys).OrderBy(k=>int.TryParse(k.Split(' ')[0],out var n)?n:int.MaxValue).ToArray();
        UpdateDeviceIds(names);
        return names.Select(k=>new DiskRate(new("disk:"+deviceIds.GetValueOrDefault(k.Split(' ')[0],k),"Disco "+k),
            read.GetValueOrDefault(k),write.GetValueOrDefault(k))).ToArray();
    }
    public void Dispose() { if (query != IntPtr.Zero) PdhCloseQuery(query); query = IntPtr.Zero; }
}
