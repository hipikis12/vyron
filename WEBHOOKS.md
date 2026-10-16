# Webhooks e bots do VYRON (v5.7)

## 1. Criar
No app: botão direito num **canal de texto** → **Integrações (webhooks e bots)** → **Novo webhook**
(precisa da permissão *Gerenciar canais*). Copie a URL que aparece. Ela é secreta e **só aparece uma vez**.
Se vazar, use **Gerar nova URL**: a antiga para de funcionar na hora.

A URL tem este formato:

```
https://vps71979.publiccloud.com.br/api/webhooks/12/9f2c...(48 caracteres)
```

## 2. Mandar avisos para o canal (webhook)

### curl (Linux, scripts de deploy, cron)
```bash
URL="https://vps71979.publiccloud.com.br/api/webhooks/12/SEU_SEGREDO"

# texto puro
curl -d "Backup da VPS terminou ✅" "$URL"

# JSON (com nome personalizado)
curl -H "Content-Type: application/json" \
     -d '{"content":"**Deploy** da versão 2.3 concluído\nhttps://meusite.com","username":"Deploy"}' "$URL"
```

### PowerShell (Windows)
```powershell
$url = "https://vps71979.publiccloud.com.br/api/webhooks/12/SEU_SEGREDO"
Invoke-RestMethod -Method Post -Uri $url -ContentType "application/json; charset=utf-8" `
  -Body (@{ content = "O servidor reiniciou às $(Get-Date -Format HH:mm)"; username = "Monitor" } | ConvertTo-Json)
```

### GitHub
Repositório → **Settings → Webhooks → Add webhook**
- *Payload URL*: a URL do webhook
- *Content type*: `application/json`
- Eventos: "Send me everything" ou só os que quiser.

O VYRON entende push, pull request, issues, comentários, releases, workflows (Actions) e estrelas, e mostra
uma mensagem curta com o link.

### Formatos aceitos
| Formato | Exemplo |
|---|---|
| Discord | `{"content":"texto","username":"Nome","embeds":[{"title":"T","description":"D","url":"https://..","fields":[{"name":"A","value":"B"}]}]}` |
| Slack | `{"text":"texto"}` |
| Genérico | `{"message":"texto"}` ou `{"title":"Título","body":"Texto"}` |
| Texto puro | qualquer corpo que não seja JSON |

- Markdown funciona (`**negrito**`, `` `código` ``, links, `@usuario` notifica a pessoa, `:emoji_do_servidor:`).
- `?wait=true` no fim da URL devolve a mensagem criada (JSON); sem ele a resposta é `204`.
- Limites: 30 avisos por minuto por webhook, corpo de até 64 KB, texto de até 4000 caracteres.

## 3. Bots (comandos no canal)
Em **Editar**, preencha o **Endereço do bot** (precisa ser `https://` público) e o **prefixo** (padrão `!`).
Quando alguém escreve no canal `!clima Recife`, o VYRON faz um POST para o endereço do bot:

```json
{
  "type": "command",
  "webhookId": 12, "serverId": 3, "channelId": 7, "channelName": "geral",
  "messageId": 4521,
  "author": { "id": 5, "username": "ana", "displayName": "Ana" },
  "content": "!clima Recife",
  "command": "clima",
  "args": "Recife",
  "sentAt": "2026-10-11T14:32:00Z"
}
```

Cabeçalhos: `X-Vyron-Event: command` e `X-Vyron-Signature: sha256=<hmac>`, o HMAC-SHA256 do corpo com a
**chave de assinatura** (aparece em *Editar*). Confira a assinatura para ter certeza de que veio do seu VYRON.

O bot pode responder **na hora** (até 8 segundos) com:
```json
{ "content": "Recife: 29 °C, sol", "username": "Clima" }
```
ou responder **depois**, mandando um POST para a URL do webhook (seção 2).

### Exemplo de bot em Python (Flask)
```python
import hmac, hashlib, os
from flask import Flask, request, jsonify, abort

app = Flask(__name__)
SECRET = os.environ["VYRON_SECRET"].encode()   # chave de assinatura do webhook

@app.post("/vyron")
def vyron():
    body = request.get_data()
    expected = "sha256=" + hmac.new(SECRET, body, hashlib.sha256).hexdigest()
    if not hmac.compare_digest(expected, request.headers.get("X-Vyron-Signature", "")):
        abort(401)
    data = request.get_json()
    if data["command"] == "ping":
        return jsonify(content=f"pong, {data['author']['displayName']}!")
    if data["command"] == "dado":
        import random
        return jsonify(content=f"🎲 {random.randint(1, 6)}", username="Dado")
    return jsonify(content="Comandos: !ping, !dado")
```

### Regras de segurança do lado do VYRON
- Só `https`, sem seguir redirecionamentos, e nunca para endereços internos (127.0.0.1, 10.x, 172.16–31.x,
  192.168.x, 169.254.x, IPv6 locais), mesmo que o nome do bot resolva para um deles.
- No máximo 8 s por chamada; a resposta é lida até 16 KB.
- Mensagens enviadas por webhooks/bots **não** disparam outros bots (evita loop infinito).
