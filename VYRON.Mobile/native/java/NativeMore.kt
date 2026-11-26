package br.com.vyronbr.app

import android.content.Context
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject

/*
 * VYRON v7.73 — o que ainda abria a versão completa, agora nas telas nativas:
 * criar conta, esqueci a senha, criar/entrar em servidor, denunciar (perfil e mensagem), bloquear/desbloquear,
 * desfazer amizade, "estou preocupado" e excluir a conta. As mesmas regras do servidor valem (ele confere tudo de novo).
 */

private val MAccent: Color get() = NTheme.p.accent
private val MInput: Color get() = NTheme.p.input
private val MMuted = Color(0xFF8FA6C4)
private val MRed = Color(0xFFFF6B6B)

private val EMAIL = Regex("^[^\\s@]+@[^\\s@]+\\.[^\\s@]+$")

@Composable
fun RegisterScreen(vm: NativeVm, back: () -> Unit) {
    var email by rememberSaveable { mutableStateOf("") }
    var user by rememberSaveable { mutableStateOf("") }
    var birth by rememberSaveable { mutableStateOf("") }   // DD/MM/AAAA
    var pass by rememberSaveable { mutableStateOf("") }
    var pass2 by rememberSaveable { mutableStateOf("") }
    var terms by rememberSaveable { mutableStateOf(false) }
    var err by remember { mutableStateOf("") }
    val ctx = LocalContext.current
    fun iso(): String? {
        val m = Regex("^(\\d{2})/(\\d{2})/(\\d{4})$").find(birth.trim()) ?: return null
        val (d, mo, y) = m.destructured
        return "$y-$mo-$d"
    }
    val go = {
        err = when {
            !EMAIL.matches(email.trim()) -> "Informe um e-mail válido."
            !Regex("^[a-zA-Z0-9._]{3,32}$").matches(user.trim()) -> "Nome de usuário: 3 a 32 caracteres (letras sem acento, números, ponto ou sublinhado)."
            iso() == null -> "Informe a data de nascimento no formato DD/MM/AAAA."
            pass.length < 8 -> "A senha precisa ter pelo menos 8 caracteres."
            pass != pass2 -> "As senhas não são iguais."
            !terms -> "Para criar a conta, leia e aceite os Termos de uso."
            else -> ""
        }
        if (err.isEmpty()) vm.register(email, user, iso()!!, pass, terms) { err = it }
    }
    BackHandler(onBack = back)
    Column(Modifier.fillMaxSize().systemBarsPadding().imePadding().verticalScroll(rememberScrollState()).padding(horizontal = 28.dp, vertical = 20.dp)) {
        Text("Criar uma conta", fontSize = 24.sp, fontWeight = FontWeight.Bold)
        Text("Leva menos de um minuto.", color = MMuted, fontSize = 14.sp)
        Spacer(Modifier.height(18.dp))
        OutlinedTextField(email, { email = it.take(254) }, label = { Text("E-mail") }, singleLine = true, modifier = Modifier.fillMaxWidth(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email))
        OutlinedTextField(user, { user = it.take(32) }, label = { Text("Nome de usuário") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
            supportingText = { Text("Letras sem acento, números, ponto ou sublinhado.") })
        OutlinedTextField(birth, { v -> birth = v.filter { it.isDigit() || it == '/' }.take(10) }, label = { Text("Data de nascimento (DD/MM/AAAA)") }, singleLine = true,
            modifier = Modifier.fillMaxWidth(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
            supportingText = { Text("Só para conferir a idade mínima (13 anos). Não aparece no perfil.") })
        OutlinedTextField(pass, { pass = it.take(72) }, label = { Text("Senha") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            visualTransformation = PasswordVisualTransformation(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
        OutlinedTextField(pass2, { pass2 = it.take(72) }, label = { Text("Confirmar senha") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
            visualTransformation = PasswordVisualTransformation(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
        Row(Modifier.fillMaxWidth().padding(top = 10.dp).clickable { terms = !terms }, verticalAlignment = Alignment.CenterVertically) {
            Checkbox(terms, { terms = it })
            Text("Li e aceito os Termos de uso do VYRON", fontSize = 14.sp, modifier = Modifier.weight(1f))
            TextButton(onClick = { openSite(ctx, "/termos/") }) { Text("Ler") }
        }
        if (err.isNotEmpty()) Text(err, color = MRed, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        Button(onClick = go, enabled = !vm.busy, modifier = Modifier.fillMaxWidth().padding(top = 12.dp).height(50.dp), shape = RoundedCornerShape(12.dp)) {
            if (vm.busy) { CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp); Spacer(Modifier.width(10.dp)); Text("Confirmando que você não é um robô…") }
            else Text("Criar conta", fontWeight = FontWeight.Bold)
        }
        TextButton(onClick = back, modifier = Modifier.align(Alignment.CenterHorizontally)) { Text("Já tem uma conta? Entrar") }
    }
}

@Composable
fun ForgotScreen(back: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var email by rememberSaveable { mutableStateOf("") }
    var err by remember { mutableStateOf("") }
    var ok by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    BackHandler(onBack = back)
    Column(Modifier.fillMaxSize().systemBarsPadding().imePadding().padding(horizontal = 28.dp), verticalArrangement = Arrangement.Center) {
        Text("Esqueci a senha", fontSize = 24.sp, fontWeight = FontWeight.Bold)
        Text("Digite o e-mail da sua conta. Vamos mandar um link para você criar uma senha nova.", color = MMuted, fontSize = 14.sp)
        OutlinedTextField(email, { email = it.take(254) }, label = { Text("E-mail") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 16.dp),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email))
        if (err.isNotEmpty()) Text(err, color = MRed, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        if (ok.isNotEmpty()) Text(ok, color = Color(0xFF3DFFA2), fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        Button(enabled = !busy, onClick = {
            err = ""; ok = ""
            if (!EMAIL.matches(email.trim())) { err = "Informe um e-mail válido."; return@Button }
            busy = true
            scope.launch {
                try { val r = VyHttp.post(ctx, "/api/auth/forgot", JSONObject().put("email", email.trim())) as? JSONObject; ok = r?.optString("message")?.ifEmpty { null } ?: "Se o e-mail estiver cadastrado, o link chega em instantes." }
                catch (e: Exception) { err = e.message ?: "Não deu." }
                finally { busy = false }
            }
        }, modifier = Modifier.fillMaxWidth().padding(top = 14.dp).height(50.dp), shape = RoundedCornerShape(12.dp)) { Text(if (ok.isEmpty()) "Enviar o link" else "Enviar de novo") }
        TextButton(onClick = back, modifier = Modifier.align(Alignment.CenterHorizontally)) { Text("Voltar para o login") }
        Text("Sem acesso ao e-mail? Peça para a administração do VYRON gerar uma senha temporária.", color = MMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp))
    }
}

/** abre uma página pública do site (termos, ajuda) no navegador do celular — sem levar a sessão */
fun openSite(ctx: Context, path: String) {
    val o = VyHttp.origin(ctx) ?: return
    try { ctx.startActivity(android.content.Intent(android.content.Intent.ACTION_VIEW, android.net.Uri.parse(o + path)).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)) }
    catch (e: Exception) { NativeMedia.toast("Não deu para abrir o navegador.") }
}

/** ＋ na barra de servidores: criar o seu ou entrar com convite */
@Composable
fun AddServerDialog(vm: NativeVm, close: () -> Unit) {
    var name by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    AlertDialog(onDismissRequest = close, title = { Text("Adicionar um servidor") }, text = {
        Column {
            Text("Crie o seu próprio servidor ou entre num com um convite.", color = MMuted, fontSize = 13.sp)
            OutlinedTextField(name, { name = it.take(100) }, label = { Text("Criar servidor — nome") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 10.dp))
            OutlinedTextField(code, { code = it.take(80) }, label = { Text("Ou entrar com convite — código ou link") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
            if (err.isNotEmpty()) Text(err, color = MRed, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        }
    }, confirmButton = {
        Button(enabled = !busy, onClick = { busy = true; err = ""; vm.addServer(name, code) { e -> busy = false; if (e == null) close() else err = e } }) { Text(if (busy) "Aguarde…" else "Continuar") }
    }, dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

/** denunciar (perfil, mensagem do canal ou mensagem direta) */
@Composable
fun ReportDialog(scope0: String, who: String, userId: Int?, messageId: Long?, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var reasons by remember { mutableStateOf<JSONArray?>(null) }
    var pick by remember { mutableStateOf("") }
    var note by remember { mutableStateOf("") }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) { try { val r = VyHttp.arr(ctx, "/api/reports/reasons"); reasons = r; pick = r.optJSONObject(0)?.optString("id") ?: "outro" } catch (e: Exception) { err = e.message ?: "Não deu." } }
    AlertDialog(onDismissRequest = close, title = { Text("Denunciar" + if (who.isNotEmpty()) " $who" else "") }, text = {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            Text((if (scope0 == "message") "A denúncia vai para a moderação do servidor (motivos graves vão direto para a equipe do VYRON)." else "A denúncia vai para a equipe do VYRON.") +
                " Quem foi denunciado não fica sabendo quem denunciou.", color = MMuted, fontSize = 13.sp)
            val rs = reasons
            if (rs == null && err.isEmpty()) CircularProgressIndicator(Modifier.padding(16.dp))
            if (rs != null) for (i in 0 until rs.length()) {
                val o = rs.optJSONObject(i) ?: continue; val id = o.optString("id")
                Row(Modifier.fillMaxWidth().selectable(pick == id) { pick = id }.padding(vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(pick == id, { pick = id }); Text(o.optString("label"), fontSize = 14.sp)
                }
            }
            if (pick == "risco" || pick == "ameaca") Text("Se alguém corre perigo agora, ligue 190 (polícia) ou 192 (SAMU). Se for você que está passando por um momento difícil, o CVV atende 24 h pelo 188 ou em cvv.org.br — de graça.",
                color = Color(0xFFFFD166), fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
            OutlinedTextField(note, { note = it.take(500) }, label = { Text("Conte o que aconteceu (opcional)") }, modifier = Modifier.fillMaxWidth().padding(top = 8.dp), minLines = 2)
            if (err.isNotEmpty()) Text(err, color = MRed, fontSize = 13.sp)
        }
    }, confirmButton = {
        Button(enabled = !busy && reasons != null, colors = ButtonDefaults.buttonColors(containerColor = MRed), onClick = {
            busy = true; err = ""
            scope.launch {
                try {
                    val b = JSONObject().put("scope", scope0).put("reason", pick.ifEmpty { "outro" }).put("note", note.trim())
                        .put("messageId", messageId ?: JSONObject.NULL).put("userId", userId ?: JSONObject.NULL)
                    val r = VyHttp.post(ctx, "/api/reports", b) as? JSONObject
                    NativeMedia.toast(r?.optString("message")?.ifEmpty { null } ?: "Denúncia enviada. Obrigado!"); close()
                } catch (e: Exception) { err = e.message ?: "Não deu." } finally { busy = false }
            }
        }) { Text("Enviar denúncia") }
    }, dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

/** mais ações no perfil de outra pessoa (antes: "na versão completa") */
@Composable
fun ProfileMoreActions(vm: NativeVm, uid: Int, name: String, rel: String, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var report by remember { mutableStateOf(false) }
    var ask by remember { mutableStateOf<String?>(null) }
    fun run(path: String, method: String, ok: String, body: JSONObject? = null) {
        scope.launch {
            try { VyHttp.call(ctx, method, path, body); NativeMedia.toast(ok); try { vm.loadFriends() } catch (e: Exception) { }; close() }
            catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") }
        }
    }
    FlowRowCompat {
        if (rel == "Blocked") AssistChip(onClick = { run("/api/social/blocks/$uid", "DELETE", "Desbloqueado.") }, label = { Text("Desbloquear") })
        else AssistChip(onClick = { ask = "block" }, label = { Text("🚫 Bloquear", color = MRed) })
        if (rel == "Friend") AssistChip(onClick = { ask = "unfriend" }, label = { Text("Remover amizade") })
        AssistChip(onClick = { ask = "concern" }, label = { Text("💛 Estou preocupado") })
        AssistChip(onClick = { report = true }, label = { Text("⚑ Denunciar") })
    }
    if (report) ReportDialog("profile", name, uid, null) { report = false }
    when (ask) {
        "block" -> AlertDialog(onDismissRequest = { ask = null }, title = { Text("Bloquear $name") },
            text = { Text("Essa pessoa não vai mais conseguir te mandar mensagens diretas nem pedidos de amizade.") },
            confirmButton = { Button(colors = ButtonDefaults.buttonColors(containerColor = MRed), onClick = { ask = null; run("/api/social/blocks", "POST", "Bloqueado.", JSONObject().put("userId", uid)) }) { Text("Bloquear") } },
            dismissButton = { TextButton(onClick = { ask = null }) { Text("Cancelar") } })
        "unfriend" -> AlertDialog(onDismissRequest = { ask = null }, title = { Text("Remover amizade") }, text = { Text("$name sai da sua lista de amigos.") },
            confirmButton = { Button(onClick = { ask = null; run("/api/social/friends/$uid", "DELETE", "Amizade removida.") }) { Text("Remover") } },
            dismissButton = { TextButton(onClick = { ask = null }) { Text("Cancelar") } })
        "concern" -> AlertDialog(onDismissRequest = { ask = null }, title = { Text("Estou preocupado com $name") },
            text = { Text("Vamos mandar para $name um recado gentil com contatos de apoio (CVV 188), sem dizer quem pediu. Não é uma denúncia e ninguém é punido.") },
            confirmButton = { Button(onClick = { ask = null; run("/api/wellbeing/concern", "POST", "Recado enviado. Obrigado por se importar 💛", JSONObject().put("userId", uid)) }) { Text("Enviar recado") } },
            dismissButton = { TextButton(onClick = { ask = null }) { Text("Cancelar") } })
    }
}

@OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)
@Composable
private fun FlowRowCompat(content: @Composable () -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 10.dp)) { content() }
}

/** excluir a conta (senha + digitar EXCLUIR) — o mesmo pedido da versão completa */
@Composable
fun DeleteAccountDialog(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var pw by remember { mutableStateOf("") }
    var ok by remember { mutableStateOf("") }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    AlertDialog(onDismissRequest = close, title = { Text("Excluir a conta") }, text = {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            Text("Apaga os seus dados pessoais (e-mail, perfil, foto, amizades, sessões) e tira você dos servidores. As mensagens enviadas continuam para os outros como \"usuário excluído\". Não dá para desfazer.",
                fontSize = 13.sp, color = MMuted)
            Text("Se você é dono de servidor, exclua ou passe o servidor antes.", fontSize = 13.sp, color = MMuted, modifier = Modifier.padding(top = 6.dp))
            OutlinedTextField(pw, { pw = it.take(72) }, label = { Text("Sua senha") }, singleLine = true, visualTransformation = PasswordVisualTransformation(),
                modifier = Modifier.fillMaxWidth().padding(top = 10.dp), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
            OutlinedTextField(ok, { ok = it.take(10) }, label = { Text("Digite EXCLUIR para confirmar") }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
            if (err.isNotEmpty()) Text(err, color = MRed, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        }
    }, confirmButton = {
        Button(enabled = !busy && pw.isNotEmpty() && ok.trim() == "EXCLUIR", colors = ButtonDefaults.buttonColors(containerColor = MRed), onClick = {
            busy = true; err = ""
            scope.launch {
                try { VyHttp.post(ctx, "/api/auth/delete", JSONObject().put("password", pw).put("confirm", ok.trim())); NativeMedia.toast("Conta excluída."); close(); vm.logout() }
                catch (e: Exception) { err = e.message ?: "Não deu." } finally { busy = false }
            }
        }) { Text("Excluir de vez") }
    }, dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

