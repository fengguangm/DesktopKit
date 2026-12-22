using System.Security.Principal;

namespace DesktopKit.Capture;

// No command line, hotkey, clipboard data or captured pixels cross this boundary.
internal static class F1Link
{
    internal const string Window="DesktopKit.NotificationWindow";
    static readonly string User=WindowsIdentity.GetCurrent().User!.Value;
    internal static string TaskName=>"DesktopKit.F1."+User;
    internal static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"DesktopKit","F1",User);
    internal static string Executable=>Path.Combine(Folder,"DesktopKit.F1.exe");
    internal static string Prefix(int pid)=>@"Local\DesktopKit.F1."+pid+".";
    internal static bool InstalledFor(string? path){
        string origin=Path.Combine(Folder,"host.txt");
        return File.Exists(Executable)&&File.Exists(origin)&&
            string.Equals(File.ReadAllText(origin).Trim(),path,StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class F1Edge(bool held)
{
    internal bool Check(bool down,bool modifier){
        bool pressed=down&&!held;
        held=down;
        return pressed&&!modifier;
    }
}
