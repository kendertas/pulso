using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Pulso;

internal enum StartupMode { Off, Standard, Administrator }

internal static class Startup
{
    const string LegacyKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string EnableSwitch = "--enable-admin-startup";
    const string DisableSwitch = "--disable-startup";
    const string Source = "Pulso.Desktop.Autostart";
    static string Sid => WindowsIdentity.GetCurrent().User!.Value;
    static string TaskName => "Pulso - "+Sid;
    static string InstallFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Pulso");
    static string InstalledExe => Path.Combine(InstallFolder,"Pulso.exe");
    static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    static dynamic Scheduler()
    {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        service.Connect();
        return service;
    }

    static dynamic? Existing(dynamic root)
    {
        try
        {
            dynamic task=root.GetTask(TaskName);
            if ((string?)task.Definition.RegistrationInfo.Source!=Source)
                throw new InvalidOperationException("Il nome dell’attività è già in uso nell’Utilità di pianificazione.");
            return task;
        }
        catch (Exception ex) when (ex.HResult==unchecked((int)0x80070002)) { return null; }
    }

    public static StartupMode Read()
    {
        var task=Existing(Scheduler().GetFolder(@"\"));
        if (task is not null && (bool)task.Enabled) return StartupMode.Administrator;
        using var key=Registry.CurrentUser.OpenSubKey(LegacyKey);
        return key?.GetValue("Pulso") is string ? StartupMode.Standard : StartupMode.Off;
    }

    internal static dynamic Definition(dynamic service)
    {
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Source=Source;
        task.RegistrationInfo.Description="Apre il widget Pulso all’accesso per leggere i sensori di temperatura.";
        task.Principal.UserId=Sid;
        task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel=1; // TASK_RUNLEVEL_HIGHEST
        dynamic trigger=task.Triggers.Create(9); // TASK_TRIGGER_LOGON
        trigger.UserId=Sid;
        dynamic action=task.Actions.Create(0); // TASK_ACTION_EXEC
        action.Path=InstalledExe;
        action.WorkingDirectory=InstallFolder;
        task.Settings.DisallowStartIfOnBatteries=false;
        task.Settings.StopIfGoingOnBatteries=false;
        task.Settings.ExecutionTimeLimit="PT0S";
        task.Settings.MultipleInstances=2; // TASK_INSTANCES_IGNORE_NEW
        return task;
    }

    static void InstallCopy()
    {
        var source=Environment.ProcessPath!;
        Directory.CreateDirectory(InstallFolder);
        if (File.GetAttributes(InstallFolder).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("La cartella di installazione di Pulso deve essere una cartella locale in Programmi.");
        if (string.Equals(source,InstalledExe,StringComparison.OrdinalIgnoreCase)) return;
        var temp=Path.Combine(InstallFolder,Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using (var input=File.OpenRead(source))
            using (var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                input.CopyTo(output);
            File.Move(temp,InstalledExe,true);
        }
        finally { File.Delete(temp); }
    }

    static void Configure(bool enable)
    {
        if (!Elevated) throw new InvalidOperationException("Windows richiede i permessi di amministratore.");
        dynamic service=Scheduler();
        dynamic root=service.GetFolder(@"\");
        var prior=Existing(root);
        using var legacy=Registry.CurrentUser.OpenSubKey(LegacyKey,true);
        var previousCommand=legacy?.GetValue("Pulso") as string;
        // Rimuoviamo la vecchia voce prima di registrare l'attività, ripristinandola in caso di errore.
        if (previousCommand!=null) legacy!.DeleteValue("Pulso",false);
        try
        {
            if (enable)
            {
                InstallCopy();
                string acl=$"O:BAG:BAD:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GR;;;{Sid})";
                root.RegisterTaskDefinition(TaskName,Definition(service),6|16,Sid,null,3,acl);
            }
            else if (prior!=null) root.DeleteTask(TaskName,0);
        }
        catch
        {
            if (previousCommand!=null) legacy!.SetValue("Pulso",previousCommand);
            throw;
        }
    }

    public static async Task ChangeAsync(bool enable)
    {
        if (Elevated) { Configure(enable); return; }
        var info=new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute=true,Verb="runas" };
        info.ArgumentList.Add(enable?EnableSwitch:DisableSwitch);
        info.ArgumentList.Add(Sid);
        try
        {
            using var helper=Process.Start(info)??throw new InvalidOperationException("Impossibile aprire la configurazione di Pulso.");
            await helper.WaitForExitAsync();
            if (helper.ExitCode!=0) throw new InvalidOperationException("Windows non ha completato la modifica dell’avvio automatico.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode==1223)
        { throw new OperationCanceledException("Conferma annullata. L’avvio automatico conserva l’impostazione precedente.",ex); }
    }

    public static int? HandleConfiguration(string[] args)
    {
        if (args.Length==0 || args[0] is not (EnableSwitch or DisableSwitch)) return null;
        try
        {
            if (args.Length!=2 || Sid!=args[1])
                throw new InvalidOperationException("Conferma con lo stesso account amministratore che utilizza il widget.");
            Configure(args[0]==EnableSwitch);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message,"Pulso · Avvio automatico",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}
