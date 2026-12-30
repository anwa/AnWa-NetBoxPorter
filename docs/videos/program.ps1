# Shared by the recording scripts of the website and the introduction film: starts AnWa NetBoxPorter with invented data and drives it.
# Needs $Work of the calling script and a built solution. Both NetBox instances are tools/netbox-demo-server.py on this computer; the
# settings of the user are not touched, because ANWA_NETBOXPORTER_DATA names a folder below $Work.
. "$PSScriptRoot\..\..\..\video-kit\capture.ps1"

$repository = (Resolve-Path "$PSScriptRoot\..\..").Path
$gui = "$repository\src\AnWa.NetBoxPorter.Gui\bin\Debug\net11.0-windows\NetBoxPorter.exe"
$cli = "$repository\src\AnWa.NetBoxPorter.Cli\bin\Debug\net10.0\netbox-porter.exe"
$port = 18443
# A neutral folder, because its path is visible in the pictures.
$public = 'C:\Users\Public\Documents\NetBox'
$export = "$public\berlin.yaml"
$words = @{
    de = @{ New = 'Neu'; Profile = 'Neues Profil'; Devices = 'Geräte'; Yes = 'Übernehmen'; None = 'Keine übernehmen'; From = 'Export aus „prod“'; Into = 'Import nach „lab“'; Manual = 'Handbuch'; Types = 'Gerätetypen' }
    en = @{ New = 'New'; Profile = 'New profile'; Devices = 'Devices'; Yes = 'Apply'; None = 'Import none'; From = 'Export from “prod”'; Into = 'Import into “lab”'; Manual = 'Manual'; Types = 'Device Types' }
}

# A certificate authority for this run only; the two profiles trust it, Windows does not.
function New-Certificate {
    $hash = [Security.Cryptography.HashAlgorithmName]::SHA256
    $curve = [Security.Cryptography.ECCurve+NamedCurves]::nistP256
    $from, $to = [DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(2)
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Example CA', [Security.Cryptography.ECDsa]::Create($curve), $hash)
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true, $false, 0, $true))
    $ca = $request.CreateSelfSigned($from, $to)
    $key = [Security.Cryptography.ECDsa]::Create($curve)
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=netbox.example.com', $key, $hash)
    $names = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    'netbox.example.com', 'netbox-lab.example.com' | ForEach-Object { $names.AddDnsName($_) }
    $request.CertificateExtensions.Add($names.Build())
    $certificate = $request.Create($ca, $from.AddHours(1), $to.AddHours(-1), [byte[]](1, 2, 3, 4))
    Set-Content "$public\ca.crt" $ca.ExportCertificatePem()
    Set-Content "$script:data\server.pem" $certificate.ExportCertificatePem()
    Set-Content "$script:data\server.key" $key.ExportPkcs8PrivateKeyPem()
}

# Starts the two demo instances and the program with the profiles prod and lab.
function Start-Program([string]$language, [string]$theme, [string]$folder = $language) {
    if (Test-Path $public) { throw "$public already exists; the script needs this folder for itself." }
    $script:w = $words[$language]
    $script:target = [IO.Path]::GetFullPath("$Work\$folder")
    $script:data = "$script:target\data"
    Remove-Item $script:data -Recurse -Force -ErrorAction SilentlyContinue
    $null = New-Item -ItemType Directory -Force $script:data, $public
    $script:started = $true
    $script:saved = @{ Data = $env:ANWA_NETBOXPORTER_DATA; Proxy = $env:HTTPS_PROXY; Path = $env:PATH }
    $env:ANWA_NETBOXPORTER_DATA = "$script:data\settings"
    $env:HTTPS_PROXY = "http://127.0.0.1:$port"
    $env:PATH = "$(Split-Path $cli);$env:PATH"
    New-Certificate
    $script:server = Start-Process python -PassThru -WindowStyle Hidden -ArgumentList "`"$repository\tools\netbox-demo-server.py`" $port `"$script:data\server.pem`" `"$script:data\server.key`""

    # A token made up for this run; the demo server does not check it.
    $token = -join (1..40 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    foreach ($p in @(('prod', 'netbox'), ('lab', 'netbox-lab'))) {
        $token | & $cli profile add --name $p[0] --url "https://$($p[1]).example.com" --ca-cert "$public\ca.crt" --token-stdin | Out-Null
        if ($LASTEXITCODE) { throw "profile add: exit code $LASTEXITCODE" }
    }
    & $cli language $language | Out-Null
    $settings = "$env:ANWA_NETBOXPORTER_DATA\settings.json"
    $json = Get-Content $settings -Raw | ConvertFrom-Json -AsHashtable
    $json.theme = $theme
    $json | ConvertTo-Json -Depth 10 | Set-Content $settings
    Start-Recording -Exe $gui -Work $script:target -MainTitle 'AnWa NetBoxPorter'
}

# Ends only what Start-Program has started and removes its folders; the pictures stay.
function Stop-Program {
    if (!$script:started) { return }
    if ($script:app) { Stop-Recording }
    if ($script:server -and !$script:server.HasExited) { $script:server.Kill(); $script:server.WaitForExit() }
    $env:ANWA_NETBOXPORTER_DATA, $env:HTTPS_PROXY, $env:PATH = $script:saved.Data, $script:saved.Proxy, $script:saved.Path
    Remove-Item $script:data, $public -Recurse -Force -ErrorAction SilentlyContinue
    $script:app = $script:server = $null
    $script:started = $false
}

function Wait-For([scriptblock]$condition, [string]$what) {
    foreach ($try in 1..100) { $result = & $condition; if ($result) { return $result }; Start-Sleep -Milliseconds 150 }
    throw "Timeout: $what"
}

# Elements of the present window by their name in XAML, which does not depend on the language.
function Find-Id([string]$id) { Wait-For { $script:main.FindFirst($script:Inside, (Get-Condition $script:AE::AutomationIdProperty $id)) } $id }

# Pressed in the background, because a button that opens a dialog would block.
function Invoke-Id([string]$id) {
    $e = Wait-For { $b = Find-Id $id; if ($b.Current.IsEnabled) { $b } } "enabled $id"
    $null = Start-ThreadJob { param($e) $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() } -ArgumentList $e
    Start-Sleep -Milliseconds 700
}

function Set-Id([string]$id, [string]$value) { (Get-Pattern (Find-Id $id) Value).SetValue($value) }
function Select-Id([string]$id) { (Get-Pattern (Find-Id $id) SelectionItem).Select(); Start-Sleep -Milliseconds 500 }

# Stores the place of an element of the present window for clicks and frames.
function Save-IdPoint([string]$key, [string]$id) {
    $a, $b = $script:main.Current.BoundingRectangle, (Find-Id $id).Current.BoundingRectangle
    Set-Point $key ([int]($b.Left - $a.Left)) ([int]($b.Top - $a.Top)) ([int]$b.Width) ([int]$b.Height)
}

# The window itself takes the focus, so that no field looks active.
function Clear-Focus { $script:main.SetFocus(); Start-Sleep -Milliseconds 300 }

function Select-Profile([int]$index) {
    $item = Get-Condition $script:AE::ControlTypeProperty ([Windows.Automation.ControlType]::ListItem)
    $list = Wait-For { $f = (Find-Id 'ProfileList').FindAll([Windows.Automation.TreeScope]::Children, $item); if ($f.Count -eq 2) { , $f } } 'profiles'
    (Get-Pattern $list[$index] SelectionItem).Select()
}

# The profiles are sorted by name: lab, prod.
function Open-Export {
    Select-Profile 1
    Invoke-Id 'ExportButton'
    Set-RecordingWindow $script:w.From
    # The suggested target is a folder of the user.
    Set-Id 'TargetBox' $export
    $script:devices = Wait-For { $script:main.FindAll($script:Inside, (Get-Condition $script:AE::NameProperty $script:w.Devices)) | Where-Object { $_.Current.ClassName -eq 'CheckBox' } | Select-Object -First 1 } 'object types'
}

function Set-Export {
    (Get-Pattern $script:devices Toggle).Toggle()
    Set-Id 'FilterBox' "dcim.devices:site=berlin`r`ndcim.interfaces:site=berlin"
    (Get-Pattern (Find-Id 'DependenciesBox') Toggle).Toggle()
}

function Invoke-Export {
    Invoke-Id 'ExportButton'
    $null = Wait-For { Test-Path $export } 'export'
    Start-Sleep 1
}

function Open-Import {
    Select-Profile 0
    Invoke-Id 'ImportButton'
    Set-RecordingWindow $script:w.Into
    Set-Id 'SourceBox' $export
    Invoke-Id 'LoadButton'
}

function New-Plan {
    Invoke-Id 'PlanButton'
    $null = Wait-For { (Find-Id 'ResultTitle') -and (Find-Id 'PlanButton').Current.IsEnabled } 'plan'
    Start-Sleep 1
    Clear-Focus
}

# Closes the present window and goes back to the main window.
function Close-Window { (Get-Pattern $script:main Window).Close(); Start-Sleep 1; $script:main = Find-Window 'AnWa NetBoxPorter' }

# Runs commands in a console window of its own and captures it. The prompt is written by the script, the output is real.
function Save-Console([string]$name, [string[]]$commands) {
    $title = "NetBoxPorter $name"
    $file = "$script:data\console.ps1"
    Set-Content $file @"
Add-Type -Namespace K -Name F -MemberDefinition '[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct I { public uint Size, Index; public short X, Y; public int Family, Weight; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Face; } [DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int n); [DllImport("kernel32.dll")] public static extern bool SetCurrentConsoleFontEx(System.IntPtr h, bool max, ref I info);'
`$font = [K.F+I]@{ Size = 84; Y = 24; Family = 54; Weight = 400; Face = 'Consolas' }
[void][K.F]::SetCurrentConsoleFontEx([K.F]::GetStdHandle(-11), `$false, [ref]`$font)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
[Console]::SetWindowSize(20, 5); [Console]::SetBufferSize(129, 300); [Console]::SetWindowSize(129, 36)
[Console]::CursorVisible = `$false
Set-Location '$public'
Clear-Host
foreach (`$command in Get-Content '$script:data\commands.txt') { Write-Host 'PS> ' -NoNewline -ForegroundColor DarkGray; Write-Host `$command -ForegroundColor Yellow; Invoke-Expression `$command | Out-Host; Write-Host }
[Console]::SetWindowPosition(0, 0)
`$Host.UI.RawUI.WindowTitle = '$title'
Start-Sleep 60
"@
    Set-Content "$script:data\commands.txt" $commands
    $console = Start-Process conhost.exe -PassThru -ArgumentList "pwsh -NoLogo -NoProfile -File `"$file`""
    $before = $script:main
    try {
        $script:main = Wait-For { $script:AE::RootElement.FindFirst([Windows.Automation.TreeScope]::Children, (Get-Condition $script:AE::NameProperty $title)) } $title
        Save-Still $name
        # Without the invisible frame that Windows puts around the window
        $picture = "$script:clipFolder\$name\0000.png"
        $all = [Drawing.Bitmap]::new($picture)
        $part = $all.Clone([Drawing.Rectangle]::new(8, 0, $all.Width - 16, $all.Height - 8), $all.PixelFormat)
        $all.Dispose()
        $part.Save($picture)
        $part.Dispose()
    }
    finally { $script:main = $before; if (!$console.HasExited) { $console.Kill() } }
}
