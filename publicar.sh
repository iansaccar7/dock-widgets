#!/bin/sh
# Publica uma versão do Dock nas Releases do GitHub: ./publicar.sh 1.2.0
# Antes: subir <Version> no Dock.csproj, commitar e dar push. Compila o commit (não o que está sem commit).
# Precisa do gh logado (gh auth login) e da chave que assina as versões, fora do git:
#   ~/.config/versoes-ilha-dock/assinatura.pem   (sem ela, nenhum Dock instalado aceita versão nova: guarde uma cópia)
# Teste sem GitHub: LOCAL=<pasta> LOCAL_URL=http://127.0.0.1:8799/ ./publicar.sh 1.2.0 monta os arquivos na pasta,
# compilando o que está no disco.
set -e
cd "$(dirname "$0")"
V="$1"; REPO=iansaccar7/dock-widgets; ZIP=Dock-win-x64.zip
CHAVE="${CHAVE:-$HOME/.config/versoes-ilha-dock/assinatura.pem}"
[ -n "$V" ] || { echo "uso: ./publicar.sh <versão>"; exit 1; }
grep -q "<Version>$V</Version>" Dock.csproj || { echo "O Dock.csproj não está na versão $V."; exit 1; }
[ -f "$CHAVE" ] || { echo "Falta a chave de assinatura em $CHAVE."; exit 1; }
T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
if [ -n "$LOCAL" ]; then
    SRC=.
else
    [ -z "$(git status --porcelain)" ] || { echo "Há mudanças sem commit."; exit 1; }
    git fetch -q origin
    [ "$(git rev-parse HEAD)" = "$(git rev-parse '@{u}')" ] || { echo "O commit atual não está no GitHub (falta o push)."; exit 1; }
    gh release view "dock-v$V" --repo $REPO >/dev/null 2>&1 && { echo "A versão $V já foi publicada."; exit 1; }
    mkdir "$T/src"; git archive HEAD | tar -x -C "$T/src"; SRC="$T/src"
fi
dotnet publish "$SRC/Dock.csproj" -c Release -r win-x64 --self-contained false -p:EnableWindowsTargeting=true -p:DebugType=none -o "$T/pub" >/dev/null
[ -f "$T/pub/Dock.exe" ] || { echo "O publish não gerou o Dock.exe."; exit 1; }
(cd "$T/pub" && zip -qr -X "$T/$ZIP" .)
SHA=$(shasum -a 256 "$T/$ZIP" | cut -d' ' -f1); TAM=$(stat -f%z "$T/$ZIP")
URL="https://github.com/$REPO/releases/download/dock-v$V/$ZIP"; [ -n "$LOCAL" ] && URL="${LOCAL_URL}$ZIP"
printf '{"app":"dock","versao":"%s","url":"%s","sha256":"%s","tamanho":%s}' "$V" "$URL" "$SHA" "$TAM" > "$T/corpo.json"
# dock.versao: 1ª linha, a assinatura do resto (ECDSA P-256, DER em base64); depois, o JSON.
{ openssl dgst -sha256 -sign "$CHAVE" "$T/corpo.json" | base64 | tr -d '\n'; printf '\n'; cat "$T/corpo.json"; } > "$T/dock.versao"
if [ -n "$LOCAL" ]; then mkdir -p "$LOCAL"; cp "$T/$ZIP" "$T/dock.versao" "$LOCAL/"; echo "Dock $V montado em $LOCAL."; exit 0; fi
gh release create "dock-v$V" "$T/$ZIP" --repo $REPO --title "Dock $V" --notes "${NOTAS:-Versão $V do Dock.}" --target "$(git rev-parse HEAD)"
# Só troca o canal depois de conferir que o zip publicado é o mesmo que foi assinado.
curl -fsSL "$URL" -o "$T/conferir.zip"
[ "$(shasum -a 256 "$T/conferir.zip" | cut -d' ' -f1)" = "$SHA" ] || { echo "O zip publicado não confere; o canal não mudou."; exit 1; }
gh release view canal --repo $REPO >/dev/null 2>&1 || gh release create canal --repo $REPO --prerelease --title "Canal de atualização" \
    --notes "Arquivos que o Dock e a Ilha leem para saber qual é a versão mais nova. Para instalar, use as outras versões."
gh release upload canal "$T/dock.versao" --repo $REPO --clobber
echo "Dock $V publicado."
