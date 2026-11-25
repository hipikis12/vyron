package br.com.vyronbr.app

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.json.JSONObject

/*
 * VYRON v7.67 — configurações nativas: Voz e áudio, Notificações e som, Mensagens e Aparência (antes abriam a versão completa).
 * O que é guardado pela página (sons, vibração, voz nativa, mensagens temporárias, tema, avisos) vai e volta pelo PagePrefs;
 * o resto é do próprio Android (permissões, bateria, tela cheia das chamadas, processamento do microfone da voz nativa).
 */
private val QMuted = Color(0xFF8FA6C4)
private val QGreen = Color(0xFF3DFFA2)
private val QWarn = Color(0xFFFFC857)
private val QCard: Color get() = NTheme.p.panel
private val QAccent: Color get() = NTheme.p.accent

private fun Context.act(): Activity? { var c: Context? = this; while (c is ContextWrapper) { if (c is Activity) return c; c = c.baseContext }; return null }

@Composable private fun Sec(title: String) = Text(title.uppercase(), color = QMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 20.dp, bottom = 6.dp))

@Composable private fun QBox(content: @Composable ColumnScope.() -> Unit) =
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(QCard).padding(14.dp), content = content)

@Composable private fun Toggle(title: String, sub: String?, on: Boolean, enabled: Boolean = true, change: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) {
            Text(title, fontSize = 15.sp)
            if (sub != null) Text(sub, color = QMuted, fontSize = 12.sp)
        }
        Switch(checked = on, onCheckedChange = change, enabled = enabled)
    }
}

/** as preferências da página (pede de novo ao abrir; enquanto não chega, usa as guardadas no celular) */
@Composable private fun pagePrefs(): JSONObject? {
    val ctx = LocalContext.current
    LaunchedEffect(Unit) { PagePrefs.current(ctx); PagePrefs.cmd("get") }
    val st by PagePrefs.state.collectAsState()
    return st
}

/** roda de novo quando a pessoa volta das configurações do Android */
@Composable private fun OnResume(block: () -> Unit) {
    val owner = LocalLifecycleOwner.current
    DisposableEffect(owner) {
        val o = LifecycleEventObserver { _, e -> if (e == Lifecycle.Event.ON_RESUME) block() }
        owner.lifecycle.addObserver(o); onDispose { owner.lifecycle.removeObserver(o) }
    }
}

// ── Notificações e som ──
@Composable
fun NotifyPage(vm: NativeVm, openWeb: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val pp = pagePrefs()
    var waiting by remember { mutableStateOf(false) }
    var calls by remember { mutableStateOf(CallSettings.status(ctx)) }
    OnResume { calls = CallSettings.status(ctx); PagePrefs.cmd("get") }
    LaunchedEffect(pp) { waiting = false }
    val askNotif = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) { waiting = true; PagePrefs.cmd("pushOn", ask = false) } else vm.toast("Sem permissão para avisos. Libere em Configurações › Apps › VYRON › Notificações.")
    }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Sec("Avisos com o app fechado")
        QBox {
            val push = pp?.optJSONObject("push")
            Text("Mensagens diretas, menções, chamadas e salas de voz (conforme o aviso de sala de cada servidor). Com o VYRON aberto na tela, o próprio app avisa.", color = QMuted, fontSize = 13.sp)
            Spacer(Modifier.height(10.dp))
            when {
                pp == null -> LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent)
                push == null || !push.optBoolean("avail") -> Text("Esta versão do app foi gerada sem os avisos. Atualize o app.", color = QWarn, fontSize = 13.sp)
                !push.optBoolean("server") -> Text("Os avisos do app ainda não foram ligados no servidor do VYRON.", color = QMuted, fontSize = 13.sp)
                push.optBoolean("on") -> {
                    Text("✔ Ligados neste celular.", color = QGreen)
                    Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = { scope.launch { try { VyHttp.post(ctx, "/api/push/test"); vm.toast("Teste enviado. Feche o app para ver o aviso.") } catch (e: Exception) { vm.toast(e.message ?: "Não deu para mandar o teste.") } } }) { Text("Mandar um teste") }
                        TextButton(onClick = { waiting = true; PagePrefs.cmd("pushOff") }, enabled = !waiting) { Text("Desligar", color = Color(0xFFFF5A5F)) }
                    }
                }
                else -> Button(onClick = {
                    if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) askNotif.launch(Manifest.permission.POST_NOTIFICATIONS)
                    else { waiting = true; PagePrefs.cmd("pushOn", ask = false) }
                }, enabled = !waiting) { Text(if (waiting) "Ligando…" else "Ligar neste celular") }
            }
            TextButton(onClick = {
                try { ctx.startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, ctx.packageName).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (e: Exception) { }
            }) { Text("Escolher quais tipos tocam (mensagens, chamadas, salas)") }
        }

        Sec("📞 Chamadas com o app fechado e a tela bloqueada")
        QBox {
            val issues = buildList {
                if (!calls.optBoolean("notifications")) add(Triple("notifications", "Os avisos do VYRON estão desligados neste celular.", "Ligar avisos"))
                else if (!calls.optBoolean("callChannel")) add(Triple("channel", "O aviso de \"Chamadas\" está sem som ou escondido.", "Ajustar toque"))
                if (!calls.optBoolean("fullScreen")) add(Triple("fullscreen", "Falta permitir a chamada em tela cheia com a tela bloqueada.", "Permitir"))
                if (!calls.optBoolean("mic")) add(Triple("app", "O microfone não está liberado para o VYRON.", "Liberar"))
                if (!calls.optBoolean("bluetooth")) add(Triple("app", "O fone Bluetooth não está liberado para o VYRON.", "Liberar"))
                if (!calls.optBoolean("battery")) add(Triple("battery", "A economia de bateria pode atrasar ou bloquear as chamadas (escolha VYRON › Não otimizar).", "Liberar"))
            }
            if (issues.isEmpty()) Text("✔ Tudo certo para as chamadas tocarem neste celular.", color = QGreen)
            for ((k, t, b) in issues) Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("⚠️ $t", fontSize = 13.sp, modifier = Modifier.weight(1f))
                TextButton(onClick = { if (!CallSettings.open(ctx.act(), k)) vm.toast("Não consegui abrir esse ajuste. Abra Configurações › Apps › VYRON.") }) { Text(b) }
            }
            if (CallSettings.hasAutostart()) TextButton(onClick = { CallSettings.open(ctx.act(), "autostart") }) { Text("Abrir início automático (${calls.optString("manufacturer")})") }
            OutlinedButton(onClick = {
                scope.launch {
                    try { val r = VyHttp.post(ctx, "/api/calls/test?delay=8") as? JSONObject; vm.toast(if (r?.optBoolean("sent") == true) "📞 Bloqueie a tela agora: o celular vai tocar em 8 segundos." else r?.optString("reason") ?: "Não deu para testar.") }
                    catch (e: Exception) { vm.toast(e.message ?: "Não deu para testar.") }
                }
            }, modifier = Modifier.padding(top = 6.dp)) { Text("Testar chamada") }
        }

        Sec("Com o app aberto")
        QBox {
            if (pp == null) LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent)
            else {
                Toggle("Sons", "Notificação, entrar e sair da sala, aviso de sala. O toque de chamada continua.", pp.optBoolean("sound")) { PagePrefs.cmd("set", "sound", it) }
                if (!pp.isNull("haptics")) Toggle("Vibração leve ao tocar", "Entrar na sala, mutar, enviar, desligar.", pp.optBoolean("haptics")) { PagePrefs.cmd("set", "haptics", it) }
            }
        }
    }
}

// ── Voz e áudio ──
@Composable
fun VoicePage(vm: NativeVm, openWeb: (String) -> Unit) {
    val ctx = LocalContext.current
    val pp = pagePrefs()
    var noise by remember { mutableStateOf(VoicePrefs.noise(ctx)) }
    var echo by remember { mutableStateOf(VoicePrefs.echo(ctx)) }
    var agc by remember { mutableStateOf(VoicePrefs.agc(ctx)) }
    var hpf by remember { mutableStateOf(VoicePrefs.highPass(ctx)) }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        val nv = pp?.optJSONObject("nativeVoice")
        Sec("Voz nativa")
        QBox {
            if (pp == null) LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent)
            else if (nv == null) Text("Esta versão do app não tem a voz nativa. Atualize o app.", color = QMuted, fontSize = 13.sp)
            else {
                Toggle("Microfone e som das salas e chamadas pelo Android", "Menos bateria e som mais estável com a tela desligada e no Bluetooth. Vale a partir da próxima sala.",
                    nv.optBoolean("chosen"), enabled = nv.optBoolean("server")) { PagePrefs.cmd("set", "nativeVoice", it) }
                if (!nv.optBoolean("server")) Text("Ainda desligada pela equipe do VYRON para todos.", color = QMuted, fontSize = 12.sp)
                else if (nv.optBoolean("crashed")) Text("Desligada sozinha neste celular porque o app fechou enquanto ela ligava.", color = QWarn, fontSize = 12.sp)
            }
        }
        Sec("Microfone (voz nativa)")
        QBox {
            Toggle("Tirar barulho de fundo", "Ventilador, rua, teclado.", noise) { noise = it; VoicePrefs.set(ctx, "noise", it) }
            Toggle("Cancelar eco", "Desligue só se usa fone e quer o som mais natural.", echo) { echo = it; VoicePrefs.set(ctx, "echo", it) }
            Toggle("Volume automático da voz", "Iguala quem fala baixo e quem fala alto.", agc) { agc = it; VoicePrefs.set(ctx, "agc", it) }
            Toggle("Cortar ronco grave", "Tira o zumbido de baixa frequência (vento, motor).", hpf) { hpf = it; VoicePrefs.set(ctx, "highPass", it) }
            Text("Vale a partir da próxima vez que entrar numa sala ou chamada.", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 4.dp))
        }
        Sec("Testar o microfone")
        MicTest(vm)
        Text("A saída do som (alto-falante, fone, Bluetooth) fica no botão 🔈 Saída dentro da sala.", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 16.dp))
        TextButton(onClick = { openWeb("#/config/voice") }) { Text("Sensibilidade, aperte-para-falar e IA de ruído (voz pelo navegador) — versão completa") }
    }
}

@Composable
private fun MicTest(vm: NativeVm) {
    val ctx = LocalContext.current
    val rec = remember { VoiceRecorder(ctx.applicationContext) }
    var on by remember { mutableStateOf(false) }
    var lvl by remember { mutableIntStateOf(0) }
    var peak by remember { mutableIntStateOf(0) }
    DisposableEffect(Unit) { onDispose { rec.stop(discard = true) } }
    LaunchedEffect(on) {
        var t = 0
        while (on) { delay(100); val l = rec.sample(); lvl = l; peak = maxOf(peak, l); if (++t >= 100) { rec.stop(discard = true); on = false } }
    }
    val perm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> if (ok) { peak = 0; on = rec.start() } else vm.toast("Sem acesso ao microfone.") }
    QBox {
        Box(Modifier.fillMaxWidth().height(14.dp).clip(RoundedCornerShape(7.dp)).background(Color(0xFF1B3358))) {
            Box(Modifier.fillMaxHeight().fillMaxWidth(lvl / 31f).clip(RoundedCornerShape(7.dp)).background(if (lvl > 26) Color(0xFFFF5A5F) else QGreen))
        }
        Text(when { !on && peak == 0 -> "Toque em Testar e fale normalmente."; on -> "Falando… (para sozinho em 10 s)"; peak < 6 -> "Quase nada chegou: confira se o microfone está liberado e não está tampado."; peak > 27 -> "Está alto demais (pode estourar): afaste um pouco o celular."; else -> "✔ Seu microfone está funcionando." },
            color = QMuted, fontSize = 13.sp, modifier = Modifier.padding(vertical = 8.dp))
        Button(onClick = {
            if (on) { rec.stop(discard = true); on = false }
            else if (ContextCompat.checkSelfPermission(ctx, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) { peak = 0; on = rec.start(); if (!on) vm.toast("Não deu para usar o microfone agora (está numa chamada?).") }
            else perm.launch(Manifest.permission.RECORD_AUDIO)
        }) { Text(if (on) "Parar" else "🎙️ Testar") }
    }
}

// ── Mensagens ──
@Composable
fun MessagesPage(vm: NativeVm) {
    val pp = pagePrefs()
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Sec("Mensagens temporárias")
        Text("As mensagens que VOCÊ mandar a partir de agora somem sozinhas depois do tempo escolhido (para todo mundo). Vale neste celular — nas telas nativas e na versão completa.", color = QMuted, fontSize = 13.sp)
        if (pp == null) LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 10.dp), color = QAccent)
        else for ((key, title) in listOf("expireChannel" to "Em canais de servidores", "expireDm" to "Em mensagens diretas")) {
            Spacer(Modifier.height(12.dp))
            QBox {
                Text(title, fontWeight = FontWeight.SemiBold)
                val cur = pp.optInt(key)
                for ((v, t) in listOf(0 to "Nunca (ficam até alguém apagar)", 60 to "1 hora", 1440 to "1 dia", 10080 to "1 semana"))
                    Row(Modifier.fillMaxWidth().clickable { PagePrefs.cmd("set", key, v) }, verticalAlignment = Alignment.CenterVertically) {
                        RadioButton(selected = cur == v, onClick = { PagePrefs.cmd("set", key, v) }); Text(t)
                    }
            }
        }
        if (pp != null) {
            Sec("Prévia de links")
            QBox { Toggle("Mostrar título, descrição e imagem dos links", "Na versão completa (as telas nativas ainda mostram só o link).", pp.optBoolean("embeds", true)) { PagePrefs.cmd("set", "embeds", it) } }
        }
    }
}

// ── Aparência ──
@Composable
fun LookPage(vm: NativeVm, openWeb: (String) -> Unit) {
    val ctx = LocalContext.current
    val pp = pagePrefs()
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Sec("Tema")
        val bases = pp?.optJSONArray("bases")
        for ((id, p) in NTheme.bases) {
            val info = bases?.let { a -> (0 until a.length()).mapNotNull { a.optJSONObject(it) }.firstOrNull { it.optString("id") == id } }
            val on = NTheme.base == id
            Row(Modifier.fillMaxWidth().padding(vertical = 4.dp).clip(RoundedCornerShape(14.dp)).background(QCard)
                .border(if (on) 2.dp else 0.dp, if (on) p.accent else Color.Transparent, RoundedCornerShape(14.dp)).clickable { NTheme.setBase(ctx, id) }.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Row(horizontalArrangement = Arrangement.spacedBy(3.dp)) { for (c in listOf(p.rail, p.bg, p.input, p.accent, p.accent2)) Box(Modifier.size(18.dp).clip(CircleShape).background(c)) }
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    Text(NTheme.names[id] ?: id, fontWeight = FontWeight.SemiBold)
                    info?.optString("sub")?.takeIf { it.isNotEmpty() }?.let { Text(it, color = QMuted, fontSize = 12.sp) }
                }
                if (on) Text("✓", color = p.accent, fontSize = 20.sp, fontWeight = FontWeight.Bold)
            }
        }
        Text("Vale aqui e na versão completa deste celular. O tema claro (Superfície) por enquanto só na versão completa.", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 4.dp))
        Sec("Tamanho do texto")
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            for ((f, t) in listOf(0.9f to "Pequeno", 1f to "Normal", 1.15f to "Grande", 1.3f to "Enorme"))
                FilterChip(selected = NTheme.fontScale == f, onClick = { NTheme.setFont(ctx, f) }, label = { Text(t) })
        }
        Sec("Conversas")
        QBox { Toggle("Mensagens compactas", "Fotos menores e menos espaço entre as mensagens — cabe mais na tela.", NTheme.compact) { NTheme.setCompact(ctx, it) } }
        Sec("Prévia")
        QBox {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(if (NTheme.compact) 32.dp else 40.dp).clip(CircleShape).background(NTheme.p.accent2))
                Column(Modifier.padding(start = 10.dp)) {
                    Text("Ana", fontWeight = FontWeight.SemiBold, color = NTheme.p.accent)
                    Text("Assim fica o texto das conversas 👋", fontSize = 15.sp)
                }
            }
        }
        TextButton(onClick = { openWeb("#/config/look") }, modifier = Modifier.padding(top = 12.dp)) { Text("💎 Visual personalizado (Premium) — versão completa") }
    }
}
