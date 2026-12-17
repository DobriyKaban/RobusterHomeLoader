#!/usr/bin/env bash
set -euo pipefail

RID="${1:-linux-x64}"
OUT_DIR="${2:-publish/$RID}"
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"

command -v dotnet >/dev/null || { echo "[ERROR] dotnet SDK not found in PATH"; exit 1; }

rm -rf "$OUT_DIR"
mkdir -p "$OUT_DIR"

echo "[*] Publishing Robuster.App ($RID)..."
dotnet publish src/Robuster.App/Robuster.App.csproj -c Release -r "$RID" --no-self-contained -o "$OUT_DIR"

echo "[*] Publishing Robuster.Loader..."
dotnet publish src/Robuster.Loader/Robuster.Loader.csproj -c Release -r "$RID" --no-self-contained -o "$OUT_DIR/loader"

# SharpZstd ships libzstd.so* under runtimes/<rid>/native; the loader's resolver
# looks for zstd.so / libzstd.so.1 in the app directory, so mirror the Windows step.
if [ -f "$OUT_DIR/loader/libzstd.so" ] && [ ! -f "$OUT_DIR/loader/zstd.so" ]; then
    cp "$OUT_DIR/loader/libzstd.so" "$OUT_DIR/loader/zstd.so"
fi

echo "[*] Publishing Sample Store addon..."
if ! dotnet publish src/Robuster.Plugin.SampleStore/Robuster.Plugin.SampleStore.csproj -c Release -o "$OUT_DIR/addons/Store"; then
    echo "[WARNING] Sample Store addon failed to publish, continuing..."
fi

for addon in PageSculptor Calculator NavStudio; do
    echo "[*] Publishing $addon addon..."
    if ! dotnet publish "src/Robuster.Addon.$addon/Robuster.Addon.$addon.csproj" -c Release -o "$OUT_DIR/addons/$addon"; then
        echo "[WARNING] $addon addon failed to publish, continuing..."
    fi
done

mkdir -p "$OUT_DIR/mods" "$OUT_DIR/resourcepacks" "$OUT_DIR/themes"

if [ ! -f "$OUT_DIR/signing_key" ]; then
    cat > "$OUT_DIR/signing_key" <<'KEY'
-----BEGIN PUBLIC KEY-----
MCowBQYDK2VwAyEApQ9mAhMLbmhQqRH7itgNo75S5rCSMsMXvVRmMv1d9NQ=
-----END PUBLIC KEY-----
KEY
fi

chmod +x "$OUT_DIR/Robuster.App" "$OUT_DIR/loader/Robuster.Loader" 2>/dev/null || true

echo
echo "====================================================================="
echo "[SUCCESS] Published to $OUT_DIR"
echo "Run:      $OUT_DIR/Robuster.App"
echo "Debug:    $OUT_DIR/Robuster.App --debug"
echo "====================================================================="
