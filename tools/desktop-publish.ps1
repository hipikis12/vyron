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
#   .\tools\desktop-publish.ps1 -Server root@IP_DO_SERVIDOR -SkipDownload   (já baixou: só envia)
param(
    [Parameter(Mandatory = $true)][string]$Server,
    [string]$Branch = "",
    [int]$Port = 22,
    [switch]$SkipDownload,   # os arquivos já estão em Releases\desktop (baixou antes): só envia
    [switch]$SkipServer      # só os instaladores (o servidor já está na versão nova)
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$repo = "hipikis12/vyron"
if (-not $SkipDownload -and -not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "Instale o GitHub CLI: winget install --id GitHub.cli  e depois: gh auth login" }
if (-not $SkipDownload) {
    Write-Host "==> Conferindo o login no GitHub" -ForegroundColor Cyan
    gh auth status *> $null
    if ($LASTEXITCODE -ne 0) { throw "Entre no GitHub CLI primeiro: gh auth login" }
}
if (-not $Branch) {   # pasta do git: o branch atual; pasta do .zip (sem git): a versão que está no V*-CHANGES.txt
    $b = $null
    $ok = $false
    if ((Get-Command git -ErrorAction SilentlyContinue) -and (Test-Path (Join-Path $root ".git"))) { try { $b = git rev-parse --abbrev-ref HEAD; $ok = $LASTEXITCODE -eq 0 } catch { } }
    if ($ok -and $b) { $Branch = "$b".Trim() }
    else {
        $c = Get-ChildItem $root -Filter "V*-CHANGES.txt" | Select-Object -First 1
        if ($c -and $c.Name -match '^V(\d+\.\d+)-CHANGES\.txt$') { $Branch = "claude/v" + $Matches[1] }
        else { throw "Não sei qual versão é esta pasta. Rode assim: .\tools\desktop-publish.ps1 -Server $Server -Branch claude/v7.09" }
    }
}

if (-not $SkipDownload) {
Write-Host "==> Procurando a última compilação que deu certo no branch $Branch" -ForegroundColor Cyan
$runId = gh run list -R $repo --branch $Branch --workflow "build.yml" --status success --limit 1 --json databaseId --jq ".[0].databaseId"
if (-not $runId) { throw "Nenhuma compilação com sucesso no branch $Branch. Veja em github.com/$repo/actions" }
Write-Host "    run $runId"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("vyron-desktop-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $tmp | Out-Null
# o gh não mostra progresso: baixa em segundo plano e mostra quantos MB já chegaram (a cada 5 s)
function Get-Artifact($name, $dir) {
    Write-Host "==> Baixando $name (~215 MB) — o tamanho aparece abaixo enquanto baixa" -ForegroundColor Cyan
    $job = Start-Job -ScriptBlock { param($r, $id, $n, $d) gh run download $id -R $r -n $n -D $d 2>&1; "EXIT:$LASTEXITCODE" } -ArgumentList $repo, $runId, $name, $dir
    while ($job.State -eq "Running") {
        Start-Sleep 5
        $mb = 0; if (Test-Path $dir) { $mb = [math]::Round(((Get-ChildItem $dir -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum) / 1MB, 0) }
        $tmpMb = [math]::Round(((Get-ChildItem ([IO.Path]::GetTempPath()) -Filter "*.zip" -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-1) } | Measure-Object Length -Sum).Sum) / 1MB, 0)
        Write-Host ("    ... {0} MB" -f [math]::Max($mb, $tmpMb))
    }
    $out = Receive-Job $job; Remove-Job $job
    if (-not ($out -match "EXIT:0")) { throw "Não consegui baixar $name do run ${runId}: $($out -join ' ')" }
}
Get-Artifact "vyron-desktop-linux" (Join-Path $tmp "linux")
Get-Artifact "vyron-desktop-mac" (Join-Path $tmp "mac")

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
} else { $dst = Join-Path $root "Releases\desktop"; if (-not (Test-Path $dst)) { throw "Releases\desktop não existe: rode sem -SkipDownload." } }

# só os 3 instaladores vão direto para a pasta do site (não manda de novo a pasta Releases inteira do Windows)
Write-Host "==> Enviando os instaladores para o servidor (~430 MB — o scp mostra a porcentagem)" -ForegroundColor Cyan
ssh -p $Port $Server "mkdir -p /tmp/vyron-desktop"
if ($LASTEXITCODE -ne 0) { throw "Não consegui entrar no servidor por SSH ($Server)." }
foreach ($f in Get-ChildItem $dst -File) {
    scp -P $Port $f.FullName "${Server}:/tmp/vyron-desktop/"
    if ($LASTEXITCODE -ne 0) { throw "Falha ao enviar $($f.Name)." }
}
ssh -p $Port $Server "sudo mkdir -p /opt/vyron/Releases/desktop && sudo cp /tmp/vyron-desktop/* /opt/vyron/Releases/desktop/ && sudo chown -R vyron:vyron /opt/vyron/Releases/desktop && rm -rf /tmp/vyron-desktop"
if ($LASTEXITCODE -ne 0) { throw "Falha ao colocar os instaladores na pasta do site." }

if (-not $SkipServer) {
    Write-Host "==> Atualizando o servidor (página /baixar nova)" -ForegroundColor Cyan
    & (Join-Path $root "deploy-server.ps1") -Server $Server -Port $Port
}
Write-Host ""
Write-Host "Pronto. Abra https://vyronbr.com.br/baixar/ (Ctrl+F5) — os cartões Mac e Linux mostram os botões de baixar." -ForegroundColor Green
