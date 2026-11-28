package br.com.vyronbr.app

import android.content.Context
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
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
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject

/*
 * VYRON v7.74 — mais da administração do servidor nas telas nativas (antes: "na versão completa"):
 * cargos (criar, editar cor/permissões, ordem, excluir) e dar cargos a membros, emojis do servidor, ícone, avisos de sala
 * de voz e prazo dos arquivos, registro de auditoria e excluir o servidor (dono). O servidor confere tudo de novo.
 */

private val QMuted = Color(0xFF8FA6C4)
private val QRed = Color(0xFFFF5A5F)
private val QCard: Color get() = NTheme.p.panel
private val QAccent: Color get() = NTheme.p.accent

object QP { const val CHANNELS = 1L; const val MESSAGES = 2L; const val KICK = 4L; const val BAN = 8L; const val VOICE = 16L; const val ROLES = 32L; const val SERVER = 64L; const val TV = 128L }
private val PERM_INFO = listOf(
    QP.SERVER to ("Gerenciar servidor" to "Nome, ícone, sala Ausente e emojis."),
    QP.ROLES to ("Gerenciar cargos" to "Criar/editar cargos abaixo do seu e dar ou tirar esses cargos."),
    QP.CHANNELS to ("Gerenciar canais" to "Criar, renomear, excluir canais e categorias; integrações."),
    QP.MESSAGES to ("Gerenciar mensagens" to "Apagar mensagens de outras pessoas, fixar e marcar todos com @all."),
    QP.KICK to ("Expulsar membros" to "Tirar pessoas do servidor (podem voltar com convite)."),
    QP.BAN to ("Banir membros" to "Tirar e impedir a volta com convites."),
    QP.VOICE to ("Moderar voz" to "Silenciar, ensurdecer e desconectar nas salas de voz."),
    QP.TV to ("Usar a TV" to "Escolher canais, filmes e séries no canal de TV e transmitir na sala de voz."))
private val COLORS = listOf("", "#E5222E", "#F59F00", "#FAB005", "#40C057", "#12B886", "#22E4D6", "#339AF0", "#5C7CFA", "#845EF7", "#E64980", "#868E96")

private fun col(s: String): Color = try { Color(android.graphics.Color.parseColor(s)) } catch (e: Exception) { QMuted }

/** envia uma imagem do celular (ícone ou emoji): reduz se for grande (PNG/JPG), GIF/WEBP vão como estão (animação) */
private suspend fun uploadImage(ctx: Context, path: String, uri: Uri, fields: Map<String, String>, maxBytes: Int, maxSide: Int): JSONObject? = withContext(Dispatchers.IO) {
    val mime = ctx.contentResolver.getType(uri) ?: "image/png"
    var raw = ctx.contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: throw ApiError(0, "A imagem não abriu.")
    var name = "imagem." + when { mime.contains("gif") -> "gif"; mime.contains("webp") -> "webp"; mime.contains("png") -> "png"; else -> "jpg" }
    var type = mime
    if (raw.size > maxBytes && !mime.contains("gif")) {
        val o = android.graphics.BitmapFactory.Options().apply { inJustDecodeBounds = true }
        android.graphics.BitmapFactory.decodeByteArray(raw, 0, raw.size, o)
        var smp = 1; while (maxOf(o.outWidth, o.outHeight) / (smp * 2) >= maxSide) smp *= 2
        val b = android.graphics.BitmapFactory.decodeByteArray(raw, 0, raw.size, android.graphics.BitmapFactory.Options().apply { inSampleSize = smp }) ?: throw ApiError(0, "Esse arquivo não é uma imagem.")
        val k = minOf(1f, maxSide.toFloat() / maxOf(b.width, b.height))
        val s = if (k < 1f) android.graphics.Bitmap.createScaledBitmap(b, (b.width * k).toInt().coerceAtLeast(1), (b.height * k).toInt().coerceAtLeast(1), true) else b
        raw = java.io.ByteArrayOutputStream().also { s.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
        name = "imagem.png"; type = "image/png"
    }
    if (raw.size > maxBytes) throw ApiError(0, "Imagem grande demais (máximo ${maxBytes / 1024} KB).")
    val mb = MultipartBody.Builder().setType(MultipartBody.FORM)
    for ((k, v) in fields) mb.addFormDataPart(k, v)
    mb.addFormDataPart("file", name, raw.toRequestBody(type.toMediaType()))
    VyHttp.client.newCall(Request.Builder().url(VyHttp.url(ctx, path)).post(mb.build()).build()).execute().use { r ->
        val t = r.body?.string() ?: ""
        if (!r.isSuccessful) throw ApiError(r.code, VyHttp.message(r.code, t).ifEmpty { "Não deu para enviar." })
        try { JSONObject(t) } catch (e: Exception) { null }
    }
}

@Composable
private fun ImgUrl(path: String, size: Int) {
    val ctx = LocalContext.current
    val img by produceState<ImageBitmap?>(null, path) { if (path.startsWith("/media/") || path.startsWith("/api/") || path.startsWith("https://")) value = VyImages.load(ctx, path, size * 3) }
    Box(Modifier.size(size.dp).clip(RoundedCornerShape(8.dp)).background(Color(0x22FFFFFF)), contentAlignment = Alignment.Center) {
        img?.let { Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Fit) }
    }
}

// ── cargos ──
@Composable
fun RolesPage(vm: NativeVm, sid: Int, canEdit: Boolean, isAdmin: Boolean) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var list by remember { mutableStateOf<List<JSONObject>?>(null) }
    var err by remember { mutableStateOf("") }
    var rev by remember { mutableIntStateOf(0) }
    var edit by remember { mutableStateOf<JSONObject?>(null) }
    var creating by remember { mutableStateOf(false) }
    var del by remember { mutableStateOf<JSONObject?>(null) }
    LaunchedEffect(rev) { try { val a = VyHttp.arr(ctx, "/api/servers/$sid/roles"); list = (0 until a.length()).mapNotNull { a.optJSONObject(it) } } catch (e: Exception) { err = e.message ?: "Não deu." } }
    fun go(block: suspend () -> Unit) { scope.launch { try { block(); rev++ } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") } } }
    Column(Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Text("Cargos dão cor ao nome e permissões extras. Os de cima mandam nos de baixo.", color = QMuted, fontSize = 13.sp, modifier = Modifier.padding(4.dp))
        if (canEdit) Button(onClick = { creating = true }, modifier = Modifier.padding(4.dp)) { Text("＋ Criar cargo") }
        val l = list
        if (l == null) { if (err.isNotEmpty()) Text(err, color = QRed) else LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent); return@Column }
        if (l.isEmpty()) Text("Nenhum cargo personalizado ainda.", color = QMuted, modifier = Modifier.padding(8.dp))
        LazyColumn(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            items(l, key = { it.optInt("id") }) { r ->
                val i = l.indexOf(r); val c = r.optString("color")
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(QCard).padding(horizontal = 12.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.size(14.dp).clip(CircleShape).background(if (c.isEmpty()) QMuted else col(c)))
                    Column(Modifier.weight(1f).padding(start = 10.dp)) {
                        Text(r.optString("name"), fontWeight = FontWeight.SemiBold, color = if (c.isEmpty()) Color.White else col(c))
                        Text("${r.optInt("members")} " + (if (r.optInt("members") == 1) "membro" else "membros") + (if (r.optBoolean("hoist")) " • aparece separado" else ""), color = QMuted, fontSize = 12.sp)
                    }
                    if (isAdmin) {
                        TextButton(enabled = i > 0, onClick = { go { val ids = l.map { it.optInt("id") }.toMutableList(); java.util.Collections.swap(ids, i, i - 1); VyHttp.call(ctx, "PUT", "/api/servers/$sid/roles/order", JSONObject().put("roleIds", JSONArray(ids))) } }) { Text("▲") }
                        TextButton(enabled = i < l.size - 1, onClick = { go { val ids = l.map { it.optInt("id") }.toMutableList(); java.util.Collections.swap(ids, i, i + 1); VyHttp.call(ctx, "PUT", "/api/servers/$sid/roles/order", JSONObject().put("roleIds", JSONArray(ids))) } }) { Text("▼") }
                    }
                    if (canEdit) { TextButton(onClick = { edit = r }) { Text("Editar") }; TextButton(onClick = { del = r }) { Text("✕", color = QRed) } }
                }
            }
        }
    }
    if (creating || edit != null) RoleEditor(edit, close = { creating = false; edit = null }) { body ->
        val r = edit
        go { if (r != null) VyHttp.call(ctx, "PATCH", "/api/servers/$sid/roles/${r.optInt("id")}", body) else VyHttp.post(ctx, "/api/servers/$sid/roles", body); vm.toast("Cargo salvo.") }
        creating = false; edit = null
    }
    del?.let { r -> AlertDialog(onDismissRequest = { del = null }, title = { Text("Excluir cargo") }, text = { Text("Excluir o cargo ${r.optString("name")}? Quem tem o cargo perde as permissões dele.") },
        confirmButton = { TextButton(onClick = { del = null; go { VyHttp.call(ctx, "DELETE", "/api/servers/$sid/roles/${r.optInt("id")}"); vm.toast("Cargo excluído.") } }) { Text("Excluir", color = QRed) } },
        dismissButton = { TextButton(onClick = { del = null }) { Text("Cancelar") } }) }
}

@Composable
private fun RoleEditor(r: JSONObject?, close: () -> Unit, save: (JSONObject) -> Unit) {
    var name by remember { mutableStateOf(r?.optString("name") ?: "novo cargo") }
    var color by remember { mutableStateOf(r?.optString("color") ?: "#E5222E") }
    var hoist by remember { mutableStateOf(r?.optBoolean("hoist") ?: false) }
    var perms by remember { mutableLongStateOf(r?.optLong("permissions") ?: 0L) }
    AlertDialog(onDismissRequest = close, title = { Text(if (r == null) "Criar cargo" else "Editar cargo") }, text = {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            OutlinedTextField(name, { name = it.take(100) }, label = { Text("Nome") }, singleLine = true)
            Text("Cor", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp))
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                for (c in COLORS) Box(Modifier.size(30.dp).clip(CircleShape).background(if (c.isEmpty()) Color(0xFF2B2D31) else col(c))
                    .border(3.dp, if (color.equals(c, true)) Color.White else Color.Transparent, CircleShape).clickable { color = c }, contentAlignment = Alignment.Center) { if (c.isEmpty()) Text("∅", fontSize = 12.sp) }
            }
            Row(Modifier.fillMaxWidth().clickable { hoist = !hoist }.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) { Checkbox(hoist, { hoist = it }); Text("Mostrar separado na lista de membros", fontSize = 14.sp) }
            Text("Permissões", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp))
            for ((v, td) in PERM_INFO) {
                val on = (perms and v) == v
                Row(Modifier.fillMaxWidth().clickable { perms = if (on) perms and v.inv() else perms or v }.padding(vertical = 2.dp), verticalAlignment = Alignment.Top) {
                    Checkbox(on, { perms = if (on) perms and v.inv() else perms or v })
                    Column(Modifier.padding(top = 10.dp)) { Text(td.first, fontWeight = FontWeight.SemiBold, fontSize = 14.sp); Text(td.second, color = QMuted, fontSize = 12.sp) }
                }
            }
        }
    }, confirmButton = { Button(onClick = { save(JSONObject().put("name", name.trim().ifEmpty { "novo cargo" }).put("color", color.uppercase()).put("hoist", hoist).put("permissions", perms)) }) { Text("Salvar") } },
        dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

/** dar ou tirar cargos personalizados de um membro */
@Composable
fun MemberRolesDialog(vm: NativeVm, sid: Int, uid: Int, name: String, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var roles by remember { mutableStateOf<List<JSONObject>?>(null) }
    var mine by remember { mutableStateOf(setOf<Int>()) }
    LaunchedEffect(uid) {
        try {
            val a = VyHttp.arr(ctx, "/api/servers/$sid/roles"); roles = (0 until a.length()).mapNotNull { a.optJSONObject(it) }
            val ms = VyHttp.arr(ctx, "/api/servers/$sid/members")
            val m = (0 until ms.length()).mapNotNull { ms.optJSONObject(it) }.firstOrNull { it.optInt("userId") == uid }
            val ids = m?.optJSONArray("roleIds"); mine = if (ids == null) emptySet() else (0 until ids.length()).map { ids.optInt(it) }.toSet()
        } catch (e: Exception) { vm.toast(e.message ?: "Não deu."); close() }
    }
    AlertDialog(onDismissRequest = close, title = { Text("Cargos de $name") }, text = {
        val l = roles
        Column(Modifier.verticalScroll(rememberScrollState())) {
            if (l == null) CircularProgressIndicator() else if (l.isEmpty()) Text("Nenhum cargo personalizado. Crie em Cargos.", color = QMuted)
            else for (r in l) { val id = r.optInt("id"); val on = id in mine
                Row(Modifier.fillMaxWidth().clickable { mine = if (on) mine - id else mine + id }, verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(on, { mine = if (on) mine - id else mine + id }); Text(r.optString("name"), color = r.optString("color").let { if (it.isEmpty()) Color.White else col(it) })
                } }
        }
    }, confirmButton = { Button(enabled = roles != null, onClick = { scope.launch {
        try { VyHttp.call(ctx, "PUT", "/api/servers/$sid/members/$uid/roles", JSONObject().put("roleIds", JSONArray(mine.toList()))); vm.toast("Cargos salvos."); close() } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") } } }) { Text("Salvar") } },
        dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

// ── emojis ──
@Composable
fun EmojisPage(vm: NativeVm, sid: Int, canEdit: Boolean) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var list by remember { mutableStateOf<List<JSONObject>?>(null) }
    var rev by remember { mutableIntStateOf(0) }
    var name by remember { mutableStateOf("") }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var del by remember { mutableStateOf<JSONObject?>(null) }
    LaunchedEffect(rev) { try { val a = VyHttp.arr(ctx, "/api/servers/$sid/emojis"); list = (0 until a.length()).mapNotNull { a.optJSONObject(it) } } catch (e: Exception) { err = e.message ?: "Não deu." } }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { u ->
        if (u == null) return@rememberLauncherForActivityResult
        busy = true; err = ""
        scope.launch {
            try { uploadImage(ctx, "/api/servers/$sid/emojis", u, mapOf("name" to name), 256 * 1024, 128); vm.toast("Emoji :$name: adicionado."); name = ""; rev++ }
            catch (e: Exception) { err = e.message ?: "Não deu." } finally { busy = false }
        }
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Text("Use escrevendo :nome: nas mensagens e nas reações. PNG, JPG, GIF ou WEBP (ideal 128×128). Até 50 por servidor.", color = QMuted, fontSize = 13.sp, modifier = Modifier.padding(4.dp))
        if (canEdit) Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(name, { name = it.lowercase().replace(Regex("[\\s-]+"), "_").filter { c -> c.isLetterOrDigit() || c == '_' }.take(32) }, label = { Text("Nome do emoji") }, singleLine = true, modifier = Modifier.weight(1f))
            Button(enabled = !busy && Regex("^[a-z0-9_]{2,32}$").matches(name), onClick = { pick.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }, modifier = Modifier.padding(start = 8.dp)) { Text(if (busy) "…" else "Escolher imagem") }
        }
        if (err.isNotEmpty()) Text(err, color = QRed, fontSize = 13.sp)
        val l = list
        if (l == null) { LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent); return@Column }
        Text("${l.size} de 50", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(4.dp))
        LazyColumn(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            items(l, key = { it.optInt("id") }) { e ->
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(QCard).padding(horizontal = 12.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    ImgUrl(e.optString("url"), 32)
                    Text(":" + e.optString("name") + ":", fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f).padding(start = 12.dp))
                    if (canEdit) TextButton(onClick = { del = e }) { Text("Remover", color = QRed) }
                }
            }
        }
    }
    del?.let { e -> AlertDialog(onDismissRequest = { del = null }, title = { Text("Remover :${e.optString("name")}:") }, text = { Text("As reações com ele também somem.") },
        confirmButton = { TextButton(onClick = { del = null; scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/servers/$sid/emojis/${e.optInt("id")}"); rev++ } catch (x: Exception) { vm.toast(x.message ?: "Não deu.") } } }) { Text("Remover", color = QRed) } },
        dismissButton = { TextButton(onClick = { del = null }) { Text("Cancelar") } }) }
}

// ── ícone (na página do nome) ──
@Composable
fun ServerIconRow(vm: NativeVm, sid: Int) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    val icon = vm.servers.firstOrNull { it.id == sid }?.icon ?: ""
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { u ->
        if (u == null) return@rememberLauncherForActivityResult
        busy = true
        scope.launch {
            try { uploadImage(ctx, "/api/servers/$sid/icon", u, emptyMap(), 2 * 1024 * 1024, 512); vm.toast("Ícone atualizado."); vm.reloadServers() }
            catch (e: Exception) { vm.toast(e.message ?: "Não deu para trocar o ícone.") } finally { busy = false }
        }
    }
    Row(Modifier.padding(top = 20.dp), verticalAlignment = Alignment.CenterVertically) {
        if (icon.isNotEmpty()) ImgUrl(icon, 56) else Box(Modifier.size(56.dp).clip(RoundedCornerShape(16.dp)).background(QCard), contentAlignment = Alignment.Center) { Text("🖼️") }
        Column(Modifier.padding(start = 12.dp)) {
            Text("Ícone do servidor", fontWeight = FontWeight.SemiBold)
            Row {
                TextButton(enabled = !busy, onClick = { pick.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }) { Text(if (busy) "Enviando…" else "Trocar") }
                if (icon.isNotEmpty()) TextButton(enabled = !busy, onClick = { scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/servers/$sid/icon"); vm.toast("Ícone removido."); vm.reloadServers() } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") } } }) { Text("Remover", color = QRed) }
            }
        }
    }
}

// ── avisos de sala de voz e prazo dos arquivos ──
@Composable
fun AlertsPage(vm: NativeVm, sid: Int, canEdit: Boolean) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var d by remember { mutableStateOf<JSONObject?>(null) }
    var on by remember { mutableStateOf(false) }
    var only by remember { mutableStateOf(setOf<Int>()) }
    var days by remember { mutableIntStateOf(0) }
    var noExe by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    LaunchedEffect(sid) {
        try {
            val o = VyHttp.obj(ctx, "/api/servers/$sid/alerts"); d = o
            on = o.optBoolean("enabled"); days = o.optInt("retentionDays"); noExe = o.optBoolean("blockExecutables")
            val c = o.optJSONArray("channelIds"); only = if (c == null) emptySet() else (0 until c.length()).map { c.optInt(it) }.toSet()
        } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") }
    }
    val o = d
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        if (o == null) { LinearProgressIndicator(Modifier.fillMaxWidth(), color = QAccent); return@Column }
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text("Avisar os membros quando alguém entrar numa sala de voz", fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
            Switch(on, { on = it }, enabled = canEdit)
        }
        Text("Cada pessoa escolhe no menu do servidor como quer o aviso. Sem spam: no máximo um aviso por sala de vez em quando.", color = QMuted, fontSize = 12.sp)
        val voices = vm.channels.filter { it.serverId == sid && it.type == "Voice" }
        if (voices.isNotEmpty()) {
            Text("Salas com aviso (nenhuma marcada = todas):", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 10.dp))
            for (v in voices) { val sel = v.id in only
                Row(Modifier.fillMaxWidth().clickable(enabled = canEdit) { only = if (sel) only - v.id else only + v.id }, verticalAlignment = Alignment.CenterVertically) { Checkbox(sel, { only = if (sel) only - v.id else only + v.id }, enabled = canEdit); Text("🔊 " + v.name) } }
        }
        Text("Prazo dos arquivos", fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 16.dp))
        val choices = o.optJSONArray("retentionChoices")?.let { a -> (0 until a.length()).map { a.optInt(it) } } ?: listOf(0, 1, 3, 7, 15, 30, 60, 90, 180, 365)
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            for (n in choices) FilterChip(selected = days == n, enabled = canEdit, onClick = { days = n }, label = { Text(if (n == 0) "Nunca apagar" else if (n == 1) "1 dia" else "$n dias") })
        }
        Text("Fotos, vídeos, áudios e arquivos mais velhos que isso são apagados de todos os canais (o texto fica).", color = QMuted, fontSize = 12.sp)
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Bloquear programas (.exe, .apk, .bat…)", modifier = Modifier.weight(1f)); Switch(noExe, { noExe = it }, enabled = canEdit)
        }
        if (canEdit) Button(enabled = !busy, modifier = Modifier.padding(top = 14.dp), onClick = { busy = true; scope.launch {
            try {
                VyHttp.call(ctx, "PUT", "/api/servers/$sid/alerts", JSONObject().put("enabled", on).put("channelIds", JSONArray(only.toList())))
                if (days != o.optInt("retentionDays") || noExe != o.optBoolean("blockExecutables")) VyHttp.call(ctx, "PUT", "/api/servers/$sid/files", JSONObject().put("retentionDays", days).put("blockExecutables", noExe))
                vm.toast("Salvo.")
            } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") } finally { busy = false } } }) { Text("Salvar") }
        else Text("Você precisa da permissão Gerenciar servidor para mudar.", color = QMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 12.dp))
    }
}

// ── registro de auditoria ──
@Composable
fun AuditPage(sid: Int) {
    val ctx = LocalContext.current
    var list by remember { mutableStateOf<JSONArray?>(null) }
    var err by remember { mutableStateOf("") }
    LaunchedEffect(sid) { try { list = VyHttp.arr(ctx, "/api/servers/$sid/audit") } catch (e: Exception) { err = e.message ?: "Não deu." } }
    val l = list
    if (l == null) { Text(err.ifEmpty { "Carregando…" }, color = QMuted, modifier = Modifier.padding(16.dp)); return }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (l.length() == 0) item { Text("Nada registrado ainda.", color = QMuted) }
        items((0 until l.length()).mapNotNull { l.optJSONObject(it) }) { a ->
            Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(QCard).padding(12.dp)) {
                Text(a.optString("actor") + " " + a.optString("action").lowercase() + (a.optString("target").takeIf { it.isNotEmpty() }?.let { " $it" } ?: ""), fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                if (a.optString("detail").isNotEmpty()) Text(a.optString("detail"), color = QMuted, fontSize = 12.sp)
                Text(java.text.SimpleDateFormat("dd/MM/yyyy HH:mm", java.util.Locale("pt", "BR")).format(java.util.Date(NJson.time(a.optString("createdAt")))), color = QMuted, fontSize = 11.sp)
            }
        }
    }
}

// ── excluir o servidor (dono) ──
@Composable
fun DeleteServerPage(vm: NativeVm, sid: Int, name: String, done: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var typed by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    Column(Modifier.fillMaxSize().padding(16.dp)) {
        Text("Isso apaga $name para todo mundo: canais, mensagens, arquivos, cargos e emojis. Não dá para desfazer.", fontSize = 14.sp)
        OutlinedTextField(typed, { typed = it.take(100) }, label = { Text("Digite o nome do servidor para confirmar") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 12.dp))
        Button(enabled = !busy && typed == name, colors = ButtonDefaults.buttonColors(containerColor = QRed), modifier = Modifier.padding(top = 12.dp), onClick = { busy = true; scope.launch {
            try { VyHttp.call(ctx, "DELETE", "/api/servers/$sid"); vm.toast("Servidor excluído."); done(); vm.reloadServers() } catch (e: Exception) { vm.toast(e.message ?: "Não deu.") } finally { busy = false } } }) { Text("Excluir servidor") }
    }
}
