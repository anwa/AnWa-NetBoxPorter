<#
.SYNOPSIS
Takes the pictures of the manual (docs/manual/images) in German and English.

.DESCRIPTION
Runs the built Windows application with a data folder of its own (ANWA_NETBOXPORTER_DATA) against the demo server
tools/netbox-demo-server.py, so no real NetBox and no real profile is used. The pictures show invented data, the light
theme and no version of the program. Everything temporary is removed at the end. Build the solution first.

.EXAMPLE
pwsh tools/New-ManualPictures.ps1
#>
[CmdletBinding()]
param([string]$Configuration = 'Debug', [int]$Port = 18443)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -ReferencedAssemblies System.Drawing.Common, System.Drawing.Primitives, System.Private.Windows.GdiPlus, System.Private.Windows.Core @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class Picture
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect value);

    // Saves the visible part of a window with one pixel per unit; "hidden" is painted over (the version).
    public static void Save(IntPtr window, string file, Rectangle hidden)
    {
        GetWindowRect(window, out Rect all);
        DwmGetWindowAttribute(window, 9, out Rect seen, 16);
        using var full = new Bitmap(all.Right - all.Left, all.Bottom - all.Top);
        using (var g = Graphics.FromImage(full))
        {
            IntPtr dc = g.GetHdc();
            PrintWindow(window, dc, 2);
            g.ReleaseHdc(dc);
            if (!hidden.IsEmpty)
            {
                hidden.Offset(-all.Left, -all.Top);
                using var brush = new SolidBrush(full.GetPixel(hidden.Left - 2, hidden.Top + hidden.Height / 2));
                g.FillRectangle(brush, hidden);
            }
        }
        var part = Rectangle.FromLTRB(seen.Left - all.Left, seen.Top - all.Top, seen.Right - all.Left, seen.Bottom - all.Top);
        double scale = GetDpiForWindow(window) / 96.0;
        using var small = new Bitmap((int)Math.Round(part.Width / scale), (int)Math.Round(part.Height / scale));
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, new Rectangle(0, 0, small.Width, small.Height), part, GraphicsUnit.Pixel);
        }
        small.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }
}
'@
[void][Picture]::SetThreadDpiAwarenessContext(-4)

$root = Split-Path $PSScriptRoot
$images = Join-Path $root 'docs\manual\images'
$gui = Join-Path $root "src\AnWa.NetBoxPorter.Gui\bin\$Configuration\net11.0-windows\NetBoxPorter.exe"
$cli = Join-Path $root "src\AnWa.NetBoxPorter.Cli\bin\$Configuration\net10.0\netbox-porter.exe"
$work = Join-Path ([IO.Path]::GetTempPath()) "netbox-porter-pictures-$PID"
# A neutral folder, because its path is visible in the pictures.
$public = 'C:\Users\Public\Documents\NetBox'
if (Test-Path $public) { throw "$public already exists; the script needs this folder for itself." }

$UIA = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]

function Wait-Until([scriptblock]$Condition, [string]$What) {
    for ($i = 0; $i -lt 100; $i++) {
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 150
    }
    throw "Timeout: $What"
}

function Find-Element($Window, [string]$Id, [string]$Name) {
    $property, $value = if ($Id) { $UIA::AutomationIdProperty, $Id } else { $UIA::NameProperty, $Name }
    $Window.FindFirst($Tree::Descendants, [System.Windows.Automation.PropertyCondition]::new($property, $value))
}

function Get-Window([string]$Id) {
    # Only windows of the application started here; owned windows are children of their owner.
    Wait-Until {
        $process = [System.Windows.Automation.PropertyCondition]::new($UIA::ProcessIdProperty, $script:app.Id)
        foreach ($top in $UIA::RootElement.FindAll($Tree::Children, $process)) {
            if ($top.Current.NativeWindowHandle -and (Find-Element $top $Id)) {
                $kind = [System.Windows.Automation.PropertyCondition]::new($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
                $inner = @($top.FindAll($Tree::Descendants, $kind) | Where-Object { Find-Element $_ $Id })
                return $(if ($inner) { $inner[-1] } else { $top })
            }
        }
    } "window with $Id"
}

function Invoke-Button($Window, [string]$Id, [string]$Name) {
    $button = Wait-Until { $b = Find-Element $Window $Id $Name; if ($b -and $b.Current.IsEnabled) { $b } } "button $Id$Name"
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-Text($Window, [string]$Id, [string]$Text) {
    (Find-Element $Window $Id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

# The version is part of the title bar template and so only in the raw view.
function Find-Raw($Element, [string]$Name, [int]$Depth) {
    if ($Element.Current.Name -eq $Name) { return $Element }
    if ($Depth -eq 8) { return }
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    for ($child = $walker.GetFirstChild($Element); $child; $child = $walker.GetNextSibling($child)) {
        if ($found = Find-Raw $child $Name ($Depth + 1)) { return $found }
    }
}

function Save-Picture($Window, [string]$Name) {
    Start-Sleep -Milliseconds 700
    $hidden = [System.Drawing.Rectangle]::Empty
    if ($found = Find-Raw $Window $script:version 0) {
        $r = $found.Current.BoundingRectangle
        $hidden = [System.Drawing.Rectangle]::new($r.X - 1, $r.Y - 1, $r.Width + 2, $r.Height + 2)
    }
    [Picture]::Save($Window.Current.NativeWindowHandle, (Join-Path $images "$Name.$language.png"), $hidden)
    Write-Host "$Name.$language.png"
}

$saved = @{ Data = $env:ANWA_NETBOXPORTER_DATA; Proxy = $env:HTTPS_PROXY }
$app = $server = $null
try {
    New-Item -ItemType Directory $work, $public, $images -Force | Out-Null

    # A certificate authority for this run only; it is trusted by the two profiles, not by Windows.
    $hash = [Security.Cryptography.HashAlgorithmName]::SHA256
    $curve = [Security.Cryptography.ECCurve+NamedCurves]::nistP256
    $from, $to = [DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(2)
    $caRequest = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Example CA', [Security.Cryptography.ECDsa]::Create($curve), $hash)
    $caRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true, $false, 0, $true))
    $ca = $caRequest.CreateSelfSigned($from, $to)
    $key = [Security.Cryptography.ECDsa]::Create($curve)
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=netbox.example.com', $key, $hash)
    $names = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    'netbox.example.com', 'netbox-lab.example.com' | ForEach-Object { $names.AddDnsName($_) }
    $request.CertificateExtensions.Add($names.Build())
    $certificate = $request.Create($ca, $from.AddHours(1), $to.AddHours(-1), [byte[]](1, 2, 3, 4))
    Set-Content (Join-Path $public 'ca.crt') $ca.ExportCertificatePem()
    Set-Content (Join-Path $work 'server.pem') $certificate.ExportCertificatePem()
    Set-Content (Join-Path $work 'server.key') $key.ExportPkcs8PrivateKeyPem()

    $env:HTTPS_PROXY = "http://127.0.0.1:$Port"
    $version = ([string](& $cli --version)).Split('+')[0].Trim()

    foreach ($language in 'de', 'en') {
        $text = @{ de = @{ New = 'Neu'; Menu = 'Geräte'; Yes = 'Übernehmen' }; en = @{ New = 'New'; Menu = 'Devices'; Yes = 'Apply' } }[$language]
        $export = Join-Path $public 'berlin.yaml'
        $env:ANWA_NETBOXPORTER_DATA = Join-Path $work $language
        $server = Start-Process python -PassThru -NoNewWindow -ArgumentList "`"$PSScriptRoot\netbox-demo-server.py`" $Port `"$work\server.pem`" `"$work\server.key`""

        # A token made up for this run; the demo server does not check it.
        $token = -join (1..40 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
        foreach ($p in @(('prod', 'netbox'), ('lab', 'netbox-lab'))) {
            $token | & $cli profile add --name $p[0] --url "https://$($p[1]).example.com" --ca-cert "$public\ca.crt" --token-stdin | Out-Null
            if ($LASTEXITCODE) { throw "profile add: exit code $LASTEXITCODE" }
        }
        & $cli language $language | Out-Null
        $settings = Join-Path $env:ANWA_NETBOXPORTER_DATA 'settings.json'
        $json = Get-Content $settings -Raw | ConvertFrom-Json -AsHashtable
        $json.theme = 'light'
        $json | ConvertTo-Json -Depth 10 | Set-Content $settings

        $app = Start-Process $gui -PassThru
        $main = Get-Window 'ProfileList'
        # The profiles are sorted by name: lab, prod.
        $item = [System.Windows.Automation.PropertyCondition]::new($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
        $list = Wait-Until { $f = (Find-Element $main 'ProfileList').FindAll($Tree::Children, $item); if ($f.Count -eq 2) { , $f } } 'profiles'
        $lab, $prod = $list[0], $list[1]
        $select = { param($profileItem) $profileItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }

        & $select $prod
        Invoke-Button $main 'TestButton'
        Wait-Until { $b = Find-Element $main '' 'porter'; $b } 'connection test' | Out-Null
        Save-Picture $main 'main'

        Invoke-Button $main '' $text.New
        $dialog = Get-Window 'UrlBox'
        Set-Text $dialog 'NameBox' 'branch'
        Set-Text $dialog 'UrlBox' 'https://netbox-branch.example.com'
        Save-Picture $dialog 'profile'
        $dialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        Start-Sleep -Milliseconds 400

        Invoke-Button $main 'ExportButton'
        $window = Get-Window 'EndpointTree'
        $check = Wait-Until { Find-Element (Find-Element $window 'EndpointTree') '' $text.Menu } 'object types'
        $boxes = [System.Windows.Automation.PropertyCondition]::new($UIA::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)
        $check = (Find-Element $window 'EndpointTree').FindAll($Tree::Descendants, $boxes) | Where-Object { $_.Current.Name -eq $text.Menu } | Select-Object -First 1
        $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        Set-Text $window 'FilterBox' "dcim.devices:site=berlin`r`ndcim.interfaces:site=berlin"
        (Find-Element $window 'DependenciesBox').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        Set-Text $window 'TargetBox' $export
        Invoke-Button $window 'ExportButton'
        Wait-Until { Test-Path $export } 'export' | Out-Null
        Save-Picture $window 'export'
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()

        & $select $lab
        Invoke-Button $main 'ImportButton'
        $window = Get-Window 'SourceBox'
        Set-Text $window 'SourceBox' $export
        Invoke-Button $window 'LoadButton'
        Invoke-Button $window 'PlanButton'
        Wait-Until { (Find-Element $window 'ApplyButton').Current.IsEnabled } 'plan' | Out-Null
        Save-Picture $window 'import-plan'
        Invoke-Button $window 'ApplyButton'
        # The question has a button of the same name.
        $yes = Wait-Until {
            $name = [System.Windows.Automation.PropertyCondition]::new($UIA::NameProperty, $text.Yes)
            $window.FindAll($Tree::Descendants, $name) |
                Where-Object { $_.Current.AutomationId -ne 'ApplyButton' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button } |
                Select-Object -First 1
        } 'question'
        $yes.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-Until { Find-Element $window 'SaveLogButton' } 'result' | Out-Null
        Save-Picture $window 'import-result'

        $app | Stop-Process; $app.WaitForExit(); $app = $null
        $server | Stop-Process; $server.WaitForExit(); $server = $null
        Remove-Item $export
    }
}
finally {
    $app, $server | Where-Object { $_ -and -not $_.HasExited } | Stop-Process
    $env:ANWA_NETBOXPORTER_DATA = $saved.Data
    $env:HTTPS_PROXY = $saved.Proxy
    Remove-Item $work, $public -Recurse -Force -ErrorAction SilentlyContinue
}
