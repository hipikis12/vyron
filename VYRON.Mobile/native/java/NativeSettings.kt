package br.com.vyronbr.app

import android.app.Application
import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject

/*
 * VYRON v7.62 — configurações e perfil nas telas nativas: Perfil (foto, nome, sobre mim, status, quem pode mandar pedido de
 * amizade), Minha conta (e-mail, senha, sessões, meus dados), Este celular (telas nativas, bloqueio com digital) e o cartão
 * de perfil de quem você toca no chat/amigos/sala. O resto (voz e áudio, notificações, aparência, visual, compras, Steam,
 * excluir a conta) abre na versão completa, no lugar certo.
 */

private val SBg: Color get() = NTheme.p.bg   // v7.67: tema
private val SCard: Color get() = NTheme.p.panel   // v7.67: tema
private val SInput: Color get() = NTheme.p.input   // v7.67: tema
private val SAccent: Color get() = NTheme.p.accent   // v7.67: tema
private val SMuted = Color(0xFF8FA6C4)
private val SRed = Color(0xFFFF5A5F)

/** A API das configurações (mesma sessão das telas nativas). */
class SettingsModel(private val ctx: Application) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    var loading by mutableStateOf(false)
    var name by mutableStateOf(""); var bio by mutableStateOf(""); var avatar by mutableStateOf(""); var status by mutableStateOf("Online")
    var friendPolicy by mutableStateOf("all")
    var username by mutableStateOf(""); var email by mutableStateOf(""); var emailOk by mutableStateOf(true); var emailIssue by mutableStateOf(""); var canConfirm by mutableStateOf(false)
    val sessions = mutableStateListOf<JSONObject>()

    fun loadProfile(onError: (String) -> Unit) {
        loading = true
        scope.launch {
            try {
                val p = VyHttp.obj(ctx, "/api/social/me")
                name = NJson.str(p, "displayName"); bio = NJson.str(p, "bio"); avatar = NJson.str(p, "avatarUrl"); status = NJson.str(p, "status").ifEmpty { "Online" }
                try { friendPolicy = NJson.str(VyHttp.obj(ctx, "/api/social/me/privacy"), "friendRequests").ifEmpty { "all" } } catch (e: Exception) { }
            } catch (e: Exception) { onError(e.message ?: "Não deu para carregar.") } finally { loading = false }
        }
    }

    fun saveProfile(done: (String?) -> Unit) {
        scope.launch {
            try {
                VyHttp.call(ctx, "PUT", "/api/social/me", JSONObject().put("displayName", name.trim()).put("bio", bio).put("avatarUrl", avatar).put("status", status))
                done(null)
            } catch (e: Exception) { done(e.message ?: "Não deu para salvar.") }
        }
    }

    fun setFriendPolicy(v: String, done: (String?) -> Unit) {
        val old = friendPolicy; friendPolicy = v
        scope.launch { try { VyHttp.call(ctx, "PUT", "/api/social/me/privacy", JSONObject().put("friendRequests", v)); done(null) } catch (e: Exception) { friendPolicy = old; done(e.message) } }
    }

    /** foto nova: o seletor do Android → reduzida para 512 px (leve) → servidor */
    fun uploadAvatar(uri: Uri, done: (String?) -> Unit) {
        scope.launch {
            try {
                val bytes = withContext(Dispatchers.IO) {
                    val raw = ctx.contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: throw ApiError(0, "A foto não abriu.")
                    if (raw.size > 25 * 1024 * 1024) throw ApiError(0, "Foto grande demais.")
                    val o = android.graphics.BitmapFactory.Options().apply { inJustDecodeBounds = true }
                    android.graphics.BitmapFactory.decodeByteArray(raw, 0, raw.size, o)
                    var smp = 1; while (maxOf(o.outWidth, o.outHeight) / (smp * 2) >= 512) smp *= 2
                    val b = android.graphics.BitmapFactory.decodeByteArray(raw, 0, raw.size, android.graphics.BitmapFactory.Options().apply { inSampleSize = smp })
                        ?: throw ApiError(0, "Esse arquivo não é uma imagem.")
                    val k = minOf(1f, 512f / maxOf(b.width, b.height))
                    val s = if (k < 1f) android.graphics.Bitmap.createScaledBitmap(b, (b.width * k).toInt().coerceAtLeast(1), (b.height * k).toInt().coerceAtLeast(1), true) else b
                    java.io.ByteArrayOutputStream().also { s.compress(android.graphics.Bitmap.CompressFormat.JPEG, 88, it) }.toByteArray()
                }
                val body = MultipartBody.Builder().setType(MultipartBody.FORM)
                    .addFormDataPart("file", "avatar.jpg", bytes.toRequestBody("image/jpeg".toMediaType())).build()
                val r = withContext(Dispatchers.IO) { VyHttp.client.newCall(Request.Builder().url(VyHttp.url(ctx, "/api/social/me/avatar")).post(body).build()).execute() }
                r.use {
                    val t = it.body?.string() ?: ""
                    if (!it.isSuccessful) throw ApiError(it.code, try { JSONObject(t).optString("error", t) } catch (e: Exception) { t.trim('"') }.ifEmpty { "Não deu para trocar a foto." })
                    avatar = try { NJson.str(JSONObject(t), "avatarUrl").ifEmpty { avatar } } catch (e: Exception) { avatar }
                }
                done(null)
            } catch (e: Exception) { done(e.message ?: "Não deu para trocar a foto.") }
        }
    }

    fun removeAvatar(done: (String?) -> Unit) { scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/social/me/avatar"); avatar = ""; done(null) } catch (e: Exception) { done(e.message) } } }

    fun loadAccount(onError: (String) -> Unit) {
        loading = true
        scope.launch {
            try {
                val a = VyHttp.obj(ctx, "/api/auth/me")
                username = NJson.str(a, "username"); email = NJson.str(a, "email"); emailOk = a.optBoolean("emailConfirmed", true)
                emailIssue = NJson.str(a, "emailIssueLabel"); canConfirm = a.optBoolean("emailCanConfirm")
                loadSessions()
            } catch (e: Exception) { onError(e.message ?: "Não deu para carregar.") } finally { loading = false }
        }
    }
    suspend fun loadSessions() {
        val s = VyHttp.arr(ctx, "/api/auth/sessions")
        sessions.clear(); for (i in 0 until s.length()) sessions.add(s.getJSONObject(i))
    }
    fun endSession(id: String, done: (String?) -> Unit) { scope.launch { try { VyHttp.call(ctx, "DELETE", "/api/auth/sessions/$id"); loadSessions(); done(null) } catch (e: Exception) { done(e.message) } } }
    fun changeEmail(newEmail: String, pass: String, done: (String?) -> Unit) {
        scope.launch {
            try { val r = VyHttp.post(ctx, "/api/auth/email", JSONObject().put("email", newEmail.trim()).put("password", pass)) as? JSONObject; email = r?.optString("email") ?: newEmail; emailOk = false; emailIssue = ""
                done(if (r?.optBoolean("confirmSent") == true) "E-mail salvo. Mandamos um link para confirmar." else "E-mail salvo.") }
            catch (e: Exception) { done("!" + (e.message ?: "Não deu.")) }
        }
    }
    fun resendEmail(done: (String?) -> Unit) { scope.launch { try { VyHttp.post(ctx, "/api/auth/email/resend"); done("Link de confirmação enviado.") } catch (e: Exception) { done("!" + (e.message ?: "")) } } }
    fun changePassword(cur: String, new: String, done: (String?) -> Unit) {
        scope.launch {
            try { VyHttp.post(ctx, "/api/auth/password", JSONObject().put("currentPassword", cur).put("newPassword", new)); loadSessions(); done("Senha trocada. Os outros dispositivos foram desconectados.") }
            catch (e: Exception) { done("!" + (e.message ?: "Não deu.")) }
        }
    }
}

/** Configurações (tela cheia por cima). page: "" lista, "profile", "account", "phone". */
@Composable
fun SettingsScreen(vm: NativeVm, openWeb: (String) -> Unit, close: () -> Unit) {
    val ctx = LocalContext.current
    val sm = remember { SettingsModel(ctx.applicationContext as Application) }
    var page by rememberSaveable { mutableStateOf("") }
    BackHandler { if (page.isNotEmpty()) page = "" else close() }
    Column(Modifier.fillMaxSize().background(SBg).statusBarsPadding().navigationBarsPadding().imePadding()) {
        Row(Modifier.fillMaxWidth().padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { if (page.isNotEmpty()) page = "" else close() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Voltar") }
            Text(when (page) { "profile" -> "Perfil"; "account" -> "Minha conta"; "phone" -> "Este celular"; "voice" -> "Voz e áudio"; "notify" -> "Notificações e som"; "messages" -> "Mensagens"; "look" -> "Aparência"; else -> "Configurações" }, fontWeight = FontWeight.Bold, fontSize = 19.sp)
        }
        Box(Modifier.weight(1f)) {
            when (page) {
                "profile" -> ProfilePage(sm, vm)
                "account" -> AccountPage(sm, vm)
                "phone" -> PhonePage(vm, openWeb)
                "voice" -> VoicePage(vm, openWeb)   // v7.67
                "notify" -> NotifyPage(vm, openWeb)
                "messages" -> MessagesPage(vm)
                "look" -> LookPage(vm, openWeb)
                else -> Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp)) {
                    vm.me?.let { me ->
                        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(SCard).clickable { page = "profile" }.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                            SAvatar(me.id, me.name, me.avatar, 56)
                            Column(Modifier.padding(start = 14.dp).weight(1f)) {
                                Text(me.name, fontWeight = FontWeight.Bold, fontSize = 17.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text("@" + me.username + " • editar perfil", color = SMuted, fontSize = 13.sp)
                            }
                        }
                    }
                    Group("Sua conta") {
                        Item("👤", "Perfil", "Foto, nome, sobre mim, status e pedidos de amizade") { page = "profile" }
                        Item("🔑", "Minha conta", "E-mail, senha, onde a conta está conectada e seus dados") { page = "account" }
                        Item("📱", "Este celular", "Telas nativas e bloqueio com a digital") { page = "phone" }
                    }
                    Group("App") {   // v7.67: nativas
                        Item("🔔", "Notificações e som", "Avisos, chamadas com a tela bloqueada, sons e vibração") { page = "notify" }
                        Item("🎙️", "Voz e áudio", "Voz nativa, barulho, eco e teste do microfone") { page = "voice" }
                        Item("💬", "Mensagens", "Mensagens temporárias e prévia de links") { page = "messages" }
                        Item("🌊", "Aparência", "Tema, tamanho do texto e mensagens compactas") { page = "look" }
                    }
                    Group("Mais") {   // v7.73: nas telas nativas
                        Item("🔱", "Arsenal Abissal", "Pérolas, loja de itens e inventário") { vm.extra = "arsenal" }
                        Item("🛍️", "Minhas compras", "Pedidos nas lojas dos servidores") { vm.extra = "compras" }
                        Item("🕹️", "Jogos", null) { vm.extra = "jogos" }
                        Item("🎮", "Steam", "Jogos e conquistas no seu perfil") { vm.extra = "steam" }
                        Item("❓", "Ajuda e termos", null) { vm.extra = "ajuda" }
                    }
                    Group("Na versão completa") {
                        Item("💎", "Visual (Premium)", null) { openWeb("#/config/look") }
                    }
                    var out by remember { mutableStateOf(false) }
                    Text("Sair da conta", color = SRed, fontWeight = FontWeight.SemiBold, modifier = Modifier.fillMaxWidth().padding(top = 16.dp).clip(RoundedCornerShape(12.dp)).background(SCard).clickable { out = true }.padding(16.dp))
                    if (out) AlertDialog(onDismissRequest = { out = false }, title = { Text("Sair da conta?") }, text = { Text("Você sai do VYRON neste celular (as chamadas e os avisos param até entrar de novo).") },
                        confirmButton = { TextButton(onClick = { out = false; close(); vm.logout() }) { Text("Sair", color = SRed) } }, dismissButton = { TextButton(onClick = { out = false }) { Text("Cancelar") } })
                    Text("VYRON para Android " + CrashLog.version(ctx), color = SMuted, fontSize = 12.sp, modifier = Modifier.padding(16.dp))
                }
            }
        }
    }
}

@Composable private fun Group(title: String, content: @Composable ColumnScope.() -> Unit) {
    Text(title.uppercase(), color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 6.dp, top = 18.dp, bottom = 6.dp))
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(SCard), content = content)
}

@Composable private fun Item(icon: String, title: String, sub: String?, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 14.dp, vertical = 13.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(icon, fontSize = 20.sp, modifier = Modifier.width(36.dp))
        Column(Modifier.weight(1f)) {
            Text(title, fontWeight = FontWeight.SemiBold)
            if (sub != null) Text(sub, color = SMuted, fontSize = 12.sp)
        }
        Text("›", color = SMuted, fontSize = 22.sp)
    }
}

@Composable
fun SAvatar(id: Int, name: String, url: String, size: Int) {
    val ctx = LocalContext.current
    val ok = url.startsWith("/media/")
    val img by produceState(if (ok) VyImages.cached(url, size * 3) else null, url) { if (ok && value == null) value = VyImages.load(ctx, url, size * 3) }
    Box(Modifier.size(size.dp).clip(CircleShape).background(NText.color(id)), contentAlignment = Alignment.Center) {
        val b = img
        if (b != null) androidx.compose.foundation.Image(b, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
        else Text(NText.initials(name), color = Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = (size / 2.6).sp)
    }
}

@Composable
private fun ProfilePage(sm: SettingsModel, vm: NativeVm) {
    LaunchedEffect(Unit) { sm.loadProfile { vm.toast(it) } }
    var err by remember { mutableStateOf("") }
    var saving by remember { mutableStateOf(false) }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { u -> if (u != null) sm.uploadAvatar(u) { e -> if (e != null) vm.toast(e) else { vm.toast("Foto atualizada."); vm.refreshMe() } } }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            SAvatar(vm.me?.id ?: 0, sm.name.ifEmpty { vm.me?.name ?: "" }, sm.avatar, 84)
            Column(Modifier.padding(start = 16.dp)) {
                Button(onClick = { pick.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }) { Text("Trocar foto") }
                if (sm.avatar.isNotEmpty()) TextButton(onClick = { sm.removeAvatar { e -> if (e != null) vm.toast(e) else vm.refreshMe() } }) { Text("Remover", color = SRed) }
            }
        }
        Spacer(Modifier.height(16.dp))
        OutlinedTextField(sm.name, { if (it.length <= 40) sm.name = it }, label = { Text("Nome de exibição") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        Spacer(Modifier.height(10.dp))
        OutlinedTextField(sm.bio, { if (it.length <= 300) sm.bio = it }, label = { Text("Sobre mim") }, minLines = 3, maxLines = 6, modifier = Modifier.fillMaxWidth(),
            supportingText = { Text("${sm.bio.length}/300") })
        Text("Status", color = SMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp, bottom = 4.dp))
        for ((v, t) in listOf("Online" to "🟢 Disponível", "Away" to "🌙 Ausente", "Busy" to "⛔ Não perturbe", "Offline" to "⚪ Invisível")) {
            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable { sm.status = v }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                RadioButton(selected = sm.status == v, onClick = { sm.status = v }); Text(t)
            }
        }
        if (err.isNotEmpty()) Text(err, color = SRed, fontSize = 13.sp)
        Button(onClick = {
            err = ""; saving = true
            sm.saveProfile { e -> saving = false; if (e != null) err = e else { vm.toast("Perfil salvo."); vm.refreshMe(); vm.setPresence(sm.status) } }
        }, enabled = !saving, modifier = Modifier.fillMaxWidth().padding(top = 12.dp).height(48.dp)) { Text(if (saving) "Salvando…" else "Salvar") }
        Text("PEDIDOS DE AMIZADE", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 24.dp, bottom = 6.dp))
        Text("Quem pode me enviar pedido de amizade", fontSize = 14.sp)
        for ((v, t) in listOf("all" to "Todo mundo", "mutual" to "Só quem tem amigos ou servidores em comum comigo", "none" to "Ninguém (só eu mando pedidos)")) {
            Row(Modifier.fillMaxWidth().clickable { sm.setFriendPolicy(v) { e -> vm.toast(e ?: "Preferência salva.") } }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                RadioButton(selected = sm.friendPolicy == v, onClick = { sm.setFriendPolicy(v) { e -> vm.toast(e ?: "Preferência salva.") } }); Text(t, fontSize = 14.sp)
            }
        }
    }
}

@Composable
private fun AccountPage(sm: SettingsModel, vm: NativeVm) {
    LaunchedEffect(Unit) { sm.loadAccount { vm.toast(it) } }
    var emailForm by remember { mutableStateOf(false) }
    var newEmail by remember { mutableStateOf("") }; var emailPass by remember { mutableStateOf("") }; var emailMsg by remember { mutableStateOf("") }
    var p1 by remember { mutableStateOf("") }; var p2 by remember { mutableStateOf("") }; var p3 by remember { mutableStateOf("") }; var pwMsg by remember { mutableStateOf("") }
    var endAll by remember { mutableStateOf(false) }
    var delAcc by remember { mutableStateOf(false) }   // v7.73
    val msgColor = { m: String -> if (m.startsWith("!")) SRed else Color(0xFF3DFFA2) }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Text("Nome de usuário", color = SMuted, fontSize = 12.sp); Text("@" + sm.username, fontWeight = FontWeight.SemiBold)
        Spacer(Modifier.height(12.dp))
        Text("E-mail", color = SMuted, fontSize = 12.sp)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(if (sm.email.isEmpty()) "nenhum e-mail cadastrado" else sm.email, color = if (sm.email.isEmpty()) Color(0xFFFFC857) else Color.Unspecified, modifier = Modifier.weight(1f))
            TextButton(onClick = { emailForm = !emailForm; newEmail = sm.email }) { Text(if (sm.email.isEmpty()) "Adicionar" else "Trocar") }
        }
        if (sm.email.isNotEmpty()) Text(when { sm.emailIssue.isNotEmpty() -> "⚠ " + sm.emailIssue; sm.emailOk -> "✓ confirmado"; else -> "não confirmado" },
            color = if (sm.emailOk && sm.emailIssue.isEmpty()) Color(0xFF3DFFA2) else Color(0xFFFFC857), fontSize = 12.sp)
        if (sm.email.isNotEmpty() && !sm.emailOk && sm.canConfirm) TextButton(onClick = { sm.resendEmail { emailMsg = it ?: "" } }) { Text("Mandar link de confirmação") }
        if (emailForm) {
            OutlinedTextField(newEmail, { newEmail = it }, label = { Text("Novo e-mail") }, singleLine = true, modifier = Modifier.fillMaxWidth(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email))
            OutlinedTextField(emailPass, { emailPass = it }, label = { Text("Sua senha (para confirmar)") }, singleLine = true, modifier = Modifier.fillMaxWidth(), visualTransformation = PasswordVisualTransformation())
            Button(onClick = { sm.changeEmail(newEmail, emailPass) { m -> emailMsg = m ?: ""; if (m != null && !m.startsWith("!")) { emailForm = false; emailPass = "" } } }, modifier = Modifier.padding(top = 8.dp)) { Text("Salvar e-mail") }
        }
        if (emailMsg.isNotEmpty()) Text(emailMsg.removePrefix("!"), color = msgColor(emailMsg), fontSize = 13.sp)

        Text("SENHA", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 24.dp, bottom = 6.dp))
        OutlinedTextField(p1, { p1 = it }, label = { Text("Senha atual") }, singleLine = true, modifier = Modifier.fillMaxWidth(), visualTransformation = PasswordVisualTransformation())
        OutlinedTextField(p2, { p2 = it }, label = { Text("Nova senha") }, singleLine = true, modifier = Modifier.fillMaxWidth(), visualTransformation = PasswordVisualTransformation())
        OutlinedTextField(p3, { p3 = it }, label = { Text("Confirmar nova senha") }, singleLine = true, modifier = Modifier.fillMaxWidth(), visualTransformation = PasswordVisualTransformation())
        if (pwMsg.isNotEmpty()) Text(pwMsg.removePrefix("!"), color = msgColor(pwMsg), fontSize = 13.sp)
        Button(onClick = {
            if (p2 != p3) { pwMsg = "!As senhas novas não são iguais."; return@Button }
            sm.changePassword(p1, p2) { m -> pwMsg = m ?: ""; if (m != null && !m.startsWith("!")) { p1 = ""; p2 = ""; p3 = "" } }
        }, enabled = p1.isNotEmpty() && p2.isNotEmpty(), modifier = Modifier.padding(top = 8.dp)) { Text("Trocar senha") }

        Text("ONDE A CONTA ESTÁ CONECTADA", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 24.dp, bottom = 6.dp))
        Text("Não reconhece alguma? Encerre e troque a senha.", color = SMuted, fontSize = 12.sp)
        for (s in sm.sessions) {
            val cur = s.optBoolean("current")
            Row(Modifier.fillMaxWidth().padding(vertical = 6.dp).clip(RoundedCornerShape(10.dp)).background(SCard).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(NJson.str(s, "device").ifEmpty { NJson.str(s, "client").ifEmpty { "Aparelho" } } + if (cur) " (este)" else "", fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                    Text(listOf(NJson.str(s, "client"), NJson.str(s, "ipPrefix")).filter { it.isNotEmpty() }.joinToString(" • "), color = SMuted, fontSize = 12.sp)
                }
                if (!cur) TextButton(onClick = { sm.endSession(s.optString("id")) { e -> vm.toast(e ?: "Sessão encerrada.") } }) { Text("Encerrar", color = SRed) }
            }
        }
        OutlinedButton(onClick = { endAll = true }, modifier = Modifier.padding(top = 6.dp)) { Text("Sair de todos os dispositivos", color = SRed) }

        Text("SEUS DADOS (LGPD)", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 24.dp, bottom = 6.dp))
        val ctx = LocalContext.current
        OutlinedButton(onClick = { VyDownloads.start(ctx, "/api/auth/my-data", "vyron-meus-dados-${sm.username}.json", "application/json"); vm.toast("Baixando para a pasta Downloads…") }) { Text("Baixar os meus dados") }
        TextButton(onClick = { delAcc = true }) { Text("Excluir a conta", color = SRed) }   // v7.73: aqui mesmo
        if (delAcc) DeleteAccountDialog(vm) { delAcc = false }
    }
    if (endAll) AlertDialog(onDismissRequest = { endAll = false }, title = { Text("Sair de todos os dispositivos?") }, text = { Text("Todos os apps e navegadores conectados à sua conta vão sair, inclusive este celular.") },
        confirmButton = { TextButton(onClick = { endAll = false; vm.logoutAll() }) { Text("Sair de todos", color = SRed) } }, dismissButton = { TextButton(onClick = { endAll = false }) { Text("Cancelar") } })
}

@Composable
private fun PhonePage(vm: NativeVm, openWeb: (String) -> Unit) {
    val ctx = LocalContext.current
    val act = ctx as? androidx.fragment.app.FragmentActivity
    val prefs = remember { ctx.getSharedPreferences("vyron_lock", android.content.Context.MODE_PRIVATE) }
    var lockOn by remember { mutableStateOf(prefs.getBoolean("enabled", false)) }
    var timeout by remember { mutableIntStateOf(prefs.getInt("timeout", 60)) }
    var hide by remember { mutableStateOf(prefs.getBoolean("hideRecents", false)) }
    var shots by remember { mutableStateOf(prefs.getBoolean("noShots", false)) }
    var nativeOn by remember { mutableStateOf(NatPrefs.wanted(ctx)) }
    val lock = HomeActivity.lockOf(act)
    fun save() { lock?.save(lockOn, timeout, hide, shots) ?: prefs.edit().putBoolean("enabled", lockOn).putInt("timeout", timeout).putBoolean("hideRecents", hide).putBoolean("noShots", shots).apply() }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
        Text("TELAS", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(bottom = 6.dp))
        SwitchRow("Telas nativas (beta)", "Servidores, canais, chat, conversas, amigos, salas e configurações feitos para o Android. Desligado: o app usa as telas da versão web.", nativeOn) {
            nativeOn = it; NatPrefs.set(ctx, it); if (!it) { vm.openWeb.tryEmit("#/inicio") }
        }
        Text("BLOQUEIO DO APP", color = SMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 22.dp, bottom = 6.dp))
        val avail = AppLock.available(ctx)
        if (!avail) Text("Este celular não tem digital nem trava de tela configurada.", color = Color(0xFFFFC857), fontSize = 13.sp)
        SwitchRow("Pedir a digital (ou a senha do celular) para abrir o VYRON", null, lockOn, enabled = avail && lock != null) { want ->
            lock?.authenticate(if (want) "Ligar o bloqueio" else "Desligar o bloqueio", "Confirme que é você") { ok, e ->
                if (ok) { lockOn = want; save(); vm.toast(if (want) "Bloqueio ligado." else "Bloqueio desligado.") } else if (e != null) vm.toast(e)
            }
        }
        if (lockOn) {
            Text("Bloquear de novo depois de", color = SMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 8.dp))
            for ((v, t) in listOf(0 to "Imediatamente", 60 to "1 minuto fora do app", 300 to "5 minutos", 900 to "15 minutos")) {
                Row(Modifier.fillMaxWidth().clickable { timeout = v; save() }, verticalAlignment = Alignment.CenterVertically) { RadioButton(selected = timeout == v, onClick = { timeout = v; save() }); Text(t) }
            }
        }
        SwitchRow("Esconder o conteúdo na lista de apps recentes", if (lockOn) "Sempre escondido com o bloqueio ligado." else null, hide || lockOn, enabled = !lockOn) { hide = it; save() }
        SwitchRow("Não deixar tirar print nem gravar a tela", null, shots) { shots = it; save() }
        Text("Chamadas com a tela bloqueada, avisos e economia de bateria ficam em Configurações › Notificações e som.", color = SMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 18.dp))
    }
}

@Composable private fun SwitchRow(title: String, sub: String?, on: Boolean, enabled: Boolean = true, change: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 12.dp)) {
            Text(title, fontSize = 15.sp)
            if (sub != null) Text(sub, color = SMuted, fontSize = 12.sp)
        }
        Switch(checked = on, onCheckedChange = change, enabled = enabled)
    }
}

/** Cartão de perfil de alguém (tocar na foto/nome no chat, nos amigos ou na sala). */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ProfileSheet(vm: NativeVm, uid: Int, close: () -> Unit) {
    val ctx = LocalContext.current
    var p by remember(uid) { mutableStateOf<JSONObject?>(null) }
    var err by remember(uid) { mutableStateOf("") }
    LaunchedEffect(uid) { try { p = VyHttp.obj(ctx, "/api/social/users/$uid/profile") } catch (e: Exception) { err = e.message ?: "Não deu para abrir o perfil." } }
    ModalBottomSheet(onDismissRequest = close, containerColor = SCard) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 20.dp).padding(bottom = 24.dp).navigationBarsPadding()) {
            val o = p
            if (o == null) { if (err.isNotEmpty()) Text(err, color = SMuted) else CircularProgressIndicator(Modifier.align(Alignment.CenterHorizontally), color = SAccent); return@Column }
            val name = NJson.str(o, "displayName"); val rel = NJson.str(o, "relationship")
            Row(verticalAlignment = Alignment.CenterVertically) {
                SAvatar(uid, name, NJson.str(o, "avatarUrl"), 72)
                Column(Modifier.padding(start = 14.dp)) {
                    Text(name, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                    Text("@" + NJson.str(o, "username") + " • " + when (NJson.str(o, "status").lowercase()) { "online" -> "Online"; "away", "idle" -> "Ausente"; "busy", "dnd" -> "Não perturbe"; else -> "Offline" }, color = SMuted, fontSize = 13.sp)
                }
            }
            val bio = NJson.str(o, "bio")
            if (bio.isNotEmpty()) { Text("SOBRE MIM", color = SMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 16.dp)); Text(bio, fontSize = 14.sp) }
            val ms = o.optJSONArray("mutualServers") ?: JSONArray()
            if (ms.length() > 0) Text("Servidores em comum: " + (0 until ms.length()).joinToString(", ") { ms.optJSONObject(it)?.optString("name") ?: "" }, color = SMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 12.dp))
            Spacer(Modifier.height(16.dp))
            if (rel != "Self") Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = { close(); vm.dmWith(uid) }) { Text("💬 Mensagem") }
                when (rel) {
                    "None" -> OutlinedButton(onClick = { vm.friendRequest(uid); close() }) { Text("Adicionar amigo") }
                    "Incoming" -> OutlinedButton(onClick = { vm.friendRequest(uid); close() }) { Text("Aceitar pedido") }
                    "Outgoing" -> Text("Pedido enviado", color = SMuted, modifier = Modifier.align(Alignment.CenterVertically))
                    "Friend" -> Text("✓ Amigos", color = Color(0xFF3DFFA2), modifier = Modifier.align(Alignment.CenterVertically))
                }
            }
            if (rel != "Self") ProfileMoreActions(vm, uid, name, rel, close)   // v7.73: bloquear, denunciar... aqui mesmo
        }
    }
}
