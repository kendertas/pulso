using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pulso;

public partial class Widget : Window
{
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    static readonly Brush Muted = Frozen("#B1B3C2");
    readonly Dictionary<string,Brush> colors = new();
    readonly Queue<double?> history = new();
    readonly CancellationTokenSource stop = new();
    Preferences prefs = Preferences.Load();
    Sample? sample;
    Volume[] volumes = Array.Empty<Volume>();
    Temperature[] temps = Array.Empty<Temperature>();
    FanSample fanSample=new(Array.Empty<Fan>(),"Ricerca delle ventole…");
    Options? editor;
    readonly List<(TextBlock Name,TextBlock Read,TextBlock Write)> diskRows = new();
    readonly List<(TextBlock Name,TextBlock Value)> tempRows = new();
    public Widget()
    {
        InitializeComponent();
        ApplySectionVisibility();
        Topmost=prefs.AlwaysOnTop;
        ApplyOpacity(prefs);
        var area=SystemParameters.WorkArea;
        Left=area.Right-Width-16; Top=area.Top+16;
        if (prefs.Left is double l && prefs.Top is double t &&
            l+Width>SystemParameters.VirtualScreenLeft+35 && l<SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-35 &&
            t>=SystemParameters.VirtualScreenTop && t<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-30)
        { Left=l; Top=t; }
        Loaded+=OnFirstLoaded;
    }
    void OnFirstLoaded(object sender,RoutedEventArgs e)
    {
        Loaded-=OnFirstLoaded;
        using var stream=typeof(Widget).Assembly.GetManifestResourceStream("Pulso.Tray.ico")!;
        var size=Forms.SystemInformation.SmallIconSize;
        var icon=new System.Drawing.Icon(stream,size);
        var menu=new Forms.ContextMenuStrip();
        var toggle=menu.Items.Add("Nascondi widget",null,(_,_)=>ToggleWidget());
        menu.Items.Add("Impostazioni…",null,(_,_)=>Dispatcher.InvokeAsync(ShowSettings));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit=menu.Items.Add("Esci da Pulso",null,(_,_)=>Close());
        menu.Opening+=(_,_)=>{
            toggle.Text=IsVisible?"Nascondi widget":"Mostra widget";
            toggle.Enabled=exit.Enabled=editor==null;
        };
        var tray=new Forms.NotifyIcon { Icon=icon, Text="Pulso", ContextMenuStrip=menu, Visible=true };
        tray.MouseClick+=(_,click)=>{ if (click.Button==Forms.MouseButtons.Left) ToggleWidget(); };
        Closed+=(_,_)=>{
            stop.Cancel();
            tray.Visible=false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
        };
        StartMeters();
    }
    void ToggleWidget()
    {
        if (editor!=null) { ShowSettings(); return; }
        if (IsVisible) Hide();
        else { Show(); Activate(); }
    }
    static Brush Frozen(string hex)
    {
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromInvariantString(hex)!;
        brush.Freeze(); return brush;
    }
    Brush Ink(Metric metric,double? value)
    {
        if (value==null) return Muted;
        string hex=prefs.Rules[metric].ColorFor(value.Value);
        if (!colors.TryGetValue(hex,out var brush)) colors[hex]=brush=Frozen(hex);
        return brush;
    }
    static string Num(double n,string format="0.#") => n.ToString(format,It);
    static string Bytes(ulong n) => n >= 1_000_000_000_000 ? Num(n / 1e12,"0.##")+" TB" : Num(n / 1e9)+" GB";
    static string Rate(double? n) => n.HasValue ? Num(n.Value,n.Value is >0 and <1?"0.00":"0.#") : "N/D";
    void StartMeters()
    {
        DrawTemps();
        _=Task.Run(async ()=>{
            using var meter=new FanMeter();
            await Poll<FanSample?>(meter.Sample,()=>null,s=>{
                fanSample=s??new(fanSample.Fans.Select(f=>f with { Rpm=null }).ToArray(),"Lettura delle ventole non disponibile.");
                DrawFans();
            },5);
        });
        _=Task.Run(async () => {
            using var m=new SystemMeter();
            await Poll(m.Sample,()=>new Sample(null,null,Array.Empty<DiskRate>()),s=>{sample=s; history.Enqueue(s.Cpu); if(history.Count>31) history.Dequeue(); DrawSystem();},2);
        });
        _=Task.Run(()=>Poll(Volumes.Sample,Array.Empty<Volume>,v=>{volumes=v; DrawVolumes();},12));
        _=Task.Run(async () => {
            try
            {
                using var m=new Thermometer();
                m.Open();
                await Poll<Temperature[]?>(m.Sample,()=>null,t=>{
                    temps=t??(temps.Length==0?UnavailableTemperatures():temps.Select(v=>v with {Value=null}).ToArray());
                    DrawTemps();
                },3);
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(()=>{temps=UnavailableTemperatures(); DrawTemps();});
            }
        });
    }
    static Temperature[] UnavailableTemperatures() => new Temperature[] {
        Temperature.Unavailable(true), Temperature.Unavailable(false)
    };
    async Task Poll<T>(Func<T> read,Func<T> unavailable,Action<T> draw,int seconds)
    {
        var token=stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                T s;
                try { s=read(); }
                catch(Exception) { s=unavailable(); }
                await Dispatcher.InvokeAsync(()=>draw(s),DispatcherPriority.Background,token);
                await Task.Delay(TimeSpan.FromSeconds(seconds),token);
            }
        }
        catch (OperationCanceledException) when(token.IsCancellationRequested) {}
    }
    async void TrimRam(object sender, RoutedEventArgs e)
    {
        if (!TrimRamButton.IsEnabled) return;
        TrimRamButton.IsEnabled=false;
        RamFeedback.Visibility=Visibility.Visible;
        RamFeedback.Text="Recupero della RAM di Pulso…";
        try
        {
            var result=await Task.Run(() => {
                var before=SystemMeter.ReadMemory();
                bool trimmed=SystemMeter.TrimOwnWorkingSet();
                return (trimmed, before, after: SystemMeter.ReadMemory());
            }, stop.Token);
            if (stop.IsCancellationRequested) return;
            RamFeedback.Text=result switch
            {
                (false, _, _) => "Windows non ha potuto liberare la RAM di Pulso.",
                (true, { } before, { } after) =>
                    $"RAM libera sul PC: {Num(before.Free / 1e9,"0.00")} → {Num(after.Free / 1e9,"0.00")} GB",
                _ => "Richiesta completata. RAM libera non disponibile."
            };
            await Task.Delay(TimeSpan.FromSeconds(5),stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) {}
        finally
        {
            RamFeedback.Visibility=Visibility.Collapsed;
            TrimRamButton.IsEnabled=true;
        }
    }
    void DrawSystem()
    {
        if (sample==null) return;
        var cpu=sample.Cpu;
        CpuText.Text=cpu.HasValue?Num(cpu.Value,"0")+" %":"…";
        CpuText.Foreground=Ink(Metric.Cpu,cpu);
        Trace.Points=new PointCollection(history.Select((v,i)=>(v,i)).Where(p=>p.v.HasValue)
            .Select(p=>new Point(134-(history.Count-1-p.i)*4.4,30-p.v!.Value*0.28)));
        var ram=sample.Ram;
        RamPct.Text=ram==null?"N/D":Num(ram.Percent,"0")+" %";
        RamPct.Foreground=RamUsed.Foreground=RamBar.Background=Ink(Metric.Ram,ram?.Percent);
        RamFree.Foreground=Ink(Metric.FreeRam,100-ram?.Percent);
        RamBar.Width=((Border)RamBar.Parent).ActualWidth*(ram?.Percent??0)/100;
        RamUsed.Text=ram==null?"N/D":Bytes(ram.Used);
        RamFree.Text=ram==null?"N/D":Bytes(ram.Free);
        RamTotal.Text=ram==null?"N/D":Bytes(ram.Total);
        DrawRates();
    }
    static TextBlock Label(string text="",double size=12,bool bold=false) =>
        new() { Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis };
    static (TextBlock Name,TextBlock A,TextBlock B) AddRow(StackPanel panel)
    {
        var grid=new Grid { Margin=new Thickness(0,3,0,0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        var name=Label("",11,true); var a=Label("",11); var b=Label("",11);
        a.Margin=new Thickness(5,0,0,0); b.Margin=new Thickness(9,0,0,0);
        Grid.SetColumn(a,1); Grid.SetColumn(b,2);
        grid.Children.Add(name); grid.Children.Add(a); grid.Children.Add(b); panel.Children.Add(grid);
        return (name,a,b);
    }
    void DrawVolumes()
    {
        editor?.SetVolumes(volumes.Select(v=>v.Item).ToArray());
        VolumePanel.Children.Clear();
        if (volumes.Length==0) VolumePanel.Children.Add(Label("Nessun volume montato",11));
        foreach (var v in volumes.Where(v=>!prefs.HiddenStorage.Contains(v.Item.Id)))
        {
            var m=v.Space;
            string tip=v.Path+(m==null?" · Spazio non disponibile":
                $" · {Bytes(m.Used)} usati · {Bytes(m.Free)} liberi · Totale {Bytes(m.Total)}");
            if (prefs.DiskBars)
            {
                var grid=new Grid { Margin=new Thickness(0,3,0,0), ToolTip=tip };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(68) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(42) });
                var name=Label(v.Item.Name,11,true);
                var ink=Ink(Metric.Space,m?.Percent);
                var percent=Label(m==null?"N/D":Num(m.Percent,"0")+" %",11,true);
                percent.HorizontalAlignment=HorizontalAlignment.Right; percent.Foreground=ink;
                var bar=new ProgressBar { Value=m?.Percent??0, Height=4, Foreground=ink,
                    Template=(ControlTemplate)FindResource("DiskBarTemplate"), Visibility=m==null?Visibility.Hidden:Visibility.Visible };
                System.Windows.Automation.AutomationProperties.SetName(bar,"Spazio usato "+v.Item.Name);
                Grid.SetColumn(bar,1); Grid.SetColumn(percent,2);
                grid.Children.Add(name); grid.Children.Add(bar); grid.Children.Add(percent); VolumePanel.Children.Add(grid);
            }
            else
            {
                var row=AddRow(VolumePanel);
                row.Name.Text=v.Item.Name; row.Name.ToolTip=tip;
                row.A.Text=m==null?"N/D":Bytes(m.Used)+" usati";
                row.B.Text=m==null?"":Bytes(m.Free)+" liberi";
                row.A.Foreground=Ink(Metric.Space,m?.Percent);
                row.B.Foreground=Ink(Metric.FreeSpace,100-m?.Percent);
            }
        }
        ApplySectionVisibility();
    }
    void ApplySectionVisibility()
    {
        bool systemVisible=prefs.ShowCpu || prefs.ShowRam;
        bool storageVisible=VolumePanel.Children.Count+RatePanel.Children.Count>0;
        CpuSection.Visibility=prefs.ShowCpu?Visibility.Visible:Visibility.Collapsed;
        RamSection.Visibility=prefs.ShowRam?Visibility.Visible:Visibility.Collapsed;
        StorageSection.Visibility=storageVisible?Visibility.Visible:Visibility.Collapsed;
        StorageDivider.Visibility=systemVisible?Visibility.Visible:Visibility.Collapsed;
        TemperatureSection.Visibility=tempRows.Count>0?Visibility.Visible:Visibility.Collapsed;
        TemperatureDivider.Visibility=systemVisible || storageVisible?Visibility.Visible:Visibility.Collapsed;
        FanSection.Visibility=FanList.Items.Count>0?Visibility.Visible:Visibility.Collapsed;
        FanDivider.Visibility=systemVisible || storageVisible || tempRows.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    void DrawRates()
    {
        var all=sample!.Disks;
        editor?.SetDisks(all.Select(d=>d.Item).ToArray());
        var disks=all.Where(d=>!prefs.HiddenStorage.Contains(d.Item.Id)).ToArray();
        bool unavailable=all.Length==0;
        if (diskRows.Count!=disks.Length || (disks.Length==0 && (RatePanel.Children.Count>0)!=unavailable))
        {
            RatePanel.Children.Clear(); diskRows.Clear();
            foreach (var _ in disks) diskRows.Add(AddRow(RatePanel));
            if (unavailable) RatePanel.Children.Add(Label("Lettura / scrittura   N/D",11));
        }
        for(int i=0;i<disks.Length;i++)
        {
            var d=disks[i]; var row=diskRows[i];
            row.Name.Text=d.Item.Name; row.Name.ToolTip=d.Item.Name;
            row.Read.Text="Lett. "+Rate(d.Read)+(d.Read.HasValue?" MB/s":"");
            row.Write.Text="Scr. "+Rate(d.Write)+(d.Write.HasValue?" MB/s":"");
            row.Read.ToolTip="Lettura"; row.Write.ToolTip="Scrittura";
            row.Read.Foreground=Ink(Metric.Read,d.Read); row.Write.Foreground=Ink(Metric.Write,d.Write);
        }
        ApplySectionVisibility();
    }
    void DrawTemps()
    {
        editor?.SetTemperatures(temps);
        var visible=temps.Where(t=>!prefs.HiddenTemperatures.Contains(t.Item.Id)).ToArray();
        if(tempRows.Count!=visible.Length)
        {
            TempPanel.Children.Clear(); tempRows.Clear();
            TempPanel.Columns=Math.Clamp(visible.Length,1,3);
            foreach (var _ in visible)
            {
                var p=new StackPanel(); var name=Label("",10); name.Foreground=Muted;
                var value=Label("",16,true); p.Children.Add(name); p.Children.Add(value);
                TempPanel.Children.Add(p); tempRows.Add((name,value));
            }
        }
        for(int i=0;i<visible.Length;i++)
        {
            var t=visible[i]; var row=tempRows[i];
            row.Name.Text=t.Name; row.Value.Text=t.Value.HasValue?Num(t.Value.Value,"0")+" °C":"N/D";
            row.Name.ToolTip=row.Value.ToolTip=t.Source+(t.Value==null?"\nLa lettura può richiedere il driver PawnIO e privilegi amministrativi.":"");
            row.Value.Foreground=Ink(t.IsCpu?Metric.CpuTemp:Metric.GpuTemp,t.Value);
        }
        ApplySectionVisibility();
    }
    void OpenSettings(object sender,RoutedEventArgs e) => ShowSettings();
    void DrawFans()
    {
        editor?.SetFans(fanSample);
        FanList.ItemsSource=fanSample.Fans.Where(f=>!prefs.HiddenFans.Contains(f.Item.Id)).Select(f=>new {
            f.Item.Name, Reading=f.Rpm.HasValue?f.Rpm.Value.ToString("N0",It)+" RPM":"N/D",
            Ink=Ink(Metric.FanRpm,f.Rpm)
        }).ToArray();
        ApplySectionVisibility();
    }
    void ApplyOpacity(Preferences settings)
    {
        double opacity=settings.OpacityPercent/100d;
        Backdrop.Opacity=settings.BackgroundOnlyOpacity?opacity:1;
        Opacity=settings.BackgroundOnlyOpacity?1:opacity;
        Resources["WidgetTextOpacity"]=settings.TextOpacityPercent/100d;
    }
    void ShowSettings()
    {
        if (editor!=null)
        {
            var dialog=editor.OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible)??editor;
            if (dialog.WindowState==WindowState.Minimized) dialog.WindowState=WindowState.Normal;
            dialog.Activate();
            return;
        }
        editor = new Options(prefs) { Owner=this };
        editor.OpacityPreviewChanged+=ApplyOpacity;
        editor.SetVolumes(volumes.Select(v=>v.Item).ToArray());
        editor.SetDisks(sample?.Disks.Select(d=>d.Item).ToArray()??Array.Empty<DisplayItem>());
        editor.SetTemperatures(temps);
        editor.SetFans(fanSample);
        try
        {
            if(editor.ShowDialog()!=true) return;
            prefs=editor.Result;
        }
        finally
        {
            editor=null;
            ApplyOpacity(prefs);
        }
        Topmost=prefs.AlwaysOnTop; colors.Clear(); DrawSystem(); DrawVolumes(); DrawTemps(); DrawFans();
    }
    void DragHeader(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left) return;
        DragMove();
        prefs.Left=Left; prefs.Top=Top;
        try { prefs.Save(); } catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }
    void ExitWidget(object sender,RoutedEventArgs e) => Close();
}
