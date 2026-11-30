$ErrorActionPreference = 'Stop'
$frameworkFolder = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$framework = Join-Path $env:WINDIR ("Microsoft.NET\" + $frameworkFolder + "\v4.0.30319")
$wpf = Join-Path $framework 'WPF'
$compiler = Join-Path $framework 'csc.exe'
$outDir = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$assembly = Join-Path $outDir 'FX-Widget.exe'
$xaml = Join-Path $PSScriptRoot 'Widget.xaml'
$references = @(
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Web.Extensions.dll'),
    (Join-Path $framework 'System.Security.dll')
) | ForEach-Object { "/r:$_" }
$sources = 'HanaRate.cs','Providers.cs','Widgets.cs','Editors.cs','AssemblyInfo.cs','Trends.cs','BankComparison.cs' | ForEach-Object {
    Join-Path $PSScriptRoot $_
}
# samples 폴더의 예시 배경 사진을 실행 파일 안에 넣습니다 (메뉴: 배경 사진 → 예시 배경).
$sampleDir = Join-Path $PSScriptRoot 'samples'
$samples = @()
if (Test-Path $sampleDir) {
    $samples = Get-ChildItem -Path $sampleDir -Filter '*.jpg' | ForEach-Object {
        "/resource:$($_.FullName),Samples.$($_.Name)"
    }
}
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ "/out:$assembly" "/resource:$xaml,Widget.xaml" @samples @references @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
Write-Output $assembly
