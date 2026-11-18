#!/bin/bash
# VYRON v7.52 — abre o app FECHADO (force-stop) pelo "Atender" e pelo "tocar" do aviso de chamada e pelo aviso de mensagem,
# como acontece na tela bloqueada. O app não pode fechar. (A v7.42–v7.44 fechava: o Capacitor repassava o pedido dentro do
# super.onCreate, antes do bloqueio do app existir — NullPointerException.) Uso: abrir_frio.sh API
API=$1; PKG=br.com.vyronbr.app; fail=0
run() {
  local nome=$1; shift
  adb shell am force-stop $PKG
  adb logcat -c; adb logcat -b crash -c 2>/dev/null
  adb shell am start -W -n $PKG/.MainActivity "$@" >/dev/null
  sleep 12
  if ! adb shell pidof $PKG >/dev/null || adb logcat -d -b crash | grep -q "$PKG"; then
    echo "::error::Android $API: o app fechou ao abrir pelo \"$nome\" com o app fechado"
    adb logcat -d -b crash | head -40
    fail=1
  else
    echo "::notice::Android $API: abrir pelo \"$nome\" com o app fechado — ok"
  fi
}
run "Atender da chamada" -a $PKG.CALL_ANSWER --el conversationId 999999999 --es callId test-ci --es fromName Teste --es fromUserId 0
run "tocar no aviso de chamada" -a $PKG.CALL_RING --el conversationId 999999999 --es callId test-ci --es fromName Teste --es fromUserId 0
run "aviso de mensagem" -a $PKG.OPEN_ALERT
exit $fail
