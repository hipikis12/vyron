package br.com.vyronbr.app

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject

/*
 * VYRON v7.70 — gerenciar o servidor nas telas nativas: convidar (com prazo e limite de usos), canais e salas (criar,
 * renomear, excluir), membros (cargo base, silenciar, expulsar, banir) e o nome do servidor. Quem decide o que cada um pode é
 * o SERVIDOR (o app só esconde o que a pessoa não pode); cargos personalizados, emojis, filtro, denúncias e auditoria seguem
 * na versão completa.
 */
private val MMuted = Color(0xFF8FA6C4)
private val MRed = Color(0xFFFF5A5F)
private val MBg: Color get() = NTheme.p.bg
private val MCard: Color get() = NTheme.p.panel
private val MAccent: Color get() = NTheme.p.accent

private object P { const val CHANNELS = 1L; const val KICK = 4L; const val BAN = 8L; const val ROLES = 32L; const val SERVER = 64L }
private fun rank(r: String) = when (r) { "Owner" -> 4; "Admin" -> 3; "Moderator" -> 2; else -> 1 }
private fun roleName(r: String) = when (r) { "Owner" -> "👑 Dono"; "Admin" -> "🛡️ Admin"; "Moderator" -> "🔧 Moderador"; else -> "Membro" }

private data class MM(val uid: Int, val name: String, val username: String, val avatar: String, val role: String, val status: String, val perms: Long)

@Composable
fun ManageServerScreen(vm: NativeVm, openWeb: (String) -> Unit, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val srv = vm.server ?: run { close(); return }
    var page by remember { mutableStateOf("") }
    var members by remember { mutableStateOf<List<MM>?>(null) }
    var err by remember { mutableStateOf("") }
    suspend fun loadMembers() {
        try {
            val a = VyHttp.arr(ctx, "/api/servers/${srv.id}/members")
            members = (0 until a.length()).mapNotNull { i -> a.optJSONObject(i)?.let { o ->
                MM(o.optInt("userId"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, NJson.str(o, "username"), NJson.str(o, "avatarUrl"), NJson.str(o, "role"), NJson.str(o, "status"), o.optLong("permissions"))
            } }
        } catch (e: Exception) { err = e.message ?: "Não deu para carregar." }
    }
    LaunchedEffect(srv.id) { loadMembers() }
    val me = members?.firstOrNull { it.uid == vm.me?.id }
    val perms = me?.perms ?: 0L
    fun can(p: Long) = me != null && (me.role == "Owner" || me.role == "Admin" || perms and p != 0L)
    Dialog(onDismissRequest = close, properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        BackHandler { if (page.isNotEmpty()) page = "" else close() }
        CompositionLocalProvider(LocalContentColor provides Color.White) {
            Column(Modifier.fillMaxSize().background(MBg).statusBarsPadding().navigationBarsPadding().imePadding()) {
                Row(Modifier.fillMaxWidth().padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = { if (page.isNotEmpty()) page = "" else close() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Voltar") }
                    Column(Modifier.weight(1f)) {
                        Text(when (page) { "invite" -> "Convidar"; "channels" -> "Canais e salas"; "members" -> "Membros"; "overview" -> "Nome e ícone"; "roles" -> "Cargos"; "emojis" -> "Emojis"
                            "alerts" -> "Avisos e arquivos"; "audit" -> "Registro de auditoria"; "delete" -> "Excluir servidor"; else -> srv.name },
                            fontWeight = FontWeight.Bold, fontSize = 19.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        if (page.isEmpty() && me != null) Text("Você: " + roleName(me.role), color = MMuted, fontSize = 12.sp)
                    }
                }
                when (page) {
                    "invite" -> InvitePage(vm, srv.id)
                    "channels" -> ChannelsPage(vm, srv.id)
                    "members" -> MembersPage(vm, srv.id, members, me, ::can) { scope.launch { loadMembers() } }
                    "overview" -> OverviewPage(vm, srv.id, srv.name)
                    "roles" -> RolesPage(vm, srv.id, can(P.ROLES), me != null && rank(me.role) >= 3)   // v7.74
                    "emojis" -> EmojisPage(vm, srv.id, can(P.SERVER))
                    "alerts" -> AlertsPage(vm, srv.id, can(P.SERVER))
                    "audit" -> AuditPage(srv.id)
                    "delete" -> DeleteServerPage(vm, srv.id, srv.name) { close() }
                    else -> Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp)) {
                        if (err.isNotEmpty()) Text(err, color = MRed, modifier = Modifier.padding(8.dp))
                        if (members == null && err.isEmpty()) LinearProgressIndicator(Modifier.fillMaxWidth(), color = MAccent)
                        MItem("✉️", "Convidar pessoas", "Código e link, com prazo e limite de usos") { page = "invite" }
                        if (can(P.CHANNELS)) MItem("#", "Canais e salas", "Criar, renomear e excluir") { page = "channels" }
                        if (can(P.KICK) || can(P.BAN) || can(P.ROLES)) MItem("👥", "Membros", "Cargo base, silenciar, expulsar e banir") { page = "members" }
                        if (can(P.SERVER)) MItem("✏️", "Nome e ícone", null) { page = "overview" }
                        MItem("🎖️", "Cargos", "Cor, permissões e ordem") { page = "roles" }   // v7.74
                        MItem("😀", "Emojis", "Emojis do servidor (:nome:)") { page = "emojis" }
                        MItem("🔔", "Avisos e arquivos", "Aviso de sala de voz e prazo dos arquivos") { page = "alerts" }
                        if (me != null && (rank(me.role) >= 2 || can(P.SERVER) || can(P.KICK) || can(P.BAN) || can(P.ROLES))) MItem("📜", "Registro de auditoria", null) { page = "audit" }
                        if (me?.role == "Owner") MItem("🗑️", "Excluir servidor", null) { page = "delete" }
                        Text("NA VERSÃO COMPLETA", color = MMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 6.dp, top = 20.dp, bottom = 6.dp))
                        MItem("🌐", "Filtro de palavras, denúncias, punições e loja do servidor", null) { close(); openWeb("#/s/${srv.id}") }
                        if (me != null && me.role != "Owner") {
                            var leave by remember { mutableStateOf(false) }
                            Text("Sair do servidor", color = MRed, fontWeight = FontWeight.SemiBold, modifier = Modifier.fillMaxWidth().padding(top = 18.dp).clip(RoundedCornerShape(12.dp)).background(MCard).clickable { leave = true }.padding(16.dp))
                            if (leave) AlertDialog(onDismissRequest = { leave = false }, title = { Text("Sair de ${srv.name}?") }, text = { Text("Você só volta com um convite.") },
                                confirmButton = { TextButton(onClick = { leave = false; scope.launch { try { VyHttp.post(ctx, "/api/servers/${srv.id}/leave"); close(); vm.toast("Você saiu do servidor."); vm.reloadServers() } catch (e: Exception) { vm.toast(e.message ?: "Não deu para sair.") } } }) { Text("Sair", color = MRed) } },
                                dismissButton = { TextButton(onClick = { leave = false }) { Text("Cancelar") } })
                        }
                    }
                }
            }
        }
    }
}

@Composable private fun MItem(icon: String, title: String, sub: String?, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 3.dp).clip(RoundedCornerShape(12.dp)).background(MCard).clickable(onClick = onClick).padding(horizontal = 14.dp, vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(icon, fontSize = 20.sp, modifier = Modifier.width(36.dp))
        Column(Modifier.weight(1f)) { Text(title, fontWeight = FontWeight.SemiBold); if (sub != null) Text(sub, color = MMuted, fontSize = 12.sp) }
        Text("›", color = MMuted, fontSize = 22.sp)
    }
}

// ── convidar ──
@Composable
private fun InvitePage(vm: NativeVm, sid: Int) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var hours by remember { mutableIntStateOf(24) }
    var uses by remember { mutableIntStateOf(0) }
    var code by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    val link = code.takeIf { it.isNotEmpty() }?.let { (VyHttp.origin(ctx) ?: "") + "/app/#/entrar/" + it } ?: ""
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Text("Vale por", color = MMuted, fontSize = 13.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) { for ((h, t) in listOf(1 to "1 hora", 24 to "1 dia", 168 to "7 dias", 0 to "Sempre")) FilterChip(selected = hours == h, onClick = { hours = h; code = "" }, label = { Text(t) }) }
        Text("Quantas pessoas podem usar", color = MMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) { for ((u, t) in listOf(0 to "Sem limite", 1 to "1", 5 to "5", 25 to "25")) FilterChip(selected = uses == u, onClick = { uses = u; code = "" }, label = { Text(t) }) }
        Spacer(Modifier.height(14.dp))
        if (code.isEmpty()) Button(onClick = {
            busy = true
            scope.launch {
                try { val o = VyHttp.post(ctx, "/api/servers/$sid/invites", JSONObject().put("expiresInHours", hours).put("maxUses", uses)) as? JSONObject; code = o?.optString("code") ?: "" }
                catch (e: Exception) { vm.toast(e.message ?: "Não deu para criar o convite.") } finally { busy = false }
            }
        }, enabled = !busy) { Text(if (busy) "Criando…" else "Criar convite") }
        else {
            Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(MCard).padding(16.dp)) {
                Text("Código", color = MMuted, fontSize = 12.sp)
                Text(code, fontSize = 26.sp, fontWeight = FontWeight.Bold, fontFamily = FontFamily.Monospace, color = MAccent)
                Text(link, color = MMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 6.dp))
                Row(Modifier.padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(onClick = {
                        try { ctx.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, "Entra no meu servidor no VYRON: $link (código $code)"), "Mandar convite").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (e: Exception) { }
                    }) { Text("Compartilhar") }
                    OutlinedButton(onClick = { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("VYRON", link)); vm.toast("Link copiado.") }) { Text("Copiar link") }
                }
            }
            TextButton(onClick = { code = "" }) { Text("Criar outro") }
        }
    }
}

// ── canais ──
@Composable
private fun ChannelsPage(vm: NativeVm, sid: Int) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var edit by remember { mutableStateOf<NChan?>(null) }
    var creating by remember { mutableStateOf(false) }
    var del by remember { mutableStateOf<NChan?>(null) }
    val list = vm.channels.filter { it.serverId == sid }.sortedWith(compareBy({ it.cat ?: -1 }, { it.pos }))
    LazyColumn(Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        item { Button(onClick = { creating = true }, modifier = Modifier.padding(vertical = 10.dp)) { Text("＋ Novo canal ou sala") } }
        items(list, key = { it.id }) { c ->
            Row(Modifier.fillMaxWidth().padding(vertical = 2.dp).clip(RoundedCornerShape(10.dp)).background(MCard).padding(start = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                Text((if (c.type == "Voice") "🔊 " else "# ") + c.name + (if (c.private) "  🔒" else ""), modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                TextButton(onClick = { edit = c }) { Text("Renomear") }
                TextButton(onClick = { del = c }) { Text("Excluir", color = MRed) }
            }
        }
    }
    if (creating) {
        var name by remember { mutableStateOf("") }
        var voice by remember { mutableStateOf(false) }
        var priv by remember { mutableStateOf(false) }
        AlertDialog(onDismissRequest = { creating = false }, title = { Text("Novo canal") },
            text = { Column {
                OutlinedTextField(name, { name = it.take(100) }, label = { Text("Nome") }, singleLine = true)
                Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilterChip(selected = !voice, onClick = { voice = false }, label = { Text("# Texto") }); FilterChip(selected = voice, onClick = { voice = true }, label = { Text("🔊 Sala de voz") })
                }
                Row(verticalAlignment = Alignment.CenterVertically) { Checkbox(priv, { priv = it }); Text("Privado (só quem for liberado)") }
            } },
            confirmButton = { TextButton(onClick = {
                val n = name.trim(); if (n.isEmpty()) return@TextButton
                creating = false
                scope.launch { try { VyHttp.post(ctx, "/api/servers/$sid/channels", JSONObject().put("name", n).put("type", if (voice) "Voice" else "Text").put("isPrivate", priv)); vm.reloadChannels(); vm.toast("Canal criado.") } catch (e: Exception) { vm.toast(e.message ?: "Não deu para criar.") } }
            }) { Text("Criar") } }, dismissButton = { TextButton(onClick = { creating = false }) { Text("Cancelar") } })
    }
    edit?.let { c ->
        var name by remember(c.id) { mutableStateOf(c.name) }
        AlertDialog(onDismissRequest = { edit = null }, title = { Text("Renomear") }, text = { OutlinedTextField(name, { name = it.take(100) }, singleLine = true) },
            confirmButton = { TextButton(onClick = {
                val n = name.trim(); edit = null; if (n.isEmpty() || n == c.name) return@TextButton
                scope.launch { try { VyHttp.call(ctx, "PATCH", "/api/servers/$sid/channels/${c.id}", JSONObject().put("name", n)); vm.reloadChannels() } catch (e: Exception) { vm.toast(e.message ?: "Não deu para renomear.") } }
            }) { Text("Salvar") } }, dismissButton = { TextButton(onClick = { edit = null }) { Text("Cancelar") } })
    }
    del?.let { c ->
        AlertDialog(onDismissRequest = { del = null }, title = { Text("Excluir " + (if (c.type == "Voice") "a sala " else "#") + c.name + "?") },
            text = { Text("As mensagens e arquivos dele serão apagados. Não dá para desfazer.") },
            confirmButton = { TextButton(onClick = { del = null; scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/servers/$sid/channels/${c.id}"); vm.reloadChannels(); vm.toast("Excluído.") } catch (e: Exception) { vm.toast(e.message ?: "Não deu para excluir.") } } }) { Text("Excluir", color = MRed) } },
            dismissButton = { TextButton(onClick = { del = null }) { Text("Cancelar") } })
    }
}

// ── membros ──
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun MembersPage(vm: NativeVm, sid: Int, members: List<MM>?, me: MM?, can: (Long) -> Boolean, reload: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var q by remember { mutableStateOf("") }
    var sel by remember { mutableStateOf<MM?>(null) }
    var ask by remember { mutableStateOf("") }   // "role" | "timeout" | "kick" | "ban"
    Column(Modifier.fillMaxSize()) {
        OutlinedTextField(q, { q = it }, Modifier.fillMaxWidth().padding(horizontal = 12.dp), singleLine = true, placeholder = { Text("Procurar pessoa") })
        val l = members ?: emptyList()
        val f = q.trim().lowercase()
        LazyColumn(Modifier.fillMaxSize()) {
            items(l.filter { f.isEmpty() || it.name.lowercase().contains(f) || it.username.lowercase().contains(f) }.sortedWith(compareBy({ -rank(it.role) }, { it.name.lowercase() })), key = { it.uid }) { m ->
                Row(Modifier.fillMaxWidth().clickable { sel = m }.padding(horizontal = 16.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    SAvatar(m.uid, m.name, m.avatar, 38)
                    Column(Modifier.weight(1f).padding(start = 12.dp)) { Text(m.name, fontWeight = FontWeight.SemiBold, maxLines = 1); Text("@" + m.username, color = MMuted, fontSize = 12.sp) }
                    Text(roleName(m.role), color = if (m.role == "Member") MMuted else MAccent, fontSize = 12.sp)
                }
            }
        }
    }
    sel?.let { m ->
        val mine = me != null && m.uid == me.uid
        val above = me != null && !mine && rank(me.role) > rank(m.role)
        ModalBottomSheet(onDismissRequest = { sel = null }, containerColor = MCard) {
            Column(Modifier.fillMaxWidth().padding(bottom = 24.dp).navigationBarsPadding()) {
                Row(Modifier.padding(horizontal = 20.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    SAvatar(m.uid, m.name, m.avatar, 48)
                    Column(Modifier.padding(start = 12.dp)) { Text(m.name, fontWeight = FontWeight.Bold, fontSize = 18.sp); Text("@" + m.username + " • " + roleName(m.role), color = MMuted, fontSize = 13.sp) }
                }
                @Composable fun Act(t: String, red: Boolean = false, go: () -> Unit) = Text(t, color = if (red) MRed else Color.White, fontSize = 16.sp, modifier = Modifier.fillMaxWidth().clickable(onClick = go).padding(horizontal = 24.dp, vertical = 14.dp))
                Act("👤  Ver perfil") { sel = null; vm.profileUid = m.uid }
                if (!mine) Act("💬  Mensagem") { sel = null; vm.dmWith(m.uid) }
                if (above && can(P.ROLES)) Act("🎖️  Cargo base") { ask = "role" }
                if ((above || mine) && can(P.ROLES)) Act("🏷️  Cargos personalizados") { ask = "roles" }   // v7.74
                if (above && can(P.KICK)) Act("⏱  Silenciar") { ask = "timeout" }
                if (above && can(P.KICK)) Act("🚪  Expulsar", red = true) { ask = "kick" }
                if (above && can(P.BAN)) Act("⛔  Banir", red = true) { ask = "ban" }
                if (!mine && !above) Text("Você só pode moderar quem tem cargo abaixo do seu.", color = MMuted, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 24.dp, vertical = 8.dp))
            }
        }
        fun done(msg: String) { ask = ""; sel = null; vm.toast(msg); reload() }
        fun fail(e: Exception) { vm.toast(e.message ?: "Não deu.") }
        when (ask) {
            "role" -> {
                var r by remember { mutableStateOf(m.role) }
                AlertDialog(onDismissRequest = { ask = "" }, title = { Text("Cargo base de ${m.name}") }, text = { Column {
                    for ((v, t) in listOfNotNull("Member" to "Membro — só as permissões dos cargos personalizados", "Moderator" to "Moderador — mensagens, expulsar, banir e moderar voz", if (me?.role == "Owner") "Admin" to "Admin — todas as permissões, abaixo só do dono" else null))
                        Row(Modifier.fillMaxWidth().clickable { r = v }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) { RadioButton(r == v, { r = v }); Text(t, fontSize = 14.sp) }
                } }, confirmButton = { TextButton(onClick = { scope.launch { try { VyHttp.call(ctx, "PATCH", "/api/servers/$sid/members/${m.uid}/role", JSONObject().put("role", r)); done("Cargo alterado.") } catch (e: Exception) { fail(e) } } }) { Text("Salvar") } },
                    dismissButton = { TextButton(onClick = { ask = "" }) { Text("Cancelar") } })
            }
            "timeout" -> {
                var mins by remember { mutableIntStateOf(60) }
                var why by remember { mutableStateOf("") }
                AlertDialog(onDismissRequest = { ask = "" }, title = { Text("Silenciar ${m.name}") }, text = { Column {
                    Text("Enquanto estiver silenciado, lê os canais mas não escreve, não reage, não envia arquivos e não entra na voz deste servidor.", color = MMuted, fontSize = 13.sp)
                    Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) { for ((v, t) in listOf(10 to "10 min", 60 to "1 h", 1440 to "1 dia", 10080 to "7 dias")) FilterChip(selected = mins == v, onClick = { mins = v }, label = { Text(t, fontSize = 12.sp) }) }
                    OutlinedTextField(why, { why = it.take(300) }, label = { Text("Motivo (a pessoa vê)") })
                } }, confirmButton = { TextButton(onClick = { scope.launch { try { VyHttp.post(ctx, "/api/servers/$sid/members/${m.uid}/timeout", JSONObject().put("minutes", mins).put("reason", why.trim())); done("Silenciado.") } catch (e: Exception) { fail(e) } } }) { Text("Silenciar", color = MRed) } },
                    dismissButton = { TextButton(onClick = { ask = "" }) { Text("Cancelar") } })
            }
            "roles" -> MemberRolesDialog(vm, sid, m.uid, m.name) { ask = ""; sel = null; reload() }
            "kick" -> AlertDialog(onDismissRequest = { ask = "" }, title = { Text("Expulsar ${m.name}?") }, text = { Text("@${m.username} sai do servidor e pode voltar com um convite.") },
                confirmButton = { TextButton(onClick = { scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/servers/$sid/members/${m.uid}"); done("Expulso.") } catch (e: Exception) { fail(e) } } }) { Text("Expulsar", color = MRed) } },
                dismissButton = { TextButton(onClick = { ask = "" }) { Text("Cancelar") } })
            "ban" -> {
                var why by remember { mutableStateOf("") }
                AlertDialog(onDismissRequest = { ask = "" }, title = { Text("Banir ${m.name}?") }, text = { Column {
                    Text("@${m.username} sai do servidor e não consegue voltar com convites.", fontSize = 14.sp)
                    OutlinedTextField(why, { why = it.take(200) }, label = { Text("Motivo (fica na auditoria)") })
                } }, confirmButton = { TextButton(onClick = { scope.launch { try { VyHttp.post(ctx, "/api/servers/$sid/bans/${m.uid}", JSONObject().put("reason", why.trim())); done("Banido.") } catch (e: Exception) { fail(e) } } }) { Text("Banir", color = MRed) } },
                    dismissButton = { TextButton(onClick = { ask = "" }) { Text("Cancelar") } })
            }
        }
    }
}

// ── nome do servidor ──
@Composable
private fun OverviewPage(vm: NativeVm, sid: Int, current: String) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var name by remember { mutableStateOf(current) }
    var busy by remember { mutableStateOf(false) }
    Column(Modifier.fillMaxSize().padding(16.dp)) {
        OutlinedTextField(name, { name = it.take(100) }, Modifier.fillMaxWidth(), label = { Text("Nome do servidor") }, singleLine = true)
        Button(onClick = {
            busy = true
            scope.launch { try { VyHttp.call(ctx, "PATCH", "/api/servers/$sid", JSONObject().put("name", name.trim())); vm.toast("Nome salvo."); vm.reloadServers() } catch (e: Exception) { vm.toast(e.message ?: "Não deu para salvar.") } finally { busy = false } }
        }, enabled = !busy && name.isNotBlank() && name.trim() != current, modifier = Modifier.padding(top = 12.dp)) { Text("Salvar") }
        ServerIconRow(vm, sid)   // v7.74
    }
}
