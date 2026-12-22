# Builds the T4M/ZombiesX d3d9.dll (Release|Win32) and the launcher, and copies them into testgame\.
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

# launcher (.NET Framework 4.8 WPF; needs the .NET SDK)
$launcherOut = Join-Path $root "launcher\ZombiesX.Launcher\bin\Release\net48"
$launcherLog = Join-Path $root "re\out\build_launcher.log"
dotnet build (Join-Path $root "launcher\ZombiesX.Launcher") -c Release -nologo -v q 2>&1 | Out-File -Encoding utf8 $launcherLog
if ($LASTEXITCODE -ne 0) { Select-String -Path $launcherLog -Pattern " error " | Select-Object -First 10 | ForEach-Object Line; "LAUNCHER BUILD FAILED"; exit 1 }

Get-Process CoDWaW, "ZombiesX Launcher" -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
Copy-Item (Join-Path $root "t4m\t4m\Release\d3d9.dll") (Join-Path $root "testgame\d3d9.dll") -Force -ErrorAction Stop
Copy-Item (Join-Path $root "zombiesx") (Join-Path $root "testgame") -Recurse -Force
Copy-Item (Join-Path $launcherOut "ZombiesX Launcher.exe"), (Join-Path $launcherOut "ZombiesX Launcher.exe.config") (Join-Path $root "testgame") -Force
"copied d3d9.dll, zombiesx\ and the launcher to testgame"
