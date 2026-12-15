# VYRON v6.90 — cria a CHAVE DE ASSINATURA do app Android (só no seu PC) e copia o que vai para os Secrets do GitHub.
#
# Uso (PowerShell, na pasta do projeto):
#   .\tools\android-keystore.ps1
#   .\tools\android-keystore.ps1 -Out "D:\Chaves\vyron-release.jks"
#
# • A senha você digita no próprio keytool (não fica neste script, no histórico do PowerShell nem em lugar nenhum).
# • NUNCA mande o .jks nem a senha para ninguém e nunca coloque no Git (o .gitignore já recusa *.jks).
# • Guarde DUAS cópias do .jks + a senha (ex.: pen drive e um cofre de senhas). Com a "Assinatura de apps do Google
#   Play" ligada, essa é só a chave de ENVIO: se perder, o Google deixa trocar. Sem ela, perder = não atualiza mais o app.
param(
    [string]$Out = (Join-Path $HOME "Documents\VYRON-chave\vyron-release.jks"),
    [string]$Alias = "vyron"
)
$ErrorActionPreference = "Stop"

# keytool: do Java no PATH, do JAVA_HOME ou do Android Studio
$kt = $null
$cmd = Get-Command keytool -ErrorAction SilentlyContinue
if ($cmd) { $kt = $cmd.Source }
foreach ($p in @("$env:JAVA_HOME\bin\keytool.exe", "$env:ProgramFiles\Android\Android Studio\jbr\bin\keytool.exe", "$env:LOCALAPPDATA\Programs\Android Studio\jbr\bin\keytool.exe")) {
    if (-not $kt -and $p -and (Test-Path $p)) { $kt = $p }
}
if (-not $kt) { throw "Não achei o keytool. Instale o Android Studio (ele traz o Java) ou o JDK 21 e rode de novo." }

if (Test-Path $Out) { throw "Já existe uma chave em $Out. Este script nunca sobrescreve (uma chave nova não atualiza o app já publicado)." }
New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null

Write-Host ""
Write-Host "==> Criando a chave do VYRON em $Out" -ForegroundColor Cyan
Write-Host "    O keytool vai pedir uma SENHA (mínimo 6 caracteres; use uma forte e guarde num cofre de senhas)."
Write-Host ""
& $kt -genkeypair -v -keystore $Out -storetype PKCS12 -alias $Alias -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=VYRON, O=VYRON, C=BR"
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Out)) { throw "O keytool não criou a chave." }

# só o dono do Windows lê o arquivo
try {
    $acl = Get-Acl $Out; $acl.SetAccessRuleProtection($true, $false)
    $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($me, "FullControl", "Allow")))
    Set-Acl $Out $acl
} catch { Write-Host "(aviso: não deu para restringir as permissões do arquivo: $($_.Exception.Message))" -ForegroundColor Yellow }

[Convert]::ToBase64String([IO.File]::ReadAllBytes($Out)) | Set-Clipboard

Write-Host ""
Write-Host "==> Pronto. O conteúdo da chave (base64) já está COPIADO." -ForegroundColor Green
Write-Host ""
Write-Host "No GitHub: hipikis12/vyron > Settings > Secrets and variables > Actions > New repository secret"
Write-Host "   VYRON_KEYSTORE_B64       = Ctrl+V (o que acabou de ser copiado)"
Write-Host "   VYRON_KEYSTORE_PASSWORD  = a senha que você digitou"
Write-Host "   VYRON_KEY_ALIAS          = $Alias"
Write-Host "   VYRON_KEY_PASSWORD       = a mesma senha"
Write-Host ""
Write-Host "Depois disso, cada compilação gera também 'vyron-android-release' (.aab para a Play Store e .apk assinado)."
Write-Host ""
Write-Host "AGORA: faça 2 cópias de $Out (pen drive + cofre de senhas) e limpe a área de transferência (copie outra coisa)." -ForegroundColor Yellow
