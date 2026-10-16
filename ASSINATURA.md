# Assinatura de código do VYRON (Windows)

Assinar o instalador faz o Windows mostrar **"Editor: (seu nome)"** em vez de **"Editor desconhecido"**,
diminui falsos positivos de antivírus e garante que ninguém distribua um VYRON alterado com o seu nome
(qualquer mudança no arquivo quebra a assinatura).

O `publish-release.ps1` já faz tudo: o Velopack assina o `Setup.exe`, o `Update.exe`, o `VYRON.exe`
e as DLLs do app. Arquivos que já vêm assinados (runtime da Microsoft, DLLs do TRTC/Tencent) são mantidos como estão.
Cada assinatura leva **carimbo de tempo** (`/tr`), então continua válida mesmo depois que o certificado vencer.

## 1. Qual certificado

| Opção | Para quem | Observação |
|---|---|---|
| **Certificado OV de assinatura de código** (Certum, SSL.com, Sectigo e revendas) | Pessoa física ou empresa no Brasil | Desde 2023 a chave fica num **token USB** ou na **nuvem** (ex.: SimplySign da Certum, eSigner da SSL.com). Algumas autoridades vendem para pessoa física; outras pedem CNPJ — confira antes de comprar. |
| **Azure Artifact Signing** (~US$ 9,99/mês) | Empresas nos EUA, Canadá, UE e Reino Unido; pessoa física só EUA/Canadá | Hoje **não atende** pessoa física nem empresa do Brasil. Já está suportado no script (`-AzureMetadata`) caso isso mude. |
| **Certificado EV** | Empresas | Desde 2024 **não pula mais** o aviso do SmartScreen; não compensa pagar mais só por isso. |
| **Certificado de teste** (`create-test-certificate.ps1`) | Você, para testar | Grátis, mas só é confiável no seu computador. **Não** serve para distribuir. |

Dica: prefira a versão **na nuvem** (sem token físico) — dá para assinar de qualquer PC com Windows.

## 2. Instalar e achar o "thumbprint"

1. Compre e passe pela validação de identidade da autoridade (documentos, às vezes videochamada).
2. Instale o app deles (token: driver do token; nuvem: SimplySign Desktop / eSigner CKA) e faça login.
   O certificado aparece no Windows em **Certificados – Usuário Atual › Pessoal**.
3. No PowerShell, veja o thumbprint:
   ```powershell
   Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Format-List Subject, Thumbprint, NotAfter
   ```

## 3. Gerar o instalador assinado

```powershell
.\publish-release.ps1 -Version 3.7.0 -CertThumbprint 0123456789ABCDEF0123456789ABCDEF01234567
```
O token / app da nuvem pode pedir o PIN ou a confirmação no celular durante a assinatura (uma vez por lote de arquivos).

No fim o script mostra:
```
Setup.exe: Valid — CN=Seu Nome, ...
```

Outras formas (use só uma):
```powershell
# Azure Artifact Signing (precisa do Azure CLI logado)
.\publish-release.ps1 -Version 3.7.0 -AzureMetadata .\azure-signing.json

# Arquivo .pfx (só teste; a senha vai por variável de ambiente, nunca na linha de comando)
$env:TRTC_SIGN_PFX_PASSWORD = "senha-do-pfx"
.\publish-release.ps1 -Version 3.7.0 -PfxPath .\teste.pfx
```
`azure-signing.json`:
```json
{
  "Endpoint": "https://eus.codesigning.azure.net",
  "CodeSigningAccountName": "nome-da-conta",
  "CertificateProfileName": "nome-do-perfil"
}
```

## 4. Testar antes de comprar

```powershell
.\create-test-certificate.ps1 -Trust
.\publish-release.ps1 -Version 3.7.0 -CertThumbprint <thumbprint mostrado>
```
Clique com o botão direito no `Releases\VYRON-win-Setup.exe` › **Propriedades › Assinaturas Digitais**.
Em outros computadores esse certificado de teste aparece como não confiável — é normal.

## 5. Sobre o SmartScreen

Mesmo assinado, um certificado **novo** ainda pode mostrar o aviso azul por um tempo: o SmartScreen cria
"reputação" conforme o instalador é baixado e executado sem problemas. A reputação fica ligada ao **certificado**,
então as próximas versões assinadas com o mesmo certificado já começam confiáveis. Por isso:
- use sempre o mesmo certificado e renove antes de vencer (o script avisa se estiver vencido);
- distribua sempre pelo mesmo link (HTTPS) e não reempacote o Setup.exe.

## 6. Cuidados

- **Nunca** coloque `.pfx`, senhas ou PIN no Git, no zip do projeto ou no servidor.
- Quem tem o certificado consegue assinar programas **em seu nome**. Se perder o token ou suspeitar de vazamento,
  peça a **revogação** à autoridade certificadora na hora.
- As atualizações automáticas também saem assinadas, porque passam pelo mesmo `vpk pack`.
