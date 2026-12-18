using System.Security.Principal;

namespace DesktopKit;

// The task starts a single fixed binary. The only session data it accepts are
// a process ID and nonce pointing to the host's pre-existing event handles.
internal static class FanSession
{
    public static readonly string User=WindowsIdentity.GetCurrent().User!.Value;
    public static readonly string TaskName="DesktopKit.Fans."+User;
    public static readonly string Install=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"DesktopKit","Fans",User);
    public static string Executable=>Path.Combine(Install,"DesktopKit.Fans.exe");
    public static string Origin=>Path.Combine(Install,"host.txt");
    public static string Approval=>Path.Combine(Install,"fan-groups-approval.json");
    public static string Link=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopKit","fan-session.txt");
    public static bool InstalledFor(string? path){
        try{
            return File.Exists(Executable)&&File.Exists(Origin)&&
                string.Equals(File.ReadAllText(Origin).Trim(),path,StringComparison.OrdinalIgnoreCase);
        }catch(Exception){return false;}
    }
}
