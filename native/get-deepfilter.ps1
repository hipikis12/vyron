# VYRON v7.92 — baixa o DeepFilterNet 3 (MIT/Apache-2.0, github.com/Rikorose/DeepFilterNet) na versão fixa que o motor
# nativo usa (o mesmo commit da web, tools/deepfilternet/build.sh). Fica em native\vendor\dfn-src (fora do git: ~100 MB
# com os modelos). Rode uma vez antes do build.ps1; o modelo DeepFilterNet3_onnx.tar.gz vai embutido na DLL.
$ErrorActionPreference = "Stop"
$commit = "7b14b895fe7fc42cab72b4a4c1e49c982bd6404b"
$dir = Join-Path $PSScriptRoot "vendor\dfn-src"
if (-not (Test-Path $dir)) { git clone --quiet --filter=blob:none https://github.com/Rikorose/DeepFilterNet.git $dir }
git -C $dir checkout --quiet $commit
if ((git -C $dir rev-parse HEAD) -ne $commit) { throw "commit do DeepFilterNet não confere" }
"ok: DeepFilterNet $($commit.Substring(0,12)) em $dir"
