# VYRON - v6.93: gera o pacote MSIX para a Microsoft Store a partir da pasta publicada (publish\app).
#
# Uso (PowerShell, na pasta do projeto, no Windows; precisa do Windows SDK — vem com o Visual Studio):
#   .\make-msix.ps1 -Version 6.93.0                 # .msix SEM assinatura → é este que vai para a Store (a Store assina)
#   .\make-msix.ps1 -Version 6.93.0 -TestSign       # assina com um certificado de TESTE para instalar no seu PC
#
# Normalmente você não chama direto: .\publish-release.ps1 -Version 6.93.0 -Msix   (usa a MESMA compilação do Setup.exe,
# o que importa para o Estúdio: o .zip dele no servidor é o desta compilação).
#
# A identidade (nome do pacote e editor) vem de msix\store.json — copie do Partner Center antes de mandar para a Store.

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$PublishDir = "",
    [string]$OutDir = "",
    [switch]$TestSign
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($PublishDir -eq "") { $PublishDir = Join-Path $root "publish\app" }
if ($OutDir -eq "") { $OutDir = Join-Path $root "publish\store" }
$msixSrc = Join-Path $root "msix"

# -- versão: a Store quer 4 números com o último 0 (ex.: 6.93.0 → 6.93.0.0) --
$parts = @(($Version -split "[^0-9]+") | Where-Object { $_ -ne "" } | Select-Object -First 3)
while ($parts.Count -lt 3) { $parts += "0" }
foreach ($p in $parts) { if ([int]$p -gt 65535) { throw "Versão inválida para MSIX: $Version (cada número vai até 65535)." } }
$msixVersion = ($parts -join ".") + ".0"

# -- ferramentas do Windows SDK (makeappx e signtool) --
function Find-SdkTool($name) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $kits) {
        $found = Get-ChildItem $kits -Directory | Where-Object { $_.Name -match "^10\." } | Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName "x64\$name" } | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($found) { return $found }
    }
    throw "Não achei o $name. Instale o Windows SDK (Visual Studio Installer › componentes individuais › Windows 11 SDK, ou: winget install Microsoft.WindowsSDK.10.0.26100)."
}
$makeappx = Find-SdkTool "makeappx.exe"

# -- conferências --
if (-not (Test-Path (Join-Path $PublishDir "VYRON.exe"))) { throw "Não achei $PublishDir\VYRON.exe. Rode antes o publish-release.ps1 (ou passe -PublishDir)." }
if (Test-Path (Join-Path $PublishDir "studio-pack.zip")) { throw "O studio-pack.zip está na pasta publicada (não deveria ir no pacote)." }
$store = Get-Content (Join-Path $msixSrc "store.json") -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($k in @("identityName", "publisher", "publisherDisplayName", "displayName")) { if ([string]::IsNullOrWhiteSpace($store.$k)) { throw "msix\store.json sem '$k'." } }
if ($store.identityName -notmatch "^[A-Za-z0-9.\-]{3,50}$") { throw "identityName inválido em msix\store.json: $($store.identityName)" }
if ($store.publisher -notmatch "^CN=") { throw "publisher em msix\store.json precisa começar com CN= (copie do Partner Center)." }
$forStore = -not ($store.identityName -like "*Teste*")

# -- monta a pasta do pacote: o app publicado + ícones + manifesto --
$stage = Join-Path $root "publish\msix-stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Write-Host "==> Copiando o app publicado ($PublishDir)"
Copy-Item (Join-Path $PublishDir "*") $stage -Recurse -Force
Get-ChildItem $stage -Recurse -Include *.pdb | Remove-Item -Force   # símbolos não vão para a Store
# o pacote é só x64: o LibVLC de outros processadores (ARM64/x86) não serve e só aumenta o download
foreach ($d in @("libvlc\win-arm64", "libvlc\win-x86")) { $p = Join-Path $stage $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
Copy-Item (Join-Path $msixSrc "Assets") (Join-Path $stage "Assets") -Recurse -Force
$esc = { param($s) [System.Security.SecurityElement]::Escape([string]$s) }
$manifest = Get-Content (Join-Path $msixSrc "AppxManifest.xml") -Raw -Encoding UTF8
$manifest = $manifest.Replace("{{NAME}}", (& $esc $store.identityName))
$manifest = $manifest.Replace("{{PUBLISHER_NAME}}", (& $esc $store.publisherDisplayName))
$manifest = $manifest.Replace("{{PUBLISHER}}", (& $esc $store.publisher))
$manifest = $manifest.Replace("{{DISPLAY_NAME}}", (& $esc $store.displayName))
$manifest = $manifest.Replace("{{VERSION}}", $msixVersion)
if ($manifest -match "\{\{") { throw "Ficou algum {{...}} sem preencher no manifesto." }
[System.IO.File]::WriteAllText((Join-Path $stage "AppxManifest.xml"), $manifest, (New-Object System.Text.UTF8Encoding($false)))

# -- gera o .msix (o makeappx confere o manifesto) --
New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = Join-Path $OutDir ("VYRON-" + $msixVersion + "-x64.msix")
if (Test-Path $out) { Remove-Item $out -Force }
Write-Host "==> Gerando $out (versão $msixVersion)"
& $makeappx pack /d $stage /p $out /o
if ($LASTEXITCODE -ne 0) { throw "O makeappx falhou (veja o erro acima)." }

# -- assinatura de teste (só para instalar no seu PC; a Store assina a dela) --
if ($TestSign) {
    $signtool = Find-SdkTool "signtool.exe"
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $store.publisher -and $_.NotAfter -gt (Get-Date) -and $_.HasPrivateKey } | Select-Object -First 1
    if (-not $cert) {
        Write-Host "==> Criando um certificado de teste '$($store.publisher)' (fica no seu Windows, em Certificados › Pessoal)"
        $cert = New-SelfSignedCertificate -Type Custom -Subject $store.publisher -KeyUsage DigitalSignature -FriendlyName "VYRON MSIX (teste)" `
            -CertStoreLocation "Cert:\CurrentUser\My" -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") -NotAfter (Get-Date).AddYears(2)
    }
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $out
    if ($LASTEXITCODE -ne 0) { throw "O signtool falhou ao assinar o pacote de teste." }
    $cer = Join-Path $OutDir "VYRON-teste.cer"
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    Write-Host ""
    Write-Host "Pacote de TESTE assinado: $out"
    Write-Host "Para instalar neste PC (uma vez, PowerShell como administrador):"
    Write-Host "   Import-Certificate -FilePath `"$cer`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
    Write-Host "Depois dê dois cliques no .msix (ou: Add-AppxPackage `"$out`")."
} else {
    Write-Host ""
    Write-Host "Pacote para a Store: $out"
    if (-not $forStore) { Write-Warning "msix\store.json ainda está com a identidade de TESTE: a Store vai recusar. Copie Name/Publisher do Partner Center." }
    Write-Host "Envie este .msix no Partner Center (Envios › Pacotes). Ele vai sem assinatura: a Store assina."
}
$size = [math]::Round((Get-Item $out).Length / 1MB, 1)
Write-Host "Tamanho: $size MB"
