# Run once from an elevated 64-bit Windows PowerShell in the same user account.
# The only scheduled action is a fixed, administrator-installed fan module.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$InstallFrom,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256
)
$ErrorActionPreference='Stop'
$identity=[System.Security.Principal.WindowsIdentity]::GetCurrent()
$principal=New-Object Security.Principal.WindowsPrincipal $identity
if(!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -or ![Environment]::Is64BitProcess){throw 'Run in elevated 64-bit Windows PowerShell.'}
$sid=$identity.User.Value
$taskName="DesktopKit.Fans.$sid"
$source=(Get-Item -LiteralPath (Join-Path $InstallFrom 'DesktopKit.Fans.exe')).FullName
$owner=(Get-Item -LiteralPath (Join-Path $InstallFrom 'DesktopKit.exe')).FullName
if((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $ExpectedSha256){throw 'Unexpected fan executable.'}
$folder=[Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
foreach($part in 'DesktopKit','Fans',$sid){
    $folder=Join-Path $folder $part
    $item=[IO.Directory]::CreateDirectory($folder)
    if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Unexpected reparse point.'}
}
$target=Join-Path $folder 'DesktopKit.Fans.exe'
$origin=Join-Path $folder 'host.txt'
$service=New-Object -ComObject Schedule.Service
$service.Connect()
$root=$service.GetFolder('\')
$existing=$root.GetTasks(1) | Where-Object Name -eq $taskName
if($existing){
    if($existing.Definition.Actions.Count -ne 1 -or $existing.Definition.Actions.Item(1).Path -ne $target){throw 'Task name conflict.'}
    if($existing.State -eq 4){throw 'Exit DesktopKit first.'}
}
foreach($file in $target,$origin){
    if((Test-Path -LiteralPath $file) -and ((Get-Item -Force -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected file redirection.'}
}
# Both files inherit the protected permissions of Program Files.
[IO.File]::WriteAllBytes($target,[IO.File]::ReadAllBytes($source))
if((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $ExpectedSha256){throw 'Failed verification.'}
[IO.File]::WriteAllText($origin,$owner,[Text.UTF8Encoding]::new($false))
$definition=$service.NewTask(0)
$definition.RegistrationInfo.Description='DesktopKit motherboard fan groups. Started on demand by DesktopKit after user confirmation.'
$definition.Principal.UserId=$sid
$definition.Principal.LogonType=3
$definition.Principal.RunLevel=1
$definition.Settings.AllowDemandStart=$true
$definition.Settings.MultipleInstances=2
$definition.Settings.Hidden=$false
$definition.Settings.DisallowStartIfOnBatteries=$false
$definition.Settings.StopIfGoingOnBatteries=$false
$definition.Settings.ExecutionTimeLimit='PT0S'
$action=$definition.Actions.Create(0)
$action.Path=$target
$action.WorkingDirectory=$folder
$action.Arguments='--managed'
$access="D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGX;;;$sid)"
$task=$root.RegisterTaskDefinition($taskName,$definition,6,$sid,$null,3,$access)
if(!$task.Enabled -or $task.Definition.Triggers.Count -ne 0 -or $task.Definition.Actions.Item(1).Path -ne $target){throw 'Task verification failed.'}
Write-Output ('Ready: '+$task.Name)
