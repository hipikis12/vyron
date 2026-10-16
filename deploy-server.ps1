# VYRON - publica o servidor e envia para o Ubuntu 24.04 pelo SSH (usa o ssh/scp que já vem no Windows 10/11).
#
# Uso:
#   .\deploy-server.ps1 -Server usuario@203.0.113.10
#   .\deploy-server.ps1 -Server usuario@203.0.113.10 -Domain chat.seudominio.com.br   # já liga o HTTPS (Caddy) — só servidor único;
#                                                                                       #   com as 3 VPS (túnel) o -Domain é ignorado (v6.13)
#   .\deploy-server.ps1 -Server usuario@203.0.113.10 -WithReleases                     # também envia a pasta Releases (atualizações do app)
#   .\deploy-server.ps1 -Server usuario@203.0.113.10 -Port 2222                        # SSH em outra porta
#
# O usuário precisa ter sudo no servidor (o script pede a senha do sudo uma vez).

param(
    [Parameter(Mandatory = $true)][string]$Server,
    [int]$Port = 22,
    [string]$Domain = "",
    [switch]$WithReleases
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "VYRON.Server\VYRON.Server.csproj"
$out = Join-Path $root "publish\server"
$pkg = Join-Path $root "publish\vyron-server.tgz"
$setupSrc = Join-Path $root "deploy\server-setup.sh"
$setupLf = Join-Path $root "publish\server-setup.sh"

# v5.6: mantém a conexão SSH viva durante passos longos (sem isso a operadora derruba: "Connection reset")
$keep = @("-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=8")
foreach ($tool in @("ssh", "scp", "tar", "dotnet")) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Não achei '$tool'. (ssh/scp: Configurações > Aplicativos > Recursos opcionais > Cliente OpenSSH)" }
}

Write-Host "==> Publicando o servidor para Linux (linux-x64, já com o .NET embutido)"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish $proj -c Release -r linux-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { throw "A publicação falhou." }
# nada de banco, uploads ou chave locais indo junto
foreach ($d in @("Data", "Uploads", "Releases")) { $p = Join-Path $out $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }

Write-Host "==> Compactando"
if (Test-Path $pkg) { Remove-Item $pkg -Force }
tar -czf $pkg -C $out .
if ($LASTEXITCODE -ne 0) { throw "Falha ao compactar." }

# o script do Linux precisa de fim de linha LF (o Windows/Git às vezes troca para CRLF)
$text = (Get-Content $setupSrc -Raw) -replace "`r`n", "`n"
[System.IO.File]::WriteAllText($setupLf, $text, (New-Object System.Text.UTF8Encoding($false)))
# v5.6: teste de carga do servidor de mídia (fica em /opt/vyron/loadtest-livekit.sh)
$loadSrc = Join-Path $root "deploy\loadtest-livekit.sh"
$loadLf = Join-Path $root "publish\loadtest-livekit.sh"
$text = (Get-Content $loadSrc -Raw) -replace "`r`n", "`n"
[System.IO.File]::WriteAllText($loadLf, $text, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "==> Enviando para $Server"
scp $keep -P $Port $pkg $setupLf $loadLf "${Server}:/tmp/"
if ($LASTEXITCODE -ne 0) { throw "Falha no envio (scp). Confira usuário, IP, porta e senha/chave SSH." }

if ($WithReleases) {
    $rel = Join-Path $root "Releases"
    if (-not (Test-Path $rel)) { throw "Pasta Releases não encontrada. Rode antes o publish-release.ps1." }
    Write-Host "==> Enviando as atualizações do app (Releases)"
    ssh $keep -p $Port $Server "rm -rf /tmp/vyron-releases"
    scp $keep -P $Port -r $rel "${Server}:/tmp/vyron-releases"   # a pasta vira /tmp/vyron-releases
    if ($LASTEXITCODE -ne 0) { throw "Falha ao enviar Releases." }
}

Write-Host "==> Instalando/atualizando no servidor (vai pedir a senha do sudo)"
ssh $keep -t -p $Port $Server "sudo bash /tmp/server-setup.sh /tmp/vyron-server.tgz $Domain && sudo install -m 755 /tmp/loadtest-livekit.sh /opt/vyron/loadtest-livekit.sh && rm -f /tmp/vyron-server.tgz /tmp/server-setup.sh /tmp/loadtest-livekit.sh"
if ($LASTEXITCODE -ne 0) { throw "A instalação no servidor falhou (veja as mensagens acima)." }

Write-Host ""
Write-Host "Pronto. Logs ao vivo: ssh -p $Port $Server `"sudo journalctl -u vyron -f`""
