# VYRON - v7.09: UM comando que pega os instaladores de Linux e Mac (gerados pelo GitHub, porque o .dmg só sai num Mac)
# e envia para o site junto com o servidor. Depois disso a página /baixar mostra os botões de Mac e Linux.
#
# Precisa do GitHub CLI (uma vez só):
#   winget install --id GitHub.cli
#   gh auth login            (escolha GitHub.com > HTTPS > entrar pelo navegador)
#
# Uso (PowerShell, na pasta do projeto):
#   .\tools\desktop-publish.ps1 -Server root@IP_DO_SERVIDOR
#   .\tools\desktop-publish.ps1 -Server root@IP_DO_SERVIDOR -Branch claude/v7.09
param(
    [Parameter(Mandatory = $true)][string]$Server,
    [string]$Branch = "",
    [int]$Port = 22
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$repo = "hipikis12/vyron"
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "Instale o GitHub CLI: winget install --id GitHub.cli  e depois: gh auth login" }
gh auth status *> $null
if ($LASTEXITCODE -ne 0) { throw "Entre no GitHub CLI primeiro: gh auth login" }
if (-not $Branch) {   # pasta do git: o branch atual; pasta do .zip (sem git): a versão que está no V*-CHANGES.txt
    $b = $null
    if (Get-Command git -ErrorAction SilentlyContinue) { $b = git rev-parse --abbrev-ref HEAD 2>$null }
    if ($LASTEXITCODE -eq 0 -and $b) { $Branch = "$b".Trim() }
    else {
        $c = Get-ChildItem $root -Filter "V*-CHANGES.txt" | Select-Object -First 1
        if ($c -and $c.Name -match '^V(\d+\.\d+)-CHANGES\.txt$') { $Branch = "claude/v" + $Matches[1] }
        else { throw "Não sei qual versão é esta pasta. Rode assim: .\tools\desktop-publish.ps1 -Server $Server -Branch claude/v7.09" }
    }
}

Write-Host "==> Procurando a última compilação que deu certo no branch $Branch" -ForegroundColor Cyan
$runId = gh run list -R $repo --branch $Branch --workflow "build.yml" --status success --limit 1 --json databaseId --jq ".[0].databaseId"
if (-not $runId) { throw "Nenhuma compilação com sucesso no branch $Branch. Veja em github.com/$repo/actions" }
Write-Host "    run $runId"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("vyron-desktop-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $tmp | Out-Null
Write-Host "==> Baixando os instaladores (Linux e Mac, ~430 MB)" -ForegroundColor Cyan
gh run download $runId -R $repo -n vyron-desktop-linux -D (Join-Path $tmp "linux")
if ($LASTEXITCODE -ne 0) { throw "Não consegui baixar vyron-desktop-linux do run $runId." }
gh run download $runId -R $repo -n vyron-desktop-mac -D (Join-Path $tmp "mac")
if ($LASTEXITCODE -ne 0) { throw "Não consegui baixar vyron-desktop-mac do run $runId." }

$dst = Join-Path $root "Releases\desktop"
New-Item -ItemType Directory -Force $dst | Out-Null
$want = @("VYRON-linux-x86_64.AppImage", "VYRON-linux-amd64.deb", "VYRON-mac-universal.dmg")
$n = 0
foreach ($f in Get-ChildItem $tmp -Recurse -File) {
    if ($want -contains $f.Name) {
        $got = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower()
        $shaFile = $f.FullName + ".sha256"
        if (Test-Path $shaFile) {
            $exp = ((Get-Content $shaFile -Raw).Trim() -split '\s+')[0].ToLower()
            if ($exp -ne $got) { throw "SHA-256 não confere em $($f.Name). Rode de novo." }
        }
        Copy-Item $f.FullName (Join-Path $dst $f.Name) -Force
        Write-Host ("    OK {0}  ({1} MB)  sha256 {2}" -f $f.Name, [math]::Round($f.Length / 1MB, 1), $got)
        $n++
    } elseif ($f.Name -eq "version.txt") { Copy-Item $f.FullName (Join-Path $dst "version.txt") -Force }
}
Remove-Item $tmp -Recurse -Force
if ($n -lt 3) { throw "Faltou algum instalador ($n de 3)." }

Write-Host "==> Enviando o servidor (com a página /baixar nova) e os instaladores" -ForegroundColor Cyan
& (Join-Path $root "deploy-server.ps1") -Server $Server -Port $Port -WithReleases
Write-Host ""
Write-Host "Pronto. Abra https://vyronbr.com.br/baixar/ (Ctrl+F5) — os cartões Mac e Linux mostram os botões de baixar." -ForegroundColor Green
