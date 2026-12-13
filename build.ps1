# 윈도우 빌드 (.NET SDK 없이 내장 csc, C# 5). 결과는 build\ 폴더.
#   powershell -ExecutionPolicy Bypass -File build.ps1            모드 DLL + 테스트 + 도구 빌드, 테스트 실행
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Install   위 + 모드 폴더의 TabeopMacro.dll 교체 (이전 DLL은 .bak)
param([switch]$Install)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$game = Resolve-Path (Join-Path $root "..\..")
$managed = Join-Path $game "A Dance of Fire and Ice_Data\Managed"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $root "build"
New-Item -ItemType Directory -Force $out | Out-Null

$refs = @("mscorlib.dll", "System.dll", "System.Core.dll", "netstandard.dll", "UnityEngine.dll", "UnityEngine.CoreModule.dll",
          "UnityEngine.IMGUIModule.dll", "UnityEngine.InputLegacyModule.dll", "UnityEngine.TextRenderingModule.dll") |
        ForEach-Object { "/r:" + (Join-Path $managed $_) }
$refs += "/r:" + (Join-Path $managed "UnityModManager\UnityModManager.dll")
$src = Get-ChildItem -Recurse (Join-Path $root "src") -Filter *.cs | ForEach-Object { $_.FullName }
$core = Get-ChildItem (Join-Path $root "src\Core") -Filter *.cs | ForEach-Object { $_.FullName }

function Run-Csc($args2) {
    & $csc /nologo /utf8output /optimize+ @args2
    if ($LASTEXITCODE -ne 0) { throw "csc 실패" }
}

Run-Csc (@("/noconfig", "/nostdlib+", "/target:library", "/out:$out\TabeopMacro.dll") + $refs + $src)
Run-Csc (@("/target:exe", "/out:$out\Test.exe", (Join-Path $root "tests\Test.cs")) + $core)
$simSrc = Join-Path $root "tools\Sim.cs"
$setSrc = Join-Path $root "src\Settings.cs"
$unityCore = "/r:" + (Join-Path $managed "UnityEngine.CoreModule.dll")
Run-Csc (@("/target:exe", "/out:$out\Sim.exe", $simSrc, $setSrc, $unityCore) + $core)
Run-Csc (@("/target:exe", "/out:$out\Parse.exe", (Join-Path $root "tools\Parse.cs")))
# 바깥 탐침 (3.0.23 진단): 게임보다 먼저 켜 두는 키보드 훅 시간 재기
Run-Csc (@("/target:exe", "/out:$out\HookProbe.exe", (Join-Path $root "tools\HookProbe.cs")))

# 테스트 (출력 인코딩 때문에 cmd로 파일에 받아서 읽는다)
cmd /c "`"$out\Test.exe`" > `"$out\test.txt`" 2>&1"
# 막 끝난 결과 파일이 가끔 덜 읽혀서 (끝 줄이 ALL OK·FAILS가 아니면) 몇 번 다시 읽는다
for ($try = 0; $try -lt 5; $try++) {
    $lines = @(Get-Content -Encoding UTF8 "$out\test.txt")
    if ($lines.Count -gt 0 -and $lines[-1] -match "ALL OK|FAILS") { break }
    Start-Sleep -Milliseconds 400
}
$lines | Where-Object { $_ -match "FAIL|실패|ALL OK" } | Select-Object -First 30
if (-not ($lines.Count -gt 0 -and $lines[-1] -match "ALL OK")) { throw ("테스트 실패 (build\test.txt, " + $lines.Count + "줄)") }

if ($Install) {
    $dll = Join-Path $root "TabeopMacro.dll"
    if (Test-Path $dll) { Copy-Item $dll "$dll.bak" -Force }
    Copy-Item "$out\TabeopMacro.dll" $dll -Force
    Copy-Item "$out\HookProbe.exe" (Join-Path $root "HookProbe.exe") -Force
    "설치함: $dll"
}
