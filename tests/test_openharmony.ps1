# Run from the repository root with PowerShell. No Unity or HarmonyOS SDK needed.
$ErrorActionPreference = 'Stop'
Add-Type -Path @(
    'Assets/LovePlusDemo/Scripts/LovePlusFoldLayout.cs',
    'Assets/LovePlusDemo/Editor/LovePlusHarmonyExport.cs'
)

function Assert-LayoutCondition([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

$layout = [LovePlus.Demo.LovePlusFoldLayout]
$cases = @(
    # width, height, safe left/bottom/right/top, hinge left/bottom/right/top
    @(1080,2444,0,0,1080,2444,0,0,0,0),
    @(2210,2416,0,0,2210,2416,0,0,0,0),
    @(1080,2444,0,65,1080,2344,0,0,0,0),
    @(2210,2416,0,64,2210,2310,0,0,0,0),
    @(2416,2210,100,24,2380,2200,0,0,0,0),
    @(2210,2416,0,0,2210,2416,1024,0,1186,2416),
    @(2416,2210,0,0,2416,2210,0,1024,2416,1186),
    @(1450,2050,20,50,1450,1990,340,-20,380,2120),
    @(940,2100,0,0,940,2100,-100,0,-70,2100),
    @(1080,2444,0,65,1080,2344,0,0,0,0)
)
foreach ($item in $cases) {
    $w,$h,$l,$b,$r,$t,$x1,$y1,$x2,$y2 = $item
    $view = $layout::Fit($w,$h,$l,$b,$r,$t,$x1,$y1,$x2,$y2)
    Assert-LayoutCondition ($view.Scale -gt 0) 'Zero scale'
    Assert-LayoutCondition ($view.X -ge $l - 0.01 -and $view.X + $view.Width -le $r + 0.01) 'Width exceeds safe area'
    Assert-LayoutCondition ($view.Y -ge $b - 0.01 -and $view.Y + $view.Height -le $t + 0.01) 'Height exceeds safe area'
    Assert-LayoutCondition ([Math]::Abs($view.Width / $view.Scale - 240) -lt 0.01) 'Design width changed'
    Assert-LayoutCondition ($view.Height / $view.Scale -ge 524.99) 'Footer cropped'
    Assert-LayoutCondition ($view.X + $view.Width -le $x1 + 0.01 -or $view.X -ge $x2 - 0.01 -or
        $view.Y + $view.Height -le $y1 + 0.01 -or $view.Y -ge $y2 - 0.01) 'Hinge overlaps content'
}
Assert-LayoutCondition ($layout::Fit(2210,2416,0,0,2210,2416,1024,0,1186,2416).X -lt 100) 'Book pane'
Assert-LayoutCondition ($layout::Fit(2416,2210,0,0,2416,2210,0,1024,2416,1186).Y -eq 1186) 'Tabletop pane'
Assert-LayoutCondition ($layout::Fit(0,0,0,0,0,0,0,0,0,0).Scale -eq 0) 'Transient zero dimensions'
Assert-LayoutCondition ($layout::Fit(1080,2444,0,0,0,0,0,0,0,0).Width -eq 1080) 'Empty safe area'
Assert-LayoutCondition ($layout::Fit(2210,2416,0,0,2210,2416,0,0,0,0).X -gt 500) 'Unfolded centering'

$project = Join-Path (Get-Location) 'Builds/tmp/ohos-export-test'
$entry = Join-Path $project 'entry/src/main/ets/entryability'
New-Item -ItemType Directory -Force -Path $entry | Out-Null
$file = Join-Path $entry 'Main.ets'
@"
export default class TuanjiePlayerAbility extends UIAbility {
  onWindowStageCreate(stage: window.WindowStage): void {}
  onWindowStageDestroy() {}
}
"@ | Set-Content -LiteralPath $file
$hostFile = (Resolve-Path 'tools/openharmony/LovePlusHost.ets').Path
[LovePlus.Demo.Editor.LovePlusHarmonyExport]::Install($project, $hostFile)
$first = Get-Content -LiteralPath $file -Raw
[LovePlus.Demo.Editor.LovePlusHarmonyExport]::Install($project, $hostFile)
Assert-LayoutCondition ($first -ceq (Get-Content -LiteralPath $file -Raw)) 'Repeated export duplicated the host'
Assert-LayoutCondition ($first.Contains('this.nlppHost.attach(this.context, stage);') -and
    $first.Contains('this.nlppHost.detach();')) 'Missing host lifecycle'
Assert-LayoutCondition (Test-Path (Join-Path $entry 'LovePlusHost.ets')) 'Missing host file'
$platform = Get-Content 'Assets/LovePlusRuntime/Runtime/LovePlusContentPlatform.cs' -Raw
$indexSource = Get-Content 'Assets/LovePlusRuntime/Runtime/LovePlusResources.cs' -Raw
$indexType = [regex]::Match($indexSource, '(?s)public sealed class LovePlusUnityIndex.*?\n    }').Value
Add-Type -TypeDefinition @"
#define UNITY_OPENHARMONY
$platform
namespace LovePlus.Content {
    $indexType
    public sealed class LovePlusUnityBundle {}
    public sealed class LovePlusUnityAsset {}
}
"@
$index = [LovePlus.Content.LovePlusUnityIndex]::new()
$index.schema = 'loveplus-unity-index-v1'
$index.bundles = @()
$index.assets = @()
$index.target = 'OpenHarmony'
[LovePlus.Content.LovePlusContentPlatform]::ValidateIndex($index)
foreach ($other in @('Android','iOS')) {
    $index.target = $other
    $rejected = $false
    try { [LovePlus.Content.LovePlusContentPlatform]::ValidateIndex($index) }
    catch [System.IO.InvalidDataException] { $rejected = $true }
    Assert-LayoutCondition $rejected "Wrong platform accepted: $other"
}
'OpenHarmony layout, export and package target checks passed.'
