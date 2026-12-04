using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace Pulso;

internal sealed record Memory(ulong Total, ulong Free)
{
    public ulong Used => Total-Free;
    public double Percent => 100d*Used/Total;
}
internal sealed record DisplayItem(string Id,string Name);
internal sealed record Volume(DisplayItem Item,string Path,Memory? Space);
internal sealed record Temperature(DisplayItem Item,string Name,string Source,double? Value,bool IsCpu)
{
    public static Temperature Unavailable(bool cpu)
    {
        string name=cpu?"CPU":"GPU";
        return new(new("unavailable:"+name,name),name,"Sensore "+name+" non disponibile",null,cpu);
    }
}
internal sealed record Sample(double? Cpu, Memory? Ram,DiskRate[] Disks);

internal sealed class SystemMeter : IDisposable
{
    readonly DiskRates disks = new();
    [StructLayout(LayoutKind.Sequential)] struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical,AvailablePhysical,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus s);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool K32EmptyWorkingSet(IntPtr process);
    public static bool TrimOwnWorkingSet() => K32EmptyWorkingSet(GetCurrentProcess());
    public static Memory? ReadMemory()
    {
        var mem = new MemoryStatus { Length=(uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref mem) && mem.TotalPhysical > 0 ? new(mem.TotalPhysical,mem.AvailablePhysical) : null;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    ulong lastIdle,lastTotal;
    public Sample Sample()
    {
        double? cpu = null;
        if (GetSystemTimes(out var idle,out var kernel,out var user))
        {
            var total = kernel+user;
            if (lastTotal != 0 && total > lastTotal && idle >= lastIdle)
                cpu = Math.Clamp(100d*(1d-(double)(idle-lastIdle)/(total-lastTotal)),0,100);
            lastIdle=idle; lastTotal=total;
        }
        return new(cpu,ReadMemory(),disks.Sample());
    }
    public void Dispose() => disks.Dispose();
}

internal static class Volumes
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindFirstVolume(StringBuilder volume,uint length);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool FindNextVolume(IntPtr find,StringBuilder volume,uint length);
    [DllImport("kernel32.dll")] static extern bool FindVolumeClose(IntPtr find);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool GetVolumePathNamesForVolumeName(string volume,[Out] char[] paths,uint length,out uint required);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool GetDiskFreeSpaceEx(string path,out ulong available,out ulong total,out ulong free);
    static string[] Mounts(string volume)
    {
        char[] buf = new char[512];
        if (!GetVolumePathNamesForVolumeName(volume,buf,(uint)buf.Length,out var needed))
        {
            if (needed <= buf.Length || needed > 1000000) return Array.Empty<string>();
            buf = new char[needed];
            if (!GetVolumePathNamesForVolumeName(volume,buf,needed,out _)) return Array.Empty<string>();
        }
        return new string(buf).Split('\0',StringSplitOptions.RemoveEmptyEntries);
    }
    public static Volume[] Sample()
    {
        var paths = new Dictionary<string,(string Id,string Mounts)>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in DriveInfo.GetDrives()) paths[d.Name]=("volume:"+d.Name,d.Name);
        var name = new StringBuilder(128);
        var find = FindFirstVolume(name,128);
        if (find != new IntPtr(-1))
        {
            try
            {
                do
                {
                    var mounts = Mounts(name.ToString()).OrderBy(p=>p.Length).ThenBy(p=>p).ToArray();
                    if (mounts.Length == 0) continue;
                    foreach (var mount in mounts) paths.Remove(mount);
                    paths[mounts[0]]=("volume:"+name.ToString(),string.Join(" · ",mounts));
                } while (FindNextVolume(find,name,128));
            }
            finally { FindVolumeClose(find); }
        }
        return paths.OrderBy(p=>p.Key,StringComparer.OrdinalIgnoreCase).Select(p=>
        {
            Memory? m = GetDiskFreeSpaceEx(p.Key,out _,out var total,out var free) && total > 0 && free <= total ? new(total,free) : null;
            return new Volume(new(p.Value.Id,p.Key.TrimEnd('\\')),p.Value.Mounts,m);
        }).ToArray();
    }
}

internal sealed class Thermometer : IDisposable
{
    readonly Computer computer = new() { IsCpuEnabled=true, IsGpuEnabled=true };
    public void Open() => computer.Open();
    static bool Cpu(IHardware h) => h.HardwareType == HardwareType.Cpu;
    static bool Gpu(IHardware h) => h.HardwareType is HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuNvidia;
    static int Priority(string name,bool cpu)
    {
        if (cpu)
        {
            if (name.Contains("Package",StringComparison.OrdinalIgnoreCase) || name.Contains("Tctl",StringComparison.OrdinalIgnoreCase) || name.Contains("Tdie",StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.Contains("Core",StringComparison.OrdinalIgnoreCase)) return 1;
        }
        else if (name.Equals("GPU Core",StringComparison.OrdinalIgnoreCase) || name.Equals("GPU Temperature",StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.Contains("Memory",StringComparison.OrdinalIgnoreCase) || name.Contains("VRM",StringComparison.OrdinalIgnoreCase)) return 9;
        return 2;
    }
    public Temperature[] Sample()
    {
        var result = new List<Temperature>();
        foreach (var h in computer.Hardware.Where(h=>Cpu(h)||Gpu(h)))
        {
            bool cpu = Cpu(h);
            ISensor? sensor=null;
            try
            {
                h.Update();
                sensor = h.Sensors.Where(s=>s.SensorType==SensorType.Temperature && s.Value.HasValue &&
                    float.IsFinite(s.Value.Value) && s.Value.Value > 0 && Priority(s.Name,cpu)<9)
                    .OrderBy(s=>Priority(s.Name,cpu)).ThenByDescending(s=>s.Value).FirstOrDefault();
            }
            catch (Exception) { /* Un dispositivo può risultare inaccessibile durante la lettura. */ }
            string label=cpu?"CPU":h.HardwareType switch { HardwareType.GpuNvidia=>"GPU NVIDIA", HardwareType.GpuAmd=>"GPU AMD", _=>"GPU Intel" };
            var item=new DisplayItem(h.Identifier.ToString(),label+" · "+h.Name);
            result.Add(new(item,label,h.Name+(sensor==null?" · Sensore non disponibile":" · "+sensor.Name),sensor?.Value,cpu));
        }
        if (!result.Any(t=>t.IsCpu)) result.Insert(0,Temperature.Unavailable(true));
        if (!result.Any(t=>!t.IsCpu)) result.Add(Temperature.Unavailable(false));
        return result.ToArray();
    }
    public void Dispose() => computer.Close();
}
