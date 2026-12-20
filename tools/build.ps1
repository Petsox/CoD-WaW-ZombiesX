# Builds the T4M/ZombiesX d3d9.dll (Release|Win32) and copies it into testgame\.
$root = Split-Path -Parent $PSScriptRoot
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = if (Test-Path $vswhere) { & $vswhere -products * -latest -requires Microsoft.Component.MSBuild -property installationPath }
if (-not $vs) { $vs = "F:\Program Files\Microsoft Visual Studio\2022\BuildTools" }
$msbuild = Join-Path $vs "MSBuild\Current\Bin\MSBuild.exe"
$log = Join-Path $root "re\out\build.log"

& $msbuild (Join-Path $root "t4m\t4m\t4m.sln") /p:Configuration=Release /p:Platform=Win32 /m /nologo /v:minimal 2>&1 | Out-File -Encoding utf8 $log
$ok = $LASTEXITCODE -eq 0
Select-String -Path $log -Pattern "error [A-Z]+\d+|-> " | Select-Object -First 30 | ForEach-Object Line
if (-not $ok) { "BUILD FAILED"; exit 1 }

Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
Copy-Item (Join-Path $root "t4m\t4m\Release\d3d9.dll") (Join-Path $root "testgame\d3d9.dll") -Force -ErrorAction Stop
Copy-Item (Join-Path $root "zombiesx") (Join-Path $root "testgame") -Recurse -Force
"copied d3d9.dll and zombiesx\ to testgame"
