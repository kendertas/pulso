using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace Pulso;

public partial class Options : Window
{
    internal Preferences Result { get; }
    internal event Action<Preferences>? OpacityPreviewChanged;
    readonly string[] shades = new string[3];
    readonly Button[] buttons = new Button[3];
    readonly TextBlock[] labels = new TextBlock[3];
    readonly int[] customColors = new int[16];
    Measure? active;
    bool changing;
    StartupMode startupAtOpen;
    readonly Preferences original;
    bool saving;
    internal Options(Preferences p)
    {
        InitializeComponent();
        VersionLabel.Text = "Pulso " + typeof(Options).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        original=p;
        Result=p.Copy();
        OpacitySlider.Value=p.OpacityPercent;
        TextOpacitySlider.Value=p.TextOpacityPercent;
        BackgroundOnlyBox.IsChecked=p.BackgroundOnlyOpacity;
        OpacitySlider.ValueChanged+=(_,_)=>PreviewOpacity();
        TextOpacitySlider.ValueChanged+=(_,_)=>PreviewOpacity();
        BackgroundOnlyBox.Checked+=(_,_)=>PreviewOpacity();
        BackgroundOnlyBox.Unchecked+=(_,_)=>PreviewOpacity();
        try
        {
            startupAtOpen=Startup.Read();
            StartBox.IsChecked=startupAtOpen!=StartupMode.Off;
            if (startupAtOpen==StartupMode.Standard)
                StartupNote.Text="Avvio standard attivo. Salva per passare all’avvio come amministratore.";
        }
        catch (Exception ex) { StartBox.IsEnabled=false; StartupNote.Text="Avvio automatico non disponibile. "+ex.Message; }
        PinBox.IsChecked=p.AlwaysOnTop;
        ShowCpu.IsChecked=p.ShowCpu;
        ShowRam.IsChecked=p.ShowRam;
        DiskBars.IsChecked=p.DiskBars;
        DiskNumbers.IsChecked=!p.DiskBars;
        for(int i=0;i<3;i++)
        {
            var row=new Grid { Margin=new Thickness(0,2,0,2) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            labels[i]=new TextBlock { VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.Wrap, FontSize=12 };
            var button=buttons[i]=new Button { Style=(Style)FindResource("Action"),Padding=new Thickness(7,2,7,2),MinWidth=90,MinHeight=25,FontSize=11,ToolTip="Scegli colore" };
            int band=i; button.Click+=(_,_)=>Pick(band); Grid.SetColumn(button,1); row.Children.Add(labels[i]); row.Children.Add(button); Bands.Children.Add(row);
        }
        Metrics.ItemsSource=Pulso.Measure.All; Metrics.SelectedIndex=0;
    }
    void PreviewOpacity()
    {
        Result.OpacityPercent=(int)Math.Round(OpacitySlider.Value);
        Result.TextOpacityPercent=(int)Math.Round(TextOpacitySlider.Value);
        Result.BackgroundOnlyOpacity=BackgroundOnlyBox.IsChecked==true;
        OpacityPreviewChanged?.Invoke(Result);
    }
    void SelectMetric(object sender,SelectionChangedEventArgs e)
    {
        if(changing || Metrics.SelectedItem is not Measure next) return;
        if(active!=null && !Commit())
        {
            changing=true; Metrics.SelectedItem=active; changing=false; return;
        }
        active=next; Fill(Result.Rules[next.Id]);
    }
    internal void SetVolumes(DisplayItem[] items) => UpdateChoices(VolumeChoices,items,Result.HiddenStorage,"Nessun volume rilevato");
    internal void SetDisks(DisplayItem[] items) => UpdateChoices(RateChoices,items,Result.HiddenStorage,"Nessun disco rilevato");
    internal void SetTemperatures(Temperature[] temps) => UpdateChoices(TemperatureChoices,temps.Select(t=>t.Item).ToArray(),Result.HiddenTemperatures,"Ricerca dei sensori…");
    internal void SetFans(FanSample sample) => UpdateChoices(FanChoices,sample.Fans.Select(f=>f.Item).ToArray(),Result.HiddenFans,sample.Status);
    static void UpdateChoices(StackPanel panel,DisplayItem[] items,HashSet<string> hidden,string empty)
    {
        if (panel.Tag is DisplayItem[] previous && previous.SequenceEqual(items) &&
            (items.Length>0 || panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text==empty)) return;
        panel.Tag=items;
        panel.Children.Clear();
        foreach (var item in items)
        {
            var box=new CheckBox { Content=item.Name,ToolTip=item.Name,Margin=new Thickness(0,4,0,4),
                IsChecked=!hidden.Contains(item.Id) };
            box.Checked+=(_,_)=>hidden.Remove(item.Id);
            box.Unchecked+=(_,_)=>hidden.Add(item.Id);
            panel.Children.Add(box);
        }
        if (items.Length==0) panel.Children.Add(new TextBlock { Text=empty,TextWrapping=TextWrapping.Wrap });
    }
    static string N(double n)=>n.ToString("G",CultureInfo.GetCultureInfo("it-IT"));
    void Fill(Scale s)
    {
        changing=true;
        var unit=active!.Unit;
        SensorHelp.Visibility=active.Id is Metric.CpuTemp or Metric.GpuTemp ? Visibility.Visible : Visibility.Collapsed;
        MeasureName.Text=active.Name; LowCaption.Text="Prima soglia ("+unit+")"; HighCaption.Text="Seconda soglia ("+unit+")";
        Low.Text=N(s.Low); High.Text=N(s.High);
        shades[0]=s.First; shades[1]=s.Middle; shades[2]=s.Last;
        changing=false; ErrorText.Text=""; RefreshBands();
    }
    void EditValue(object sender,TextChangedEventArgs e) { if(!changing && active!=null) { ErrorText.Text=""; RefreshBands(); } }
    void RefreshBands()
    {
        var u=" "+active!.Unit;
        labels[0].Text="Fino a "+Low.Text+u;
        labels[1].Text="Oltre "+Low.Text+" e fino a "+High.Text+u;
        labels[2].Text="Oltre "+High.Text+u;
        for(int i=0;i<3;i++)
        {
            var swatch=new Border { Width=13,Height=13,CornerRadius=new CornerRadius(3),Background=(Brush)new BrushConverter().ConvertFromString(shades[i])!,BorderBrush=Brushes.Gray,BorderThickness=new Thickness(0.5),Margin=new Thickness(0,0,6,0) };
            var panel=new StackPanel { Orientation=Orientation.Horizontal }; panel.Children.Add(swatch); panel.Children.Add(new TextBlock { Text=shades[i] }); buttons[i].Content=panel;
            System.Windows.Automation.AutomationProperties.SetName(buttons[i],"Colore "+labels[i].Text);
        }
    }
    void Pick(int i)
    {
        using var dialog=new Forms.ColorDialog { FullOpen=true, Color=System.Drawing.ColorTranslator.FromHtml(shades[i]),CustomColors=customColors };
        var owner=new Forms.NativeWindow();
        owner.AssignHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        try
        {
            if(dialog.ShowDialog(owner)!=Forms.DialogResult.OK) return;
            shades[i]=$"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
            dialog.CustomColors.CopyTo(customColors,0); RefreshBands();
        }
        finally { owner.ReleaseHandle(); }
    }
    static bool Number(string text,out double value) => double.TryParse(text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value);
    bool Commit()
    {
        if(!Number(Low.Text,out var a) || !Number(High.Text,out var b))
        { ErrorText.Text="Inserisci due numeri validi."; return false; }
        var s=new Scale(a,b,shades[0],shades[1],shades[2]);
        if(!s.Valid(active!.Limit))
        { ErrorText.Text=active.Limit.HasValue?"Le soglie devono essere crescenti e comprese tra 0 e 100%.":"La prima soglia deve essere almeno 0 e la seconda deve superarla."; return false; }
        Result.Rules[active.Id]=s; ErrorText.Text=""; return true;
    }
    void ResetRule(object sender,RoutedEventArgs e) { if(active!=null) Fill(active.Default); }
    void OpenDriverSite(object sender,RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://pawnio.eu/") { UseShellExecute=true }); }
        catch (System.ComponentModel.Win32Exception) { ErrorText.Text="Il sito ufficiale del driver è https://pawnio.eu/"; }
    }
    void ShowLicenses(object sender,RoutedEventArgs e)
    {
        using var stream=typeof(Options).Assembly.GetManifestResourceStream("Pulso.Licenze.txt")!;
        using var reader=new System.IO.StreamReader(stream);
        var content=new TextBox { IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=reader.ReadToEnd(),Padding=new Thickness(12) };
        new Window { Owner=this,Title="Pulso · Licenze",ShowInTaskbar=false,Width=520,Height=390,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=content }.ShowDialog();
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (saving) e.Cancel=true;
    }
    async void Save(object sender,RoutedEventArgs e)
    {
        if(!Commit()) { Pages.SelectedItem=RulesTab; return; }
        Result.DiskBars=DiskBars.IsChecked==true;
        Result.ShowCpu=ShowCpu.IsChecked==true;
        Result.ShowRam=ShowRam.IsChecked==true;
        Result.AlwaysOnTop=PinBox.IsChecked==true;
        bool enable=StartBox.IsChecked==true;
        bool changeStartup=StartBox.IsEnabled && startupAtOpen!=(enable?StartupMode.Administrator:StartupMode.Off);
        bool saved=false;
        saving=true;
        IsEnabled=false;
        try
        {
            Result.Save();
            saved=true;
            if (changeStartup) await Startup.ChangeAsync(enable);
        }
        catch(Exception ex)
        {
            if(saved)
            {
                try { original.Save(); }
                catch(Exception rollback) { ErrorText.Text=ex.Message+" "+rollback.Message; return; }
            }
            ErrorText.Text=ex.Message; return;
        }
        finally { saving=false; IsEnabled=true; }
        DialogResult=true;
    }
}
