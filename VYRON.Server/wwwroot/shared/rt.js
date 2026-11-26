// VYRON — cliente de tempo real (protocolo JSON do SignalR por WebSocket), sem dependências externas.
// Uso: const rt = new VyronRealtime(() => token); rt.on("MessageCreated", m => ...); await rt.start(); await rt.invoke("JoinChannel", 5);
"use strict";
(function () {
  const RS = "\u001e";
  class VyronRealtime {
    constructor(tokenFactory, path) {
      this.tokenFactory = tokenFactory;
      this.path = path || "/hubs/chat";
      this.handlers = new Map();
      this.pending = new Map();
      this.nextId = 1;
      this.ws = null;
      this.state = "disconnected";          // disconnected | connecting | connected
      this.stopped = true;
      this.attempt = 0;
      this.onstatechange = null;            // (state) => void
      this.onreconnected = null;            // () => void
      this._ping = null; this._watchdog = null; this._lastSeen = 0;
      this._waiters = [];                   // v7.71: invoke() feito enquanto conecta espera a conexão (antes falhava na hora)
    }
    on(name, fn) { const k = name.toLowerCase(); if (!this.handlers.has(k)) this.handlers.set(k, []); this.handlers.get(k).push(fn); }
    off(name) { this.handlers.delete(name.toLowerCase()); }
    _set(s) {
      if (s === "connected") { const w = this._waiters; this._waiters = []; for (const x of w) x.res(); }
      else if (s === "disconnected" && this.stopped) { const w = this._waiters; this._waiters = []; for (const x of w) x.rej(new Error("Sem conexão de tempo real.")); }
      this._set0(s);
    }
    _set0(s) { this.state = s; try { this.onstatechange && this.onstatechange(s); } catch (e) { console.error(e); } }

    start() { this.stopped = false; return this._connect(false); }
    stop() {
      this.stopped = true;
      clearInterval(this._ping); clearInterval(this._watchdog);
      if (this.ws) { try { this.ws.close(1000); } catch (e) {} }
      this.ws = null; this._set("disconnected");
    }

    _connect(isRetry) {
      return new Promise((resolve, reject) => {
        const token = this.tokenFactory();
        if (!token) { reject(new Error("Sem sessão.")); return; }
        const proto = location.protocol === "https:" ? "wss:" : "ws:";
        // v6.2: com a sessão em cookie o navegador manda o cookie sozinho (token "cookie" = não vai na URL)
        const url = proto + "//" + location.host + this.path + "?" + (token !== "cookie" ? "access_token=" + encodeURIComponent(token) + "&" : "") + "client=web&v=6.60.0-web";   // v5.9.2: o servidor sabe que é a web
        this._set("connecting");
        let ws;
        try { ws = new WebSocket(url); } catch (e) { this._retry(); reject(e); return; }
        this.ws = ws;
        let handshakeDone = false, buffer = "";
        ws.onopen = () => ws.send(JSON.stringify({ protocol: "json", version: 1 }) + RS);
        ws.onmessage = ev => {
          this._lastSeen = Date.now();
          buffer += typeof ev.data === "string" ? ev.data : "";
          let i;
          while ((i = buffer.indexOf(RS)) >= 0) {
            const frame = buffer.slice(0, i); buffer = buffer.slice(i + 1);
            if (!frame) continue;
            let msg; try { msg = JSON.parse(frame); } catch (e) { continue; }
            if (!handshakeDone) {
              handshakeDone = true;
              if (msg.error) { reject(new Error(msg.error)); try { ws.close(); } catch (e) {} return; }
              this.attempt = 0; this._set("connected"); this._startTimers();
              resolve();
              if (isRetry && this.onreconnected) { try { this.onreconnected(); } catch (e) { console.error(e); } }
              continue;
            }
            this._dispatch(msg);
          }
        };
        ws.onclose = ev => {
          clearInterval(this._ping); clearInterval(this._watchdog);
          for (const [, p] of this.pending) p.reject(new Error("Conexão de tempo real caiu."));
          this.pending.clear();
          if (this.ws === ws) this.ws = null;
          if (!handshakeDone) reject(new Error("Não foi possível conectar ao tempo real."));
          if (this.stopped) { this._set("disconnected"); return; }
          if (ev.code === 1008 || ev.code === 4401) { this._set("disconnected"); return; }   // sem permissão: não insiste
          this._retry();
        };
        ws.onerror = () => { /* o onclose cuida */ };
      });
    }

    _retry() {
      if (this.stopped) return;
      this._set("connecting");
      const delays = [0, 2000, 5000, 10000, 15000, 30000];
      // v7.40: espera aleatória — quando o servidor reinicia, milhares de páginas voltavam no MESMO segundo e derrubavam o banco.
      // 1ª tentativa: 0 a 3 s; depois a espera da tabela ±30%.
      const base = delays[Math.min(this.attempt, delays.length - 1)];
      const wait = this.attempt === 0 ? Math.random() * 3000 : base * (0.7 + Math.random() * 0.6);
      this.attempt++;
      setTimeout(() => { if (!this.stopped && !this.ws) this._connect(true).catch(() => {}); }, wait);
    }

    _startTimers() {
      clearInterval(this._ping); clearInterval(this._watchdog);
      this._ping = setInterval(() => this._send({ type: 6 }), 15000);
      this._watchdog = setInterval(() => {   // o servidor manda ping a cada 15 s; 35 s sem nada = conexão morta
        if (this.ws && Date.now() - this._lastSeen > 35000) { try { this.ws.close(4000); } catch (e) {} }
      }, 5000);
    }

    _send(obj) { if (this.ws && this.ws.readyState === 1) { this.ws.send(JSON.stringify(obj) + RS); return true; } return false; }

    _dispatch(msg) {
      switch (msg.type) {
        case 1: {   // invocação vinda do servidor
          const list = this.handlers.get(String(msg.target || "").toLowerCase());
          if (list) for (const fn of list) { try { fn.apply(null, msg.arguments || []); } catch (e) { console.error(e); } }
          break;
        }
        case 3: {   // resposta de uma chamada nossa
          const p = this.pending.get(msg.invocationId);
          if (p) { this.pending.delete(msg.invocationId); if (msg.error) p.reject(new Error(msg.error)); else p.resolve(msg.result); }
          break;
        }
        case 6: break;   // ping
        case 7:          // o servidor fechou
          if (msg.error) console.warn("Tempo real:", msg.error);
          try { this.ws && this.ws.close(msg.allowReconnect ? 4000 : 1008); } catch (e) {}
          break;
      }
    }

    invoke(target, ...args) {
      // v7.71: ainda conectando (a página abriu e já entrou na conversa) → espera até 15 s em vez de falhar
      if (this.state !== "connected" && !this.stopped)
        return new Promise((res, rej) => { const w = { res, rej }; this._waiters.push(w); setTimeout(() => { const i = this._waiters.indexOf(w); if (i >= 0) { this._waiters.splice(i, 1); rej(new Error("Sem conexão de tempo real.")); } }, 15000); })
          .then(() => this.invoke(target, ...args));
      return new Promise((resolve, reject) => {
        const id = String(this.nextId++);
        if (!this._send({ type: 1, invocationId: id, target, arguments: args })) { reject(new Error("Sem conexão de tempo real.")); return; }
        this.pending.set(id, { resolve, reject });
        setTimeout(() => { if (this.pending.has(id)) { this.pending.delete(id); reject(new Error("Tempo esgotado.")); } }, 20000);
      });
    }

    send(target, ...args) { this._send({ type: 1, target, arguments: args }); }
  }
  window.VyronRealtime = VyronRealtime;
})();
