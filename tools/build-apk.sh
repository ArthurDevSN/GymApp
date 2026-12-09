#!/usr/bin/env bash
# Gera o APK de Release do GymTrack (Linux/macOS).
# Uso: tools/build-apk.sh [ANDROID_SDK_DIR] [JAVA_HOME]
set -euo pipefail
cd "$(dirname "$0")/.."
SDK="${1:-${ANDROID_HOME:-}}"
JDK="${2:-${JAVA_HOME:-}}"
EXTRA=()
[[ -n "$SDK" ]] && EXTRA+=("-p:AndroidSdkDirectory=$SDK")
[[ -n "$JDK" ]] && EXTRA+=("-p:JavaSdkDirectory=$JDK")

dotnet test tests/GymTrack.UnitTests -c Release
dotnet test tests/GymTrack.IntegrationTests -c Release
dotnet publish src/GymTrack.Mobile/GymTrack.Mobile.csproj -f net10.0-android -c Release "${EXTRA[@]}"

mkdir -p artifacts
cp src/GymTrack.Mobile/bin/Release/net10.0-android/publish/*-Signed.apk artifacts/GymTrack-1.0.0.apk
echo "APK gerado em artifacts/GymTrack-1.0.0.apk"
