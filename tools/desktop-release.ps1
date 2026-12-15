# VYRON - v7.09: coloca o app para Linux e macOS (baixado do GitHub) na pasta Releases\desktop, que o
# deploy-server.ps1 -WithReleases envia para o servidor. A página /baixar mostra os botões sozinha.
#
# Uso (PowerShell, na pasta do projeto):
#   1. GitHub > Actions > "Compilar VYRON" (do branch novo) > Artifacts: baixe
#        vyron-desktop-linux.zip  e  vyron-desktop-mac.zip   (normalmente vão para Downloads)
#   2. .\tools\desktop-release.ps1
#      (ou diga onde estão: .\tools\desktop-release.ps1 -Zips "D:\x\vyron-desktop-linux.zip","D:\x\vyron-desktop-mac.zip")
#   3. .\deploy-server.ps1 -Server root@IP_DO_SERVIDOR -WithReleases
param([string[]]$Zips)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$dst = Join-Path $root "Releases\desktop"
if (-not $Zips) {
    $dl = Join-Path $env:USERPROFILE "Downloads"
    $Zips = @("vyron-desktop-linux.zip", "vyron-desktop-mac.zip") | ForEach-Object { Join-Path $dl $_ } | Where-Object { Test-Path $_ }
}
if (-not $Zips) { throw "Não achei vyron-desktop-linux.zip nem vyron-desktop-mac.zip em Downloads. Baixe dos Artifacts do GitHub (veja o começo deste arquivo)." }
New-Item -ItemType Directory -Force $dst | Out-Null
$want = @("VYRON-linux-x86_64.AppImage", "VYRON-linux-amd64.deb", "VYRON-mac-universal.dmg")
foreach ($z in $Zips) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("vyron-desk-" + [Guid]::NewGuid().ToString("N"))
    Expand-Archive -Path $z -DestinationPath $tmp -Force
    foreach ($f in Get-ChildItem $tmp -File) {
        if ($want -contains $f.Name) {
            # confere com o SHA-256 que o GitHub calculou na compilação
            $shaFile = Join-Path $tmp ($f.Name + ".sha256")
            $got = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower()
            if (Test-Path $shaFile) {
                $exp = ((Get-Content $shaFile -Raw).Trim() -split '\s+')[0].ToLower()
                if ($exp -ne $got) { throw "SHA-256 não confere em $($f.Name): o arquivo foi alterado. Baixe de novo do GitHub." }
            }
            Copy-Item $f.FullName (Join-Path $dst $f.Name) -Force
            Write-Host "  ✔ $($f.Name)  ($([math]::Round($f.Length/1MB,1)) MB)  sha256 $got"
        } elseif ($f.Name -eq "version.txt") { Copy-Item $f.FullName (Join-Path $dst "version.txt") -Force }
    }
    Remove-Item $tmp -Recurse -Force
}
Write-Host ""
Write-Host "Pronto: Releases\desktop. Agora:  .\deploy-server.ps1 -Server root@IP_DO_SERVIDOR -WithReleases" -ForegroundColor Green
