# Собирает Kraypad.exe компилятором, который встроен в Windows. Перед сборкой закройте Kraypad.
param([string]$Out = "$PSScriptRoot\Kraypad.exe", [string[]]$Extra = @(), [string]$Main = 'Kraypad.Program', [string]$Payload)
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = @(Get-ChildItem "$PSScriptRoot\src\*.cs" | ForEach-Object { $_.FullName }) + $Extra
$refs = 'System.Management.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll' | ForEach-Object { "/r:$net\$_" }
$more = @("/resource:$PSScriptRoot\src\SetupWindow.xaml,SetupWindow.xaml"); if ($Payload) { $more += "/resource:$Payload,payload.exe" }
[Console]::OutputEncoding = [Text.Encoding]::UTF8
& "$net\csc.exe" /nologo /utf8output /codepage:65001 /optimize /platform:x64 /target:winexe $more "/main:$Main" $refs "/win32manifest:$PSScriptRoot\src\app.manifest" "/resource:$PSScriptRoot\src\SettingsWindow.xaml,SettingsWindow.xaml" "/win32icon:$PSScriptRoot\src\app.ico" "/resource:$PSScriptRoot\src\app.ico,app.ico" "/resource:$PSScriptRoot\src\Glass.ps,Glass.ps" "/out:$Out" $src
exit $LASTEXITCODE
