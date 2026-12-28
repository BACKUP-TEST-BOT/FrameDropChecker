# 시험, 프로그램 빌드, 설치 파일 만들기를 한 번에 한다. 결과는 dist 폴더에 생긴다.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$innoVersion = '6.7.1'
$innoHash = '00a5a07e8a4bd3a30364cb579d744677b37adfc22e365099cb01b8bd1e651828'
$tools = Join-Path $PSScriptRoot 'obj\inno'
$dist = Join-Path $PSScriptRoot 'dist'

if (-not (Test-Path "$tools\tools\ISCC.exe")) {
    New-Item -ItemType Directory -Force $tools | Out-Null
    $zip = Join-Path $tools 'inno.zip'
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$innoVersion/tools.innosetup.$innoVersion.nupkg" -OutFile $zip -UseBasicParsing
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $innoHash) { throw '설치 파일 제작 도구의 검사값이 다릅니다.' }
    Expand-Archive $zip $tools -Force
}
dotnet test tests/FrameDropChecker.Tests.csproj -c Release -nologo -v q
if ($LASTEXITCODE) { throw '시험에 실패했습니다.' }
dotnet build src/FrameDropChecker.csproj -c Release -nologo -v q
if ($LASTEXITCODE) { throw '빌드에 실패했습니다.' }
# 백신이 방금 만든 파일을 검사하느라 잠깐 잡고 있으면 실패하므로 몇 번 다시 한다.
foreach ($try in 1..5) {
    & "$tools\tools\ISCC.exe" /Qp "/DSourceExe=$PSScriptRoot\src\bin\Release\net48\FrameDropChecker.exe" "/DOutputDir=$dist" installer\setup.iss
    if (-not $LASTEXITCODE) { break }
    Start-Sleep 2
}
if ($LASTEXITCODE) { throw '설치 파일을 만들지 못했습니다.' }
Get-FileHash "$dist\FrameDropChecker-Setup.exe" -Algorithm SHA256 | Select-Object Hash, Path
