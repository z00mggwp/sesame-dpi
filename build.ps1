# Builds with the compiler that is part of every Windows 10 and 11. Nothing has to be installed.
param([switch]$Tests, [switch]$NoApp)
$ErrorActionPreference = 'Stop'
$net = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force $out | Out-Null
$src = Get-ChildItem "$PSScriptRoot\src\*.cs"
if (-not $NoApp) {
    & "$net\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /warnaserror+ /target:winexe /platform:anycpu /main:Sesame.Program `
        "/win32manifest:$PSScriptRoot\src\app.manifest" "/win32icon:$PSScriptRoot\src\icon.ico" "/resource:$PSScriptRoot\src\window.xaml,window.xaml" "/out:$out\SesameDPI.exe" `
        "/lib:$net\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $src.FullName
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
if ($Tests) {
    $core = $src | Where-Object { $_.Name -notin 'MainWindow.cs', 'Program.cs' }
    & "$net\csc.exe" /nologo /utf8output /codepage:65001 /warnaserror+ /main:Tests "/out:$out\tests.exe" $core.FullName "$PSScriptRoot\tests\Tests.cs"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
