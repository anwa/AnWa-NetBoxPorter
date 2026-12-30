<#
Takes the pictures of the website that are not in the manual again, in German and English, against the demo server with invented data.
Build the solution first.
pwsh docs\website\screenshots.ps1
#>
param([string[]]$Languages = @('de', 'en'), [string]$Work = "$PSScriptRoot\..\..\dist\website\work")
. "$PSScriptRoot\..\videos\program.ps1"

foreach ($language in $Languages) {
    try {
        Start-Program $language 'dark'
        Open-Export
        Set-Export
        Invoke-Export
        Close-Window
        Open-Import
        New-Plan
        Save-Still 'dark'
        Save-Console 'cli' 'netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=berlin -d -o berlin.yaml', 'netbox-porter import -p lab -i berlin.yaml --details'
    }
    finally { Stop-Program }
    foreach ($name in 'dark', 'cli') { Copy-Item "$Work\$language\clips\$name\0000.png" "$PSScriptRoot\screenshots\$name.$language.png" }
}
