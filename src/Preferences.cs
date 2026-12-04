using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulso;

internal enum Metric { Cpu, Ram, FreeRam, Space, FreeSpace, Read, Write, CpuTemp, GpuTemp, FanRpm }

internal sealed record Scale(double Low, double High, string First, string Middle, string Last)
{
    public string ColorFor(double value) => value <= Low ? First : value <= High ? Middle : Last;
    public bool Valid(double? limit) =>
        double.IsFinite(Low) && double.IsFinite(High) && Low >= 0 && High > Low &&
        (limit == null || High <= limit) &&
        new[] { First, Middle, Last }.All(x => x != null && Regex.IsMatch(x, "^#[a-fA-F0-9]{6}$"));
}

internal sealed record Measure(Metric Id, string Name, string Unit, Scale Default)
{
    const string Green = "#81E6B0", Amber = "#FFB96B", Red = "#FF828C";
    public double? Limit => Unit == "%" ? 100 : null;
    static Scale Normal(double a, double b) => new(a,b,Green,Amber,Red);
    static Scale Free() => new(10,25,Red,Amber,Green);
    public static readonly Measure[] All = {
        new(Metric.Cpu,"Utilizzo CPU","%",Normal(30,70)),
        new(Metric.Ram,"RAM usata","%",Normal(60,85)),
        new(Metric.FreeRam,"RAM libera","%",Free()),
        new(Metric.Space,"Spazio usato","%",Normal(75,90)),
        new(Metric.FreeSpace,"Spazio libero","%",Free()),
        new(Metric.Read,"Lettura disco","MB/s",Normal(30,150)),
        new(Metric.Write,"Scrittura disco","MB/s",Normal(30,150)),
        new(Metric.CpuTemp,"Temperatura CPU","°C",Normal(55,80)),
        new(Metric.GpuTemp,"Temperatura GPU","°C",Normal(55,80)),
        new(Metric.FanRpm,"Velocità ventole","RPM",Normal(2500,4500))
    };
}

internal sealed class Preferences
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Pulso");
    static string FilePath => Path.Combine(Folder,"settings.json");
    public Dictionary<Metric,Scale> Rules { get; set; } = Measure.All.ToDictionary(x => x.Id, x => x.Default);
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool AlwaysOnTop { get; set; }
    public int OpacityPercent { get; set; } = 100;
    public int TextOpacityPercent { get; set; } = 100;
    public bool BackgroundOnlyOpacity { get; set; }
    public bool DiskBars { get; set; }
    public bool ShowCpu { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public HashSet<string> HiddenTemperatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenFans { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenStorage { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Preferences Copy() => new() {
        Rules = new(Rules), Left = Left, Top = Top, AlwaysOnTop = AlwaysOnTop, OpacityPercent = OpacityPercent,
        BackgroundOnlyOpacity = BackgroundOnlyOpacity, TextOpacityPercent = TextOpacityPercent,
        DiskBars = DiskBars, HiddenStorage = new(HiddenStorage,StringComparer.OrdinalIgnoreCase),
        ShowCpu = ShowCpu, ShowRam = ShowRam, HiddenTemperatures = new(HiddenTemperatures,StringComparer.OrdinalIgnoreCase),
        HiddenFans = new(HiddenFans,StringComparer.OrdinalIgnoreCase)
    };
    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new();
            p.Rules ??= new();
            p.OpacityPercent = Math.Clamp(p.OpacityPercent,0,100);
            p.TextOpacityPercent = Math.Clamp(p.TextOpacityPercent,0,100);
            p.HiddenStorage = new(p.HiddenStorage ?? new(),StringComparer.OrdinalIgnoreCase);
            p.HiddenTemperatures = new(p.HiddenTemperatures ?? new(),StringComparer.OrdinalIgnoreCase);
            p.HiddenFans = new(p.HiddenFans ?? new(),StringComparer.OrdinalIgnoreCase);
            foreach (var m in Measure.All)
                if (!p.Rules.TryGetValue(m.Id,out var s) || s == null || !s.Valid(m.Limit)) p.Rules[m.Id] = m.Default;
            return p;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var temp = Path.Combine(Folder,Guid.NewGuid()+".tmp");
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp,FilePath,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

