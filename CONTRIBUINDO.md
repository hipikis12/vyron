# Como contribuir com o VYRON

Obrigado por querer ajudar! Este guia leva você de "baixei o código" até "meu envio passou no GitHub".

## 1. Entender o projeto

Leia nesta ordem (30 minutos):
1. [`docs/ARQUITETURA.md`](docs/ARQUITETURA.md) — as peças e como conversam.
2. [`docs/ESTUDIO.md`](docs/ESTUDIO.md) — se vai mexer no Estúdio (gravar, live, chat, IA, jogos).
3. [`SEGURANCA.md`](SEGURANCA.md) — as regras que não se quebra.
4. A nota da versão atual (`V*.*-CHANGES.txt` na raiz) — o que mudou por último e por quê.

## 2. Preparar o ambiente

| Para mexer em | Precisa de |
|---|---|
| Servidor | .NET 8 SDK |
| Cliente Windows | Windows 10/11, .NET 8 SDK (ou Visual Studio 2022), WebView2 |
| Páginas (HTML/JS) | só um editor e um navegador; para os testes, Python 3 + Playwright |
| App Android | Node 22, Android SDK (o CI compila; veja `ANDROID.md`) |

```
dotnet build VYRON.Server/VYRON.Server.csproj -c Release
dotnet build VYRON/VYRON.csproj -c Release -p:Platform=x64      # só no Windows
dotnet test  tests/VYRON.Tests -c Release
```

## 3. Fazer uma mudança

1. Crie um branch (`claude/vX.YY` ou `seunome/o-que-faz`). **Não** envie direto para `main`.
2. Mude o mínimo necessário. Siga o estilo do arquivo (nomes e comentários em **português**).
3. **Comente o porquê**, não o óbvio: a regra de negócio, o limite e a razão de segurança. Funções públicas levam
   `/// <summary>` (C#) ou um comentário `/** … */` (JavaScript) dizendo o que recebem e devolvem.
4. **Escreva o teste junto** (veja [`docs/TESTES.md`](docs/TESTES.md)): comportamento novo = teste novo; bug corrigido = teste que falhava antes.
5. Se mexeu no que o usuário vê, atualize a nota da versão.

## 4. Convenções

- **Segredos:** nunca no código, no log, na página nem no commit. No PC: DPAPI; no servidor: variável de ambiente.
- **Texto de fora é hostil:** chat, nomes, links e respostas de IA passam por limpeza e limite antes de aparecer, ser falados ou ir para a IA.
- **Config nova na página:** entra por uma função `fixNN()` que valida cada campo e dá o padrão (o `cfg` salvo pode vir de qualquer versão).
- **Sem `eval`/`new Function`** nas páginas (o CI confere). **Sem rota nova sem login** a menos que entre em `tools/security/anonymous-routes.txt` com motivo.
- **Código que depende de tela ou do Windows** (`*Form.cs`) deve ficar fino; a lógica vai para classes puras que os testes alcançam (exemplo: `StudioPrompts.cs`).
- **Mensagens para o usuário:** português claro, sem jargão, dizendo o que fazer ("Coloque a chave do OpenRouter em…").

## 5. Versões

Cada versão tem: branch próprio, `VX.YY-CHANGES.txt` na raiz (a anterior vai para `historico/`), `<Version>` igual em
`VYRON/VYRON.csproj` e `VYRON.Server/VYRON.Server.csproj`. O GitHub (aba *Actions*) precisa ficar verde — o único job que
pode aparecer "cancelado" é o do macOS, sem problema.

## 6. Mensagens de commit

Primeira linha curta no imperativo e com o assunto: `v7.51: documentação e testes do Estúdio`. No corpo, o porquê.

## 7. Dúvidas e problemas

Abra uma *issue* descrevendo: o que você esperava, o que aconteceu, a versão (`V*.*-CHANGES.txt`) e, se houver, o trecho
do registro (`%LocalAppData%\VYRON\*.log` — **sem** chaves nem senhas).
