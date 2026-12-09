# Gera o pacote do GymTrack para Windows (autocontido: não exige .NET instalado).
#   powershell -ExecutionPolicy Bypass -File tools\publish-desktop.ps1
# Saída: artifacts\desktop\GymTrack-Desktop-<versão>-win-x64.zip
# Os pacotes de macOS e Linux são gerados por tools/publish-desktop.sh (Linux, macOS ou WSL),
# porque precisam de permissões de execução que o .zip do Windows não grava.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\GymTrack.Desktop\GymTrack.Desktop.csproj"
$packaging = Join-Path $root "src\GymTrack.Desktop\Packaging"
$out = Join-Path $root "artifacts\desktop"
[xml]$props = Get-Content (Join-Path $root "Directory.Build.props")
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$work = Join-Path $out "work\win-x64"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o (Join-Path $work "GymTrack") --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Falha no dotnet publish" }

# Símbolos de depuração (inclusive os das bibliotecas nativas do SkiaSharp, com ~100 MB) não vão para o usuário.
Get-ChildItem $work -Recurse -Filter *.pdb | Remove-Item -Force
Copy-Item (Join-Path $packaging "LEIA-ME-windows.txt") (Join-Path $work "GymTrack\LEIA-ME.txt")
# Licenças e avisos de terceiros
$licenses = New-Item -ItemType Directory -Force -Path (Join-Path $work "GymTrack\licencas")
Copy-Item (Join-Path $packaging "AVISOS-DE-TERCEIROS.txt") $licenses
Copy-Item (Join-Path $root "docs\licenses\*.txt") $licenses
Copy-Item (Join-Path $root "docs\licenses\*.md") $licenses
$zip = Join-Path $out "GymTrack-Desktop-$version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $work "GymTrack") -DestinationPath $zip
Remove-Item (Join-Path $out "work") -Recurse -Force
Write-Host "Pacote gerado: $zip"
