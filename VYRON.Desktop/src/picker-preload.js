// VYRON v7.09 — a janela de escolha da tela só pode pedir a lista e devolver a escolha (nada mais do computador).
"use strict";
const { contextBridge, ipcRenderer } = require("electron");
contextBridge.exposeInMainWorld("vyPicker", Object.freeze({
  list: () => ipcRenderer.invoke("picker:list"),
  choose: id => ipcRenderer.send("picker:choose", typeof id === "string" ? id : null)
}));
