# Собирает Kraypad-Setup.exe (установщик с программой внутри) и Kraypad.zip с инструкцией для друзей. Запущенному Kraypad не мешает.
param([string]$Out = "$PSScriptRoot\Kraypad-Setup.exe")
$app = Join-Path $env:TEMP 'Kraypad.payload.exe'
& "$PSScriptRoot\build.ps1" -Out $app
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& "$PSScriptRoot\build.ps1" -Out $Out -Extra "$PSScriptRoot\setup\Setup.cs" -Main Kraypad.Setup -Payload $app
$code = $LASTEXITCODE
Remove-Item $app
if ($code -eq 0) { Compress-Archive -Force -DestinationPath "$PSScriptRoot\Kraypad.zip" -LiteralPath $Out, "$PSScriptRoot\setup\ПРОЧТИ МЕНЯ.txt" }
exit $code