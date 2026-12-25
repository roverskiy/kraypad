# Собирает и запускает проверки логики жестов
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $env:TEMP 'Kraypad.Tests.exe'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
& $csc /nologo /utf8output /codepage:65001 /platform:x64 "/out:$out" "$PSScriptRoot\src\Touchpad.cs" "$PSScriptRoot\src\GestureEngine.cs" "$PSScriptRoot\tests\Tests.cs"
if ($LASTEXITCODE -eq 0) { & $out }
