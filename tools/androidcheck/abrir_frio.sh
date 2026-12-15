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

# v7.54: o VYRON aparece no "Compartilhar" (foto, vários arquivos, texto) e receber algo com o app fechado não derruba
for t in image/jpeg video/mp4 application/pdf text/plain; do
  if adb shell cmd package query-activities -a android.intent.action.SEND -t $t 2>/dev/null | grep -q "$PKG.ShareActivity\|$PKG/.ShareActivity"; then
    echo "::notice::Android $API: VYRON no Compartilhar ($t) — ok"
  else
    echo "::error::Android $API: o VYRON não aparece no Compartilhar para $t"; fail=1
  fi
done
if ! adb shell cmd package query-activities -a android.intent.action.SEND_MULTIPLE -t "image/*" 2>/dev/null | grep -q "ShareActivity"; then
  echo "::error::Android $API: o VYRON não aparece no Compartilhar de várias fotos"; fail=1
fi
share() {
  local nome=$1; shift
  adb shell am force-stop $PKG
  adb logcat -c; adb logcat -b crash -c 2>/dev/null
  adb shell am start -W -n $PKG/.ShareActivity "$@" >/dev/null
  sleep 12
  if ! adb shell pidof $PKG >/dev/null || adb logcat -d -b crash | grep -q "$PKG"; then
    echo "::error::Android $API: o app fechou ao receber \"$nome\" pelo Compartilhar"
    adb logcat -d -b crash | head -40
    fail=1
  else
    echo "::notice::Android $API: receber \"$nome\" pelo Compartilhar com o app fechado — ok"
  fi
}
share "um link" -a android.intent.action.SEND -t text/plain --es android.intent.extra.TEXT "https://vyronbr.com.br"
# file:// é recusado (um app malicioso não faz o VYRON enviar arquivos internos dele) — e não derruba nada
share "um arquivo file:// (recusado)" -a android.intent.action.SEND -t image/jpeg --eu android.intent.extra.STREAM file:///data/data/$PKG/shared_prefs/x.xml
exit $fail
