# VYRON - cria um certificado de assinatura de código de TESTE (autoassinado).
#
# Serve só para testar o fluxo de assinatura do publish-release.ps1 no seu computador.
# NÃO tira o aviso do SmartScreen nos computadores dos usuários: para isso é preciso um
# certificado comprado de uma autoridade certificadora (veja ASSINATURA.md).
#
# Uso:  .\create-test-certificate.ps1            (cria e mostra o thumbprint)
#       .\create-test-certificate.ps1 -Trust     (também confia nele NESTE computador, para ver "Valid")

param([switch]$Trust)
$ErrorActionPreference = "Stop"

$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=VYRON (TESTE)" `
    -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears(1)

Write-Host "Certificado de teste criado:"
Write-Host "  Assunto   : $($cert.Subject)"
Write-Host "  Thumbprint: $($cert.Thumbprint)"
Write-Host ""

if ($Trust) {
    # copia a parte pública para "Autoridades raiz confiáveis" e "Fornecedores confiáveis" do seu usuário
    $tmp = Join-Path $env:TEMP "vyron-teste.cer"
    Export-Certificate -Cert $cert -FilePath $tmp | Out-Null
    Import-Certificate -FilePath $tmp -CertStoreLocation Cert:\CurrentUser\Root | Out-Null
    Import-Certificate -FilePath $tmp -CertStoreLocation Cert:\CurrentUser\TrustedPublisher | Out-Null
    Remove-Item $tmp
    Write-Host "Confiado neste computador (só no seu usuário). Para remover depois: certmgr.msc."
    Write-Host ""
}

Write-Host "Agora gere o instalador assinado com ele:"
Write-Host "  .\publish-release.ps1 -Version 3.7.0 -CertThumbprint $($cert.Thumbprint)"
