# VYRON — compila o motor nativo de voz (Rust) e coloca a DLL em native\bin\ (o VYRON.csproj copia de lá).
# A compilação usa uma pasta curta (padrão D:\vyt): os cabeçalhos do WebRTC baixados pela LiveKit têm caminhos tão longos
# que, dentro da pasta do projeto, passam do limite de 260 caracteres do Windows e o compilador de C++ não os encontra.
param([string]$TargetDir = "D:\vyt", [switch]$Debug)

$ErrorActionPreference = "Stop"
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$env:CARGO_TARGET_DIR = $TargetDir
$profile = if ($Debug) { "debug" } else { "release" }
Push-Location "$PSScriptRoot\vyron-core"
try {
    # pelo cmd: o cargo escreve o progresso no stderr, e o PowerShell 5.1 com "Stop" trataria isso como erro
    if ($Debug) { cmd /c "cargo build 2>&1" } else { cmd /c "cargo build --release 2>&1" }
    if ($LASTEXITCODE -ne 0) { throw "cargo build falhou ($LASTEXITCODE)" }
} finally { Pop-Location }
New-Item -ItemType Directory -Force "$PSScriptRoot\bin" | Out-Null
Copy-Item "$TargetDir\$profile\vyron_core.dll" "$PSScriptRoot\bin\vyron_core.dll" -Force
Copy-Item "$TargetDir\$profile\voice-lab.exe" "$PSScriptRoot\bin\voice-lab.exe" -Force -ErrorAction SilentlyContinue
"ok: $PSScriptRoot\bin\vyron_core.dll ({0:N1} MB)" -f ((Get-Item "$PSScriptRoot\bin\vyron_core.dll").Length / 1MB)
