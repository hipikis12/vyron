#!/usr/bin/env bash
# VYRON v7.37 — instala a supressão de ruído "forte" (DeepFilterNet 3) no servidor VYRON.
#
# Compila o DeepFilterNet (MIT/Apache-2.0, github.com/Rikorose/DeepFilterNet) para WebAssembly numa versão fixa
# (commit conferido pelo git) e copia para <Vendor>/deepfilter/: df.js, df_bg.wasm, model.tar.gz e VERSION.
# Depois disso a web e o app do Windows mostram a opção "Supressão de ruído forte" (sem ela, vale o RNNoise).
#
# Uso (na VPS do app, uma vez; leva ~10–20 min na primeira):
#   sudo bash build.sh /opt/vyron/Vendor
# Precisa de internet (GitHub e crates.io) e ~2 GB livres. Instala o Rust só para o usuário que rodar (rustup).
set -euo pipefail
DEST="${1:-/opt/vyron/Vendor}"
COMMIT="7b14b895fe7fc42cab72b4a4c1e49c982bd6404b"   # DeepFilterNet (6/nov/2026)
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

echo "==> Rust"
if ! command -v cargo >/dev/null 2>&1; then
  curl --proto '=https' --tlsv1.2 -sSf https://sh.rustup.rs | sh -s -- -y --profile minimal
  # shellcheck disable=SC1091
  . "$HOME/.cargo/env"
fi
rustup target add wasm32-unknown-unknown
command -v wasm-pack >/dev/null 2>&1 || cargo install wasm-pack --locked

echo "==> DeepFilterNet ($COMMIT)"
git clone --quiet --filter=blob:none https://github.com/Rikorose/DeepFilterNet.git "$WORK/dfn"
git -C "$WORK/dfn" checkout --quiet "$COMMIT"
[ "$(git -C "$WORK/dfn" rev-parse HEAD)" = "$COMMIT" ] || { echo "commit não confere"; exit 1; }

echo "==> Compilando para WebAssembly (o mesmo do scripts/build_wasm_package.sh deles)"
( cd "$WORK/dfn/libDF" && wasm-pack build --release --target no-modules --features wasm )

echo "==> Copiando para $DEST/deepfilter"
mkdir -p "$DEST/deepfilter"
cp "$WORK/dfn/libDF/pkg/df.js" "$WORK/dfn/libDF/pkg/df_bg.wasm" "$DEST/deepfilter/"
cp "$WORK/dfn/models/DeepFilterNet3_onnx.tar.gz" "$DEST/deepfilter/model.tar.gz"
cp "$WORK/dfn/LICENSE-MIT" "$DEST/deepfilter/LICENSE-MIT" 2>/dev/null || true
cp "$WORK/dfn/LICENSE-APACHE" "$DEST/deepfilter/LICENSE-APACHE" 2>/dev/null || true
echo "deepfilternet@${COMMIT:0:12}" > "$DEST/deepfilter/VERSION"
if id vyron >/dev/null 2>&1; then chown -R vyron:vyron "$DEST/deepfilter" 2>/dev/null || true; fi
( cd "$DEST/deepfilter" && sha256sum df.js df_bg.wasm model.tar.gz )
echo "Pronto. Não precisa reiniciar o VYRON: a opção aparece na próxima vez que alguém abrir as configurações de voz."
