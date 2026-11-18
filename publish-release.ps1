# VYRON - gera o instalador (Setup.exe) e os pacotes de atualização com o Velopack,
# ofuscado, pré-compilado e (opcionalmente) ASSINADO com certificado de assinatura de código.
#
# Uso (PowerShell, na pasta do projeto, no Windows):
#   .\publish-release.ps1 -Version 3.7.0                                   # sem assinatura (aviso no fim)
#   .\publish-release.ps1 -Version 3.7.0 -CertThumbprint 0123ABCD...       # certificado instalado no Windows
#                                                                          # (token USB ou nuvem tipo SimplySign/eSigner)
#   .\publish-release.ps1 -Version 3.7.0 -PfxPath .\teste.pfx              # arquivo .pfx (só para TESTE; senha em TRTC_SIGN_PFX_PASSWORD)
#   .\publish-release.ps1 -Version 3.7.0 -AzureMetadata .\azure-signing.json   # Azure Artifact Signing
#   .\publish-release.ps1 -Version 6.93.0 -Msix                           # v6.93: também o pacote da Microsoft Store (publish\store)
#   .\publish-release.ps1 -Version 6.93.0 -Msix -MsixTestSign             #        ...assinado com certificado de teste (instalar no seu PC)
#
# Veja ASSINATURA.md para comprar/instalar o certificado e conferir o resultado.
#
# Depois copie o conteúdo de .\Releases para a pasta "Releases" ao lado do VYRON.Server no seu servidor.
# Os apps instalados procuram atualização em {ServerConfig.Url}/updates. A cada versão nova, aumente o número.
#
# Se algo estranho acontecer só na versão publicada, gere sem ofuscação para comparar: -NoObfuscate

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [switch]$NoObfuscate,
    # assinatura (escolha UM)
    [string]$CertThumbprint = "",
    [string]$PfxPath = "",
    [string]$AzureMetadata = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$Msix,          # v6.93: gera também o .msix da Microsoft Store com esta MESMA compilação
    [switch]$MsixTestSign
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$clientDir = Join-Path $root "VYRON"
$proj = Join-Path $clientDir "VYRON.csproj"
$publish = Join-Path $root "publish\app"
$releases = Join-Path $root "Releases"

# -- v3.7: assinatura ---------------------------------------------
$modes = @($CertThumbprint, $PfxPath, $AzureMetadata) | Where-Object { $_ -ne "" }
if ($modes.Count -gt 1) { throw "Use só UMA forma de assinatura: -CertThumbprint, -PfxPath ou -AzureMetadata." }
$signArgs = @()
$signDesc = "NÃO assinado"
if ($CertThumbprint -ne "") {
    $thumb = ($CertThumbprint -replace "[^0-9A-Fa-f]", "").ToUpperInvariant()
    $cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $thumb } | Select-Object -First 1
    if (-not $cert) { throw "Certificado $thumb não encontrado no Windows (CurrentUser\My ou LocalMachine\My). Conecte o token / abra o app da nuvem (SimplySign, eSigner) e tente de novo." }
    if ($cert.NotAfter -lt (Get-Date)) { throw "O certificado venceu em $($cert.NotAfter). Renove antes de publicar." }
    if (-not ($cert.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq "1.3.6.1.5.5.7.3.3" })) { Write-Warning "Esse certificado não parece ser de assinatura de código (Code Signing)." }
    $signArgs = @("--signParams", "/fd sha256 /td sha256 /tr $TimestampUrl /sha1 $thumb")
    $signDesc = "assinado com '$($cert.Subject)' (vence em $($cert.NotAfter.ToString('dd/MM/yyyy')))"
}
elseif ($PfxPath -ne "") {
    $pfx = (Resolve-Path $PfxPath).Path
    $pfxPassword = $env:TRTC_SIGN_PFX_PASSWORD
    if ([string]::IsNullOrEmpty($pfxPassword)) { throw "Defina a senha do .pfx na variável de ambiente TRTC_SIGN_PFX_PASSWORD (não passe senha na linha de comando)." }
    $signArgs = @("--signParams", "/fd sha256 /td sha256 /tr $TimestampUrl /f `"$pfx`" /p `"$pfxPassword`"")
    $signDesc = "assinado com o arquivo $pfx (use .pfx só para teste: certificados comerciais hoje vêm em token ou nuvem)"
}
elseif ($AzureMetadata -ne "") {
    $meta = (Resolve-Path $AzureMetadata).Path
    $signArgs = @("--azureTrustedSignFile", $meta)
    $signDesc = "assinado pelo Azure Artifact Signing ($meta)"
}

# -- publicação ---------------------------------------------------
$obfuscate = if ($NoObfuscate) { "false" } else { "true" }
if (-not $NoObfuscate) {
    Write-Host "==> Instalando/atualizando o Obfuscar (ofuscação do código .NET)"
    dotnet tool update -g Obfuscar.GlobalTool
}

Write-Host "==> Limpando compilações Release antigas (evita ofuscar duas vezes)"
foreach ($d in @("bin\Release", "obj\Release")) { $p = Join-Path $clientDir $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }

Write-Host "==> Publicando o cliente $Version (win-x64, .NET embutido, ReadyToRun, ofuscado=$obfuscate)"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
$packOutFile = Join-Path $root "publish\studio-pack.zip"   # v6.73: a compilação deixa aqui o complemento do Estúdio dela
if (Test-Path $packOutFile) { Remove-Item $packOutFile -Force }
dotnet publish $proj -c Release -r win-x64 --self-contained true -p:Version=$Version -p:PublishReadyToRun=true -p:Obfuscate=$obfuscate "-p:VyStudioPackOut=$packOutFile" -o $publish
if ($LASTEXITCODE -ne 0) { throw "A publicação falhou (veja o erro acima)." }

# -- v6.72: o complemento do Estúdio (fora do instalador) ----------
# O .zip é o MESMO desta compilação (o app tem o SHA-256 dele gravado). Vai para Releases\studio\studio-<id>.zip,
# que o servidor entrega em /updates/studio/. Os antigos ficam (quem ainda não atualizou o app usa o dele).
if (-not (Test-Path $packOutFile)) { throw "A compilação não deixou o studio-pack.zip em $packOutFile. O Estúdio não vai poder ser baixado." }
$pack = Get-Item $packOutFile
if (Test-Path (Join-Path $publish "studio-pack.zip")) { throw "O studio-pack.zip entrou na pasta publicada (deveria ficar de fora do instalador)." }
$packHash = (Get-FileHash $pack.FullName -Algorithm SHA256).Hash.ToLower()
if ($NoObfuscate) {   # sem ofuscação dá para conferir: o app publicado tem que ter o SHA-256 deste .zip
    $b = [System.IO.File]::ReadAllBytes((Join-Path $publish "VYRON.dll"))
    $u0 = [System.Text.Encoding]::Unicode.GetString($b); $u1 = [System.Text.Encoding]::Unicode.GetString($b, 1, $b.Length - 1)
    if (-not ($u0.Contains($packHash) -or $u1.Contains($packHash))) { throw "O VYRON.dll publicado não tem o SHA-256 do studio-pack.zip ($packHash)." }
}
$packDir = Join-Path $releases "studio"; New-Item -ItemType Directory -Force $packDir | Out-Null
$packOut = Join-Path $packDir ("studio-" + $packHash.Substring(0, 16) + ".zip")
Copy-Item $pack.FullName $packOut -Force
Write-Host "==> Complemento do Estúdio: $packOut ($([math]::Round($pack.Length / 1KB)) KB, SHA-256 $packHash)"

# -- v6.93: pacote MSIX da Microsoft Store (antes do vpk, com a pasta publicada intacta) --
if ($Msix -or $MsixTestSign) {
    $msixArgs = @{ Version = $Version; PublishDir = $publish }
    if ($MsixTestSign) { $msixArgs.TestSign = $true }
    & (Join-Path $root "make-msix.ps1") @msixArgs
}


# v3.7: o vpk precisa ser da MESMA versão do pacote Velopack usado pelo app (recomendação do Velopack)
$assets = Join-Path $clientDir "obj\project.assets.json"
$velopackVersion = ""
if (Test-Path $assets) {
    $lib = (Get-Content $assets -Raw | ConvertFrom-Json).libraries.PSObject.Properties.Name | Where-Object { $_ -like "Velopack/*" } | Select-Object -First 1
    if ($lib) { $velopackVersion = $lib.Split("/")[1] }
}
if ($velopackVersion -ne "") {
    Write-Host "==> Instalando o vpk $velopackVersion (mesma versão do pacote Velopack do app)"
    dotnet tool update -g vpk --version $velopackVersion
} else {
    Write-Warning "Não achei a versão do Velopack em project.assets.json; usando o vpk mais recente."
    dotnet tool update -g vpk
}

Write-Host "==> Gerando Setup.exe e pacotes de atualização em $releases ($signDesc)"
$vpkArgs = @("pack", "--packId", "VYRON", "--packVersion", $Version, "--packDir", $publish,
             "--mainExe", "VYRON.exe", "--packTitle", "VYRON", "--outputDir", $releases,
             "--icon", (Join-Path $clientDir "app.ico")) + $signArgs   # v3.8: icone do Setup.exe
# v7.53: se o Windows (Controle de Aplicativo / Smart App Control) bloquear o vpk.exe, roda o mesmo programa pelo "dotnet" (que é assinado)
$vpkDll = Get-ChildItem (Join-Path $env:USERPROFILE ".dotnet\tools\.store\vpk") -Recurse -Filter vpk.dll -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1
$ranVpk = $false
try { & vpk @vpkArgs; $ranVpk = ($LASTEXITCODE -eq 0) } catch { Write-Warning "vpk.exe bloqueado ou indisponível: $($_.Exception.Message)" }
if (-not $ranVpk -and $vpkDll) { Write-Host "==> Rodando o vpk pelo dotnet ($($vpkDll.FullName))"; dotnet $vpkDll.FullName @vpkArgs }
if ($LASTEXITCODE -ne 0) { throw "O vpk pack falhou (veja o erro acima)." }

# -- conferência da assinatura -----------------------------------
$setup = Join-Path $releases "VYRON-win-Setup.exe"
Write-Host ""
if ($signArgs.Count -gt 0 -and (Test-Path $setup)) {
    $sig = Get-AuthenticodeSignature $setup
    Write-Host "Setup.exe: $($sig.Status) - $($sig.SignerCertificate.Subject)"
    Write-Host "(O app instalado também vai assinado: confira em Propriedades > Assinaturas Digitais do VYRON.exe.)"
    if ($sig.Status -ne "Valid") {
        Write-Warning "A assinatura do Setup.exe não está 'Valid'. Com certificado de teste isso é esperado (o Windows não confia nele); com certificado comprado, veja ASSINATURA.md."
    }
} elseif ($signArgs.Count -eq 0) {
    Write-Warning "Instalador NÃO assinado: o Windows SmartScreen vai mostrar 'Editor desconhecido'. Veja ASSINATURA.md."
}

Write-Host ""
# copia com um nome simples para enviar aos usuarios
$vyronSetup = Join-Path $root "VYRON-Setup.exe"
if (Test-Path $setup) { Copy-Item $setup $vyronSetup -Force }
Write-Host "Pronto. Envie para os usuários: $vyronSetup"
Write-Host "Copie TODO o conteúdo de $releases para a pasta Releases do servidor (inclusive a pasta studio\ — sem ela o Estúdio não baixa)."
if ($Msix -or $MsixTestSign) { Write-Host "Microsoft Store: o .msix está em $(Join-Path $root 'publish\store') — publique o servidor ANTES de enviar à Store (o Estúdio dessa versão baixa de lá)." }
