# Gera o APK de Release do GymTrack (Windows / PowerShell).
# Pré-requisitos: .NET 10 SDK + workload "maui-android" + Android SDK (Visual Studio com o workload .NET MAUI já instala tudo).
param(
    [string]$Configuration = "Release",
    [string]$KeystorePath = "",     # opcional: caminho do seu .keystore para assinatura própria
    [string]$KeyAlias = "",
    [string]$KeyPass = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet test tests/GymTrack.UnitTests -c $Configuration
dotnet test tests/GymTrack.IntegrationTests -c $Configuration

$args = @("publish", "src/GymTrack.Mobile/GymTrack.Mobile.csproj", "-f", "net10.0-android", "-c", $Configuration)
if ($KeystorePath -ne "") {
    $args += @("-p:AndroidKeyStore=true", "-p:AndroidSigningKeyStore=$KeystorePath", "-p:AndroidSigningKeyAlias=$KeyAlias",
               "-p:AndroidSigningKeyPass=$KeyPass", "-p:AndroidSigningStorePass=$KeyPass")
}
dotnet @args

New-Item -ItemType Directory -Force -Path artifacts | Out-Null
$apk = Get-ChildItem "src/GymTrack.Mobile/bin/$Configuration/net10.0-android/publish/*-Signed.apk" | Select-Object -First 1
Copy-Item $apk.FullName "artifacts/GymTrack-1.0.0.apk" -Force
Write-Host "APK gerado em artifacts/GymTrack-1.0.0.apk"
