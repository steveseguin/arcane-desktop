# Run in a signed-in, unlocked Windows session with the desktop and engine installed.
using namespace System.Windows.Automation
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]]$Models,
    [switch]$RequireB70
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
# The Windows file picker is driven with window messages. UI Automation does not always expose its controls.
Add-Type -Namespace Arcane -Name Picker -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
[DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr dialog, int id);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
[DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
public static IntPtr FileName(IntPtr dialog) {
    IntPtr box = GetDlgItem(dialog, 1148);
    if (box == IntPtr.Zero) return IntPtr.Zero;
    IntPtr combo = FindWindowEx(box, IntPtr.Zero, "ComboBox", null);
    return combo == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(combo, IntPtr.Zero, "Edit", null);
}
public static void Open(IntPtr dialog, string path) {
    const uint WM_SETTEXT = 0x000C, BM_CLICK = 0x00F5, SMTO_ABORTIFHUNG = 2, SMTO_ERRORONEXIT = 32;
    IntPtr edit = FileName(dialog), button = GetDlgItem(dialog, 1), result;
    if (edit == IntPtr.Zero || button == IntPtr.Zero)
        throw new InvalidOperationException("The GGUF picker controls disappeared.");
    if (SendMessageTimeout(edit, WM_SETTEXT, IntPtr.Zero, path, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, 5000, out result) == IntPtr.Zero)
        throw new InvalidOperationException("The GGUF picker failed to respond within five seconds.");
    if (result == IntPtr.Zero)
        throw new InvalidOperationException("The GGUF picker rejected the file name.");
    if (!PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero))
        throw new InvalidOperationException("Could not send the Open click to the GGUF picker.");
}
'@
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Arcane Desktop.lnk'
$app = (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath
if ($app -ne "$env:LOCALAPPDATA\Programs\Arcane Desktop\ArcaneDesktop.exe") {
    throw 'Check the installed Start menu shortcut.'
}
$paths = foreach ($model in $Models) { (Resolve-Path -LiteralPath $model).Path }
if ($RequireB70) {
    $intel = Get-CimInstance Win32_VideoController | Where-Object {
        $_.PNPDeviceID -like 'PCI\VEN_8086*' -and $_.Name -match '\bB70\b'
    }
    if (!$intel) { throw 'No physical Intel Arc Pro B70 reported by Windows.' }
    $intel | Select-Object Name,DriverVersion | Format-Table
}

function Find-ArcaneElement($id, $root = $window, $type = $null) {
    $filter = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $id)
    if ($type) {
        $filter = [AndCondition]::new($filter, [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, $type))
    }
    $root.FindFirst([TreeScope]::Descendants, $filter)
}
function Invoke-ArcaneButton($id, $root = $window) {
    $control = Find-ArcaneElement $id $root ([ControlType]::Button)
    $control.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}
function Wait-ArcaneControl([scriptblock]$Condition, [string]$Description, [int]$Seconds = 90) {
    $end = (Get-Date).AddSeconds($Seconds)
    do {
        if ($client.HasExited) { throw "Desktop exited during $Description" }
        if ($window) {
            $errorText = (Find-ArcaneElement 'Notice').Current.Name
            if ($errorText -and $errorText -notlike 'GPU test passed on *') { throw $errorText }
        }
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 100
    } while ((Get-Date) -lt $end)
    throw "Timed out during $Description"
}
function Send-ArcaneMessage($text, $turn) {
    $prompt = (Find-ArcaneElement 'Prompt').GetCurrentPattern([ValuePattern]::Pattern)
    $prompt.SetValue($text)
    Invoke-ArcaneButton 'Send'
    $null = Wait-ArcaneControl {
        $prompt.Current.Value -eq '' -and (Find-ArcaneElement 'Status').Current.Name -eq 'Ready'
    } "reply $turn"
    $edit = [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Edit)
    $messages = @(
        foreach ($element in $window.FindAll([TreeScope]::Descendants, $edit)) {
            if ($element.Current.AutomationId -eq 'MessageBody') {
                $element.GetCurrentPattern([ValuePattern]::Pattern).Current.Value
            }
        }
    )
    $copy = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, 'CopyAnswer')
    $answers = @($window.FindAll([TreeScope]::Descendants, $copy))
    if ($messages -notcontains $text -or $answers.Count -ne $turn -or !$answers[-1].Current.IsEnabled) {
        throw "Missing prompt or answer on turn $turn"
    }
    Write-Host "Turn $turn ($((Find-ArcaneElement 'Usage').Current.Name))"
}

$client = Start-Process -FilePath $app -WindowStyle Hidden -PassThru
$window = $null
$dialogFilter = [PropertyCondition]::new([AutomationElement]::ClassNameProperty, '#32770')
try {
    $filter = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, $client.Id)
    $window = Wait-ArcaneControl {
        $w = [AutomationElement]::RootElement.FindFirst([TreeScope]::Children, $filter)
        if ($w -and (Find-ArcaneElement 'Status' $w)) { $w }
    } 'startup' 15
    Invoke-ArcaneButton 'Advanced'
    Write-Host "Runtime $((Find-ArcaneElement 'Runtime').Current.Name)"
    foreach ($path in $paths) {
        Write-Host (Split-Path -Leaf $path)
        Invoke-ArcaneButton 'NewChat'
        Invoke-ArcaneButton 'Model'
        $picker = Wait-ArcaneControl {
            $d = $window.FindFirst([TreeScope]::Descendants, $dialogFilter)
            if ($d) {
                $h = [IntPtr]$d.Current.NativeWindowHandle
                if ([Arcane.Picker]::FileName($h) -ne [IntPtr]::Zero -and [Arcane.Picker]::GetDlgItem($h, 1) -ne [IntPtr]::Zero) { $h }
            }
        } 'GGUF file picker' 15
        [Arcane.Picker]::Open($picker, $path)
        $null = Wait-ArcaneControl {
            (Find-ArcaneElement 'Status').Current.Name -eq 'Ready' -and
                (Find-ArcaneElement 'ModelName').Current.Name -eq [IO.Path]::GetFileNameWithoutExtension($path)
        } 'model load'
        $device = (Find-ArcaneElement 'Runtime').Current.Name
        Write-Host $device
        if ($RequireB70 -and $device -notmatch '\bB70\b') {
            throw 'The actual engine device was not a B70. Check the Level Zero index.'
        }
        Invoke-ArcaneButton 'TestGpu'
        $null = Wait-ArcaneControl { (Find-ArcaneElement 'Notice').Current.Name -like 'GPU test passed on *' } 'one-token GPU test'
        Invoke-ArcaneButton 'Dismiss'
        Send-ArcaneMessage 'What is 2 + 2? Answer with just the number.' 1
        Send-ArcaneMessage 'Add one to that answer. Reply with just the new number.' 2
        Invoke-ArcaneButton 'Unload'
        $null = Wait-ArcaneControl { (Find-ArcaneElement 'Status').Current.Name -eq 'Idle' } 'unload'
        Write-Host 'PASS load, two replies and unload'
    }
} finally {
    if (!$client.HasExited) {
        if ($window) {
            $dialog = $window.FindFirst([TreeScope]::Descendants, $dialogFilter)
            if ($dialog) { $dialog.GetCurrentPattern([WindowPattern]::Pattern).Close() }
            $window.GetCurrentPattern([WindowPattern]::Pattern).Close()
        } else { $null = $client.CloseMainWindow() }
        if (!$client.WaitForExit(8000)) { $client.Kill(); throw 'Desktop did not close.' }
    }
}
if ($client.ExitCode -or (Get-CimInstance Win32_Process -Filter "ParentProcessId = $($client.Id) AND Name = 'arcane.exe'")) {
    throw 'Unexpected desktop exit or orphaned worker.'
}
Write-Host 'PASS shutdown'
