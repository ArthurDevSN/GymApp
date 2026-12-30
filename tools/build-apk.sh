#!/usr/bin/env bash
# Gera o APK de Release do GymTrack (Linux/macOS).
# Uso: tools/build-apk.sh [ANDROID_SDK_DIR] [JAVA_HOME]
#   Sem os argumentos, valem ANDROID_HOME e JAVA_HOME, se existirem. O APK sai assinado com a chave de depuração deste
#   computador.
#   Com a sua chave: GYMTRACK_KEYSTORE=~/chaves/gymtrack.keystore tools/build-apk.sh
#   O alias vem de GYMTRACK_KEY_ALIAS ("gymtrack" se faltar). A senha é pedida logo no início, ou lida de
#   GYMTRACK_KEY_PASS.
set -euo pipefail

KEYSTORE="${GYMTRACK_KEYSTORE:-}"
ALIAS="${GYMTRACK_KEY_ALIAS:-gymtrack}"
if [[ -n "$KEYSTORE" ]]; then
  [[ -f "$KEYSTORE" ]] || { echo "Chave não encontrada: $KEYSTORE" >&2; exit 1; }
  # Caminho completo antes de trocar de pasta: um caminho relativo seria procurado dentro de src/GymTrack.Mobile.
  KEYSTORE="$(cd "$(dirname "$KEYSTORE")" && pwd)/$(basename "$KEYSTORE")"
fi

cd "$(dirname "$0")/.."
SDK="${1:-${ANDROID_HOME:-}}"
JDK="${2:-${JAVA_HOME:-}}"
EXTRA=()
[[ -n "$SDK" ]] && EXTRA+=("-p:AndroidSdkDirectory=$SDK")
[[ -n "$JDK" ]] && EXTRA+=("-p:JavaSdkDirectory=$JDK")
if [[ -n "$KEYSTORE" ]]; then
  if [[ -z "${GYMTRACK_KEY_PASS:-}" ]]; then
    # A senha é pedida antes dos testes, para o resto rodar sem ninguém olhando.
    read -rsp "Senha da chave $ALIAS: " GYMTRACK_KEY_PASS || true
    echo
    if [[ -z "${GYMTRACK_KEY_PASS:-}" ]]; then
      echo "Sem a senha da chave. Rode num terminal ou defina GYMTRACK_KEY_PASS." >&2
      exit 1
    fi
  fi
  # A senha chega ao build por uma variável de ambiente (env:), e não pela linha de comando, que fica no histórico
  # do terminal e na lista de processos.
  export GYMTRACK_KEY_PASS
  EXTRA+=("-p:AndroidKeyStore=true" "-p:AndroidSigningKeyStore=$KEYSTORE" "-p:AndroidSigningKeyAlias=$ALIAS"
          "-p:AndroidSigningKeyPass=env:GYMTRACK_KEY_PASS" "-p:AndroidSigningStorePass=env:GYMTRACK_KEY_PASS")
fi

dotnet test tests/GymTrack.UnitTests -c Release
dotnet test tests/GymTrack.IntegrationTests -c Release

# Apaga os APKs assinados anteriores, o da saída do build e o da publicação. Uma assinatura que falha (senha errada,
# por exemplo) deixa na saída um "-Signed.apk" sem assinatura, que o build seguinte daria por pronto e só copiaria.
# Assim, o arquivo copiado no fim é sempre um APK assinado por este build.
BIN=src/GymTrack.Mobile/bin/Release/net10.0-android
OUT=$BIN/publish
rm -f "$BIN"/*-Signed.apk "$OUT"/*-Signed.apk
# "${EXTRA[@]+...}": no bash 3.2 do macOS, uma lista vazia com "set -u" daria erro.
dotnet publish src/GymTrack.Mobile/GymTrack.Mobile.csproj -f net10.0-android -c Release ${EXTRA[@]+"${EXTRA[@]}"}

mkdir -p artifacts
cp "$OUT"/*-Signed.apk artifacts/GymTrack-1.0.0.apk
echo "APK gerado em artifacts/GymTrack-1.0.0.apk"
