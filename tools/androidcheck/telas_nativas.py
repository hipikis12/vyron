#!/usr/bin/env python3
"""VYRON v7.73 — no emulador (sem conta), confere as telas nativas novas do login:
"Criar conta" abre o cadastro NATIVO (não a página) e "Esqueci a senha" abre a tela nativa de recuperar a senha;
voltar não fecha o app. Usa só adb + uiautomator (sem servidor: nada é enviado).
Uso: telas_nativas.py API"""
import re, subprocess, sys, time

API = sys.argv[1] if len(sys.argv) > 1 else "?"
PKG = "br.com.vyronbr.app"
fails = []

def adb(*a, check=False):
    return subprocess.run(["adb", *a], capture_output=True, text=True, timeout=60).stdout

def dump():
    for _ in range(4):
        adb("shell", "uiautomator", "dump", "/sdcard/ui.xml")
        x = adb("shell", "cat", "/sdcard/ui.xml")
        if "<hierarchy" in x: return x
        time.sleep(1.5)
    return ""

def tap(text):
    x = dump()
    m = re.search(r'text="' + re.escape(text) + r'"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', x)
    if not m:
        print(f"::error::Android {API}: não achei \"{text}\" na tela"); print(" | ".join(re.findall(r'text="([^"]+)"', x)[:25])); return False
    a, b, c, d = map(int, m.groups())
    adb("shell", "input", "tap", str((a + c) // 2), str((b + d) // 2)); time.sleep(2.5); return True

def alive():
    return bool(adb("shell", "pidof", PKG).strip())

def check(cond, msg):
    print(("::notice::" if cond else "::error::") + f"Android {API}: " + msg)
    if not cond: fails.append(msg)

# 1) Criar conta → cadastro nativo
if tap("Criar conta"):
    x = dump()
    check("Criar uma conta" in x and "Leva menos de um minuto." in x, "\"Criar conta\" abre o cadastro nativo")
    check("HomeActivity" in adb("shell", "dumpsys", "activity", "top"), "o cadastro fica nas telas nativas (não pulou para a página)")
    adb("shell", "input", "keyevent", "KEYCODE_BACK"); time.sleep(2.5)
    check("Usuário ou e-mail" in dump(), "voltar (botão do Android) do cadastro mostra o login")
else:
    fails.append("sem botão Criar conta")
# 2) Esqueci a senha → tela nativa
if tap("Esqueci a senha"):
    x = dump()
    check("Enviar o link" in x and "Esqueci a senha" in x, "\"Esqueci a senha\" abre a tela nativa")
    adb("shell", "input", "keyevent", "KEYCODE_BACK"); time.sleep(2.5)
    check("Usuário ou e-mail" in dump(), "voltar da recuperação mostra o login")
else:
    fails.append("sem botão Esqueci a senha")
check(alive(), "o app continua aberto depois das telas novas")
crash = adb("logcat", "-d", "-b", "crash")
check(PKG not in crash, "nenhum fechamento do app nas telas novas")
if fails: sys.exit(1)
