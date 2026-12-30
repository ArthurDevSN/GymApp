# Gera o APK de Release do GymTrack (Windows / PowerShell).
# Pré-requisitos: .NET 10 SDK, workload "maui-android", Android SDK e JDK. O Visual Studio com a carga de trabalho
# .NET MAUI já instala tudo; para instalar só pela linha de comando, veja o README ("Gerar o APK").
#
# Uso:
#   pwsh tools/build-apk.ps1
#       assina com a chave de depuração deste computador
#   pwsh tools/build-apk.ps1 -AndroidSdk C:\Android\sdk -JavaSdk C:\Android\jdk
#       SDK e JDK fora do lugar padrão (sem os parâmetros, valem ANDROID_HOME e JAVA_HOME, se existirem)
#   pwsh tools/build-apk.ps1 -KeystorePath C:\chaves\gymtrack.keystore
#       assina com a sua chave; a senha é pedida logo no início (ou lida de GYMTRACK_KEY_PASS)
param(
    [string]$Configuration = "Release",
    [string]$AndroidSdk = $env:ANDROID_HOME,
    [string]$JavaSdk = $env:JAVA_HOME,
    [string]$KeystorePath = "",
    [string]$KeyAlias = "gymtrack"
)
$ErrorActionPreference = "Stop"

# Um programa externo que falha não interrompe o PowerShell. Sem esta checagem, um teste ou um build com erro seguiria
# em frente, e o script poderia copiar um APK antigo como se fosse o novo.
function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet $Arguments
    if ($LASTEXITCODE -ne 0) { throw "O comando 'dotnet $($Arguments[0])' falhou (código $LASTEXITCODE)." }
}

if ($KeystorePath) {
    # Caminho completo antes de trocar de pasta: um caminho relativo seria procurado dentro de src/GymTrack.Mobile.
    $KeystorePath = (Resolve-Path -LiteralPath $KeystorePath).Path
}

$root = Split-Path -Parent $PSScriptRoot
$passwordSetHere = $false
Push-Location $root
try {
    if ($KeystorePath -and -not $env:GYMTRACK_KEY_PASS) {
        # A senha é pedida antes dos testes, para o resto rodar sem ninguém olhando. Sem um terminal, o Read-Host não
        # pede nada: o PowerShell encerraria o script sem erro e sem gerar o APK.
        if ([Console]::IsInputRedirected) {
            throw "Sem um terminal para pedir a senha da chave. Defina GYMTRACK_KEY_PASS antes de rodar o script."
        }
        $secure = Read-Host "Senha da chave $KeyAlias" -AsSecureString
        $password = [System.Net.NetworkCredential]::new("", $secure).Password
        if (-not $password) { throw "A senha da chave ficou vazia." }
        $env:GYMTRACK_KEY_PASS = $password
        $passwordSetHere = $true
    }

    Invoke-Dotnet @("test", "tests/GymTrack.UnitTests", "-c", $Configuration)
    Invoke-Dotnet @("test", "tests/GymTrack.IntegrationTests", "-c", $Configuration)

    $publish = @("publish", "src/GymTrack.Mobile/GymTrack.Mobile.csproj", "-f", "net10.0-android", "-c", $Configuration)
    if ($AndroidSdk) { $publish += "-p:AndroidSdkDirectory=$AndroidSdk" }
    if ($JavaSdk) { $publish += "-p:JavaSdkDirectory=$JavaSdk" }
    if ($KeystorePath) {
        # A senha chega ao build por uma variável de ambiente (env:), e não pela linha de comando, que fica no
        # histórico do terminal e na lista de processos.
        $publish += @("-p:AndroidKeyStore=true", "-p:AndroidSigningKeyStore=$KeystorePath",
                      "-p:AndroidSigningKeyAlias=$KeyAlias", "-p:AndroidSigningKeyPass=env:GYMTRACK_KEY_PASS",
                      "-p:AndroidSigningStorePass=env:GYMTRACK_KEY_PASS")
    }

    # Apaga os APKs assinados anteriores, o da saída do build e o da publicação. Uma assinatura que falha (senha
    # errada, por exemplo) deixa na saída um "-Signed.apk" sem assinatura, que o build seguinte daria por pronto e só
    # copiaria. Assim, o arquivo copiado no fim é sempre um APK assinado por este build.
    $build = "src/GymTrack.Mobile/bin/$Configuration/net10.0-android"
    $output = "$build/publish"
    Remove-Item -Path "$build/*-Signed.apk", "$output/*-Signed.apk" -ErrorAction SilentlyContinue
    Invoke-Dotnet $publish

    $apk = Get-ChildItem -Path "$output/*-Signed.apk" | Select-Object -First 1
    if (-not $apk) { throw "O build terminou sem gerar o APK em $output." }
    New-Item -ItemType Directory -Force -Path artifacts | Out-Null
    Copy-Item -LiteralPath $apk.FullName -Destination "artifacts/GymTrack-1.0.0.apk" -Force
    Write-Host "APK gerado em artifacts/GymTrack-1.0.0.apk"
}
finally {
    if ($passwordSetHere) { Remove-Item Env:GYMTRACK_KEY_PASS -ErrorAction SilentlyContinue }
    Pop-Location
}
