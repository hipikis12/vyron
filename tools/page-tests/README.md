# Testes das páginas de voz e chamada (v5.6)

Testa `room.html` (sala só de áudio) e `call.html` (chamada de DM) num Chromium sem o app, com um LiveKit falso.
Confere: TURN passado ao LiveKit, queda → reconexão, falha → troca para o Tencent sem tratamento duplo,
"sair" não vira queda, erros de JavaScript enviados ao app e a qualidade da tela (1080p30 / troca para 540p no ar).

```bash
pip install playwright && python -m playwright install chromium
cp ../../VYRON/Web/room.html ../../VYRON/Web/call.html ../../VYRON/Web/phonecam.js ../../VYRON/Web/relief.js .
python test_pages.py .
```
