"use strict";
const q = new URLSearchParams(location.search);
const server = q.get("server") || "";
document.getElementById("why").textContent = q.get("why") || "";
if (/^https:\/\//.test(server)) document.getElementById("retry").href = server;
setTimeout(() => { if (/^https:\/\//.test(server)) location.href = server; }, 15000);   // tenta de novo sozinho
