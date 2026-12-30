<#
Captures the views of the introduction film in the dark theme, against the demo server with invented data. Build the solution first.
pwsh docs\videos\intro\record.ps1 -Language de
#>
param([ValidateSet('de', 'en')][string]$Language = 'de', [string]$Work = "$PSScriptRoot\..\..\..\dist\videos\work")
. "$PSScriptRoot\..\program.ps1"

try {
    Start-Program $Language 'dark' @{ de = 'intro'; en = 'intro-en' }[$Language]
    Select-Profile 1
    Invoke-Id 'TestButton'
    $null = Find-Element 'porter'
    foreach ($id in 'TestButton', 'ExportButton', 'ImportButton') { Save-IdPoint $id $id }
    Save-Still 'main'
    Invoke-Button $w.New
    Save-Still 'profile' $w.Profile
    (Get-Pattern (Find-Window $w.Profile) Window).Close()
    Start-Sleep 1

    Open-Export
    foreach ($e in $main.FindAll($Inside, (Get-Condition $AE::ClassNameProperty 'TreeViewItem')) | Select-Object -First 2) { (Get-Pattern $e ExpandCollapse).Expand() }
    Start-Sleep 1
    (Get-Pattern $devices Toggle).Toggle()
    Save-Still 'types'
    Select-Id 'ApiLayoutRadio'
    Save-Still 'types-api'
    Select-Id 'MenuLayoutRadio'
    (Get-Pattern $devices Toggle).Toggle()
    Set-Export
    foreach ($id in 'FilterBox', 'DependenciesBox', 'TargetBox') { Save-IdPoint $id $id }
    Save-IdPoint 'start' 'ExportButton'
    Clear-Focus
    Save-Still 'export'
    Invoke-Export
    Clear-Focus
    Save-Still 'exported'
    Close-Window
    Save-Console 'yaml' "Get-Content berlin.yaml | Select-Object -Skip 23 -First 33"

    Open-Import
    Start-Sleep 1
    Save-IdPoint 'types' 'TypeTree'
    # The three modes in one frame
    $a, $b, $c = $main.Current.BoundingRectangle, (Find-Id 'UpsertRadio').Current.BoundingRectangle, (Find-Id 'UpdateOnlyRadio').Current.BoundingRectangle
    Set-Point 'modes' ([int]($b.Left - $a.Left)) ([int]($b.Top - $a.Top)) ([int]($c.Right - $b.Left)) ([int]$b.Height)
    Save-IdPoint 'plan' 'PlanButton'
    Clear-Focus
    Save-Still 'loaded'
    New-Plan
    foreach ($id in 'ResultMessage', 'EntryGrid') { Save-IdPoint $id $id }
    Save-Still 'plan'

    # Only one device: the objects that it needs come along.
    Invoke-Button $w.None
    (Get-Pattern (Find-Element 'berlin / sw-ber-01' 'CheckBox') Toggle).Toggle()
    Start-Sleep 1
    Save-IdPoint 'SelectionText' 'SelectionText'
    Clear-Focus
    Save-Still 'selected'

    # Without the device types the plan has errors.
    $types = Get-Pattern (Find-Element $w.Types 'CheckBox') Toggle
    $types.Toggle()
    New-Plan
    Save-Still 'errors'
    $types.Toggle()
    New-Plan

    Save-IdPoint 'apply' 'ApplyButton'
    Invoke-Id 'ApplyButton'
    $yes = Wait-For { $main.FindAll($Inside, (Get-Condition $AE::NameProperty $w.Yes)) | Where-Object { $_.Current.ClassName -eq 'Button' -and $_.Current.AutomationId -ne 'ApplyButton' } | Select-Object -First 1 } 'question'
    # The question is a window of its own.
    $question = $yes
    while ($question.Current.ControlType -ne [Windows.Automation.ControlType]::Window) { $question = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($question) }
    $import, $script:main = $main, $question
    Save-Still 'question'
    $script:main = $import
    (Get-Pattern $yes Invoke).Invoke()
    Save-IdPoint 'log' 'SaveLogButton'
    Clear-Focus
    Save-Still 'result'

    # The button of the import window opens the topic of this window.
    $null = Start-ThreadJob { param($e) $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() } -ArgumentList $main.FindFirst($Inside, (Get-Condition $AE::NameProperty $w.Manual))
    (Get-Pattern (Find-Window $w.Manual) Transform).Resize(1440, 900)
    Save-Still 'manual' $w.Manual
    (Get-Pattern (Find-Window $w.Manual) Window).Close()
    Close-Window
    # Dark, then like Windows, then light
    Invoke-Id 'ThemeButton'
    Invoke-Id 'ThemeButton'
    Save-Still 'light'
}
finally { Stop-Program }

# The import has filled the target, so the command line starts with new instances.
try {
    Start-Program $Language 'dark' @{ de = 'intro'; en = 'intro-en' }[$Language]
    Save-Console 'cli' 'netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=berlin -d -o berlin.yaml', 'netbox-porter import -p lab -i berlin.yaml --details'
}
finally { Stop-Program }
