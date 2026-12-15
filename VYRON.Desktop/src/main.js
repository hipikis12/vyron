// VYRON v7.09 — app para Linux e macOS (Electron). Uma janela que abre a versão web do servidor
// (VYRON.Server/wwwroot/app), como o app Android faz com o Capacitor. Chromium completo: voz, câmera e
// transmissão de tela funcionam igual ao Chrome.
//
// Segurança (o que esta casca garante):
//  • a página não tem acesso a nada do computador (sem Node, contextIsolation, sandbox); só o VYRON abre aqui;
//  • navegação presa ao endereço oficial (https); links de fora abrem no navegador do sistema;
//  • microfone, câmera, tela e avisos só para o endereço oficial; nada mais é liberado;
//  • certificado inválido = não abre (sem "continuar mesmo assim");
//  • a sessão (cookie HttpOnly) fica no perfil do app, cifrada pelo chaveiro do sistema;
//  • nenhuma chave ou senha dentro do app.
"use strict";
const { app, BrowserWindow, session, shell, desktopCapturer, ipcMain, Menu, dialog, systemPreferences } = require("electron");
const path = require("node:path");
const { server, appPath } = require("./config");

const ORIGIN = new URL(server).origin;
const VERSION = app.getVersion();
const isMac = process.platform === "darwin";
let win = null, picker = null;

app.setName("VYRON");
if (process.platform === "linux") app.commandLine.appendSwitch("enable-features", "WebRTCPipeWireCapturer");   // tela no Wayland (portal)
if (!app.requestSingleInstanceLock()) app.exit(0);   // já aberto: a outra janela vem para a frente
app.on("second-instance", () => { if (win) { if (win.isMinimized()) win.restore(); win.show(); win.focus(); } });

const sameOrigin = u => { try { return new URL(u).origin === ORIGIN; } catch { return false; } };
const isHttp = u => { try { const p = new URL(u).protocol; return p === "https:" || p === "http:"; } catch { return false; } };
const openOutside = u => { if (isHttp(u) || /^mailto:/i.test(u)) shell.openExternal(u).catch(() => {}); };

function harden(ses) {
  const allowed = new Set(["media", "display-capture", "notifications", "fullscreen", "clipboard-sanitized-write", "pointerLock"]);
  ses.setPermissionRequestHandler((wc, perm, cb, details) => {
    const from = (details && (details.requestingUrl || details.securityOrigin)) || wc.getURL();
    cb(allowed.has(perm) && sameOrigin(from));
  });
  ses.setPermissionCheckHandler((wc, perm, origin) => allowed.has(perm) && sameOrigin(origin || (wc && wc.getURL()) || ""));
  ses.setDevicePermissionHandler(() => false);   // USB/serial/HID: nunca
  // transmitir a tela: a nossa janela de escolha (no macOS 15+ o seletor do próprio sistema)
  ses.setDisplayMediaRequestHandler((req, cb) => {
    if (!sameOrigin(req.securityOrigin || "")) { cb(null); return; }
    pickSource().then(src => cb(src ? { video: src } : null), () => cb(null));
  }, { useSystemPicker: true });
  // downloads: pergunta onde salvar (anexos do chat)
  ses.on("will-download", (_e, item) => { item.setSaveDialogOptions({ title: "Salvar arquivo do VYRON" }); });
}

/** janela de escolha da tela/janela com miniaturas; resolve com a fonte ou null */
async function pickSource() {
  let sources;
  try { sources = await desktopCapturer.getSources({ types: ["screen", "window"], thumbnailSize: { width: 320, height: 180 }, fetchWindowIcons: false }); }
  catch { return null; }   // Linux/Wayland: o portal do sistema já perguntou e a pessoa cancelou
  if (!sources.length) return null;
  if (sources.length === 1) return sources[0];   // Wayland: o portal do sistema já escolheu
  return new Promise(resolve => {
    if (picker) { try { picker.close(); } catch {} }
    picker = new BrowserWindow({
      parent: win, modal: true, width: 760, height: 540, resizable: true, minimizable: false, title: "Compartilhar tela",
      backgroundColor: "#0a0b0e", autoHideMenuBar: true, show: false,
      webPreferences: { preload: path.join(__dirname, "picker-preload.js"), contextIsolation: true, sandbox: true, nodeIntegration: false }
    });
    let done = false;
    const finish = id => { if (done) return; done = true; ipcMain.removeHandler("picker:list"); ipcMain.removeAllListeners("picker:choose"); resolve(sources.find(s => s.id === id) || null); try { picker && picker.close(); } catch {} };
    ipcMain.removeHandler("picker:list");
    ipcMain.handle("picker:list", e => picker && e.sender === picker.webContents
      ? sources.map(s => ({ id: s.id, name: s.name, screen: s.id.startsWith("screen:"), thumb: s.thumbnail.isEmpty() ? "" : s.thumbnail.toDataURL() })) : []);
    ipcMain.removeAllListeners("picker:choose");
    ipcMain.on("picker:choose", (e, id) => { if (picker && e.sender === picker.webContents) finish(typeof id === "string" ? id : null); });
    picker.on("closed", () => { picker = null; finish(null); });
    picker.webContents.on("will-navigate", e => e.preventDefault());
    picker.webContents.setWindowOpenHandler(() => ({ action: "deny" }));
    picker.loadFile(path.join(__dirname, "picker.html"));
    picker.once("ready-to-show", () => picker.show());
  });
}

function createWindow() {
  win = new BrowserWindow({
    width: 1280, height: 820, minWidth: 380, minHeight: 520, show: false, title: "VYRON", backgroundColor: "#0a0b0e",
    icon: isMac ? undefined : path.join(__dirname, "..", "build", "icon.png"),
    autoHideMenuBar: !isMac,
    webPreferences: {
      contextIsolation: true, sandbox: true, nodeIntegration: false, webSecurity: true,
      backgroundThrottling: false,   // a sala de voz continua com a janela minimizada
      spellcheck: true
    }
  });
  const wc = win.webContents;
  wc.setUserAgent(wc.getUserAgent().replace(/Electron\/\S+\s?/, "") + " VYRON-Desktop/" + VERSION);
  // só o VYRON abre na janela; o resto vai para o navegador do sistema
  wc.on("will-navigate", (e, url) => { if (!sameOrigin(url)) { e.preventDefault(); openOutside(url); } });
  wc.on("will-redirect", (e, url) => { if (!sameOrigin(url)) { e.preventDefault(); openOutside(url); } });
  wc.setWindowOpenHandler(({ url }) => { if (sameOrigin(url) && new URL(url).pathname.startsWith("/app")) return { action: "allow" }; openOutside(url); return { action: "deny" }; });
  wc.on("will-attach-webview", e => e.preventDefault());
  wc.on("did-fail-load", (_e, code, desc, url, isMain) => {
    if (!isMain || code === -3) return;   // -3 = cancelado (navegação nova)
    wc.loadFile(path.join(__dirname, "offline.html"), { query: { server: ORIGIN + appPath, why: String(desc || code) } });
  });
  win.once("ready-to-show", () => win.show());
  win.loadURL(ORIGIN + appPath);
}

function buildMenu() {
  const tpl = [
    ...(isMac ? [{ role: "appMenu" }] : []),
    { label: "VYRON", submenu: [
      { label: "Recarregar", accelerator: "CmdOrCtrl+R", click: () => win && win.webContents.reload() },
      { label: "Abrir no navegador", click: () => shell.openExternal(ORIGIN + appPath) },
      { label: "Baixar a versão mais nova", click: () => shell.openExternal(ORIGIN + "/baixar/") },
      { type: "separator" },
      { role: "togglefullscreen", label: "Tela cheia" },
      { role: "resetZoom", label: "Tamanho normal" }, { role: "zoomIn", label: "Aumentar" }, { role: "zoomOut", label: "Diminuir" },
      ...(isMac ? [] : [{ type: "separator" }, { role: "quit", label: "Sair" }])
    ] },
    { role: "editMenu", label: "Editar" },
    ...(isMac ? [{ role: "windowMenu", label: "Janela" }] : [])
  ];
  Menu.setApplicationMenu(Menu.buildFromTemplate(tpl));
}

/** versão nova publicada no servidor? (só avisa; o download é pela página oficial, com o SHA-256 para conferir) */
async function checkUpdate() {
  try {
    const r = await session.defaultSession.fetch(ORIGIN + "/api/download/info", { headers: { "X-Vyron-Version": VERSION + "-desktop" } });
    if (!r.ok) return;
    const d = await r.json();
    const v = d && d.desktop && d.desktop.version;
    if (!v || !newer(v, VERSION)) return;
    const { response } = await dialog.showMessageBox(win, { type: "info", buttons: ["Baixar agora", "Depois"], defaultId: 0, cancelId: 1,
      title: "VYRON", message: "Saiu a versão " + v + " do VYRON.", detail: "Você está com a " + VERSION + ". A página oficial abre no navegador." });
    if (response === 0) shell.openExternal(ORIGIN + "/baixar/");
  } catch {}
}
function newer(a, b) {
  const pa = String(a).split(".").map(n => parseInt(n, 10) || 0), pb = String(b).split(".").map(n => parseInt(n, 10) || 0);
  for (let i = 0; i < 3; i++) { if ((pa[i] || 0) !== (pb[i] || 0)) return (pa[i] || 0) > (pb[i] || 0); }
  return false;
}

app.on("web-contents-created", (_e, contents) => {
  contents.on("will-attach-webview", e => e.preventDefault());
  contents.setWindowOpenHandler(({ url }) => { if (sameOrigin(url) && new URL(url).pathname.startsWith("/app")) return { action: "allow" }; openOutside(url); return { action: "deny" }; });
});
// certificado inválido: nunca abre
app.on("certificate-error", (e, _wc, _url, _err, _cert, cb) => { e.preventDefault(); cb(false); });

app.whenReady().then(async () => {
  harden(session.defaultSession);
  buildMenu();
  if (isMac) {   // macOS: pede microfone e câmera ao sistema antes (senão o pedido da página é negado em silêncio)
    try { await systemPreferences.askForMediaAccess("microphone"); } catch {}
  }
  createWindow();
  setTimeout(checkUpdate, 8000);
  app.on("activate", () => { if (BrowserWindow.getAllWindows().length === 0) createWindow(); else if (win) win.show(); });
});
app.on("window-all-closed", () => { if (!isMac) app.quit(); });

module.exports = { newer };   // (para o teste)
