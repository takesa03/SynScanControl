# 発行用フォルダを作る（Release をビルドし、各社 SDK の DLL を除いてコピーする）。
#   使い方: powershell -ExecutionPolicy Bypass -File tools\publish.ps1 [-Out <フォルダ>] [-NoBuild]
# 開発中の Release 出力には、ビルド後イベントが lib\x64 の SDK の DLL を置く（試験用）。
# 発行では、SDK の再配布を避けるため、下の一覧を除く。使う側は SDK を自分で入れる（SharpCap 同梱の qhyccd.dll など）。
param(
    [string]$Out = "",
    [switch]$NoBuild
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if ($Out -eq "") { $Out = Join-Path $repo "publish" }

if (-not $NoBuild) {
    $msbuild = "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"
    & $msbuild (Join-Path $repo "SynScanControl.sln") /p:Configuration=Release /p:Platform=x64 /m /v:m /nologo
    if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました" }
}

$src = Join-Path $repo "SynScanControl\bin\Release"
$exclude = @(
    "SVBCameraSDK.dll", "qhyccd.dll", "PlayerOneCamera.dll",
    "ftd2xx.dll", "msvcp120.dll", "msvcr120.dll", "tbb.dll", "winusb.dll",
    "opencv*.dll",   # 以前のビルドの残り（今は使っていない）
    "*.pdb", "*.exp", "*.lib", "*.xml"
)

if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Path $Out | Out-Null
Get-ChildItem $src -File | Where-Object {
    $name = $_.Name
    -not ($exclude | Where-Object { $name -like $_ })
} | Copy-Item -Destination $Out

Write-Host "発行先: $Out"
Get-ChildItem $Out | ForEach-Object { "  " + $_.Name }
