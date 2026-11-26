package br.com.vyronbr.app

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.activity.compose.BackHandler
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
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.ConcurrentHashMap

/*
 * VYRON v7.73 — o resto das telas nativas:
 * • 🔱 Arsenal Abissal: pérolas do dia, loja (coleções, promoção, edição limitada), presentear, Premium com pérolas,
 *   inventário (equipar/tirar, vitrine do perfil), extrato e certificado dos itens únicos.
 *   Os desenhos vêm do MESMO items.js da página (convertido em SVG na hora de montar o app) e são desenhados aqui.
 *   Comprar pérolas com dinheiro não aparece no app de celular (regra das lojas de apps) — só pela versão web.
 * • 🛍️ Minhas compras: pedidos nas lojas dos servidores, conversa do ticket, entrega e avaliação.
 * • Cartões da loja no chat (produto, ticket, avaliação) com os botões funcionando aqui.
 * • 🕹️ Jogos (catálogo e limite de pérolas) • 🎮 Steam (conectar, mostrar no perfil, desafios) • ❓ Ajuda.
 * O servidor confere tudo de novo (dono do item, saldo, preço, quem pode cada botão).
 */

private val ZBg = Color(0xFF0B1C33)
private val ZCard = Color(0xFF12284A)
private val ZMuted = Color(0xFF8FA6C4)
private val ZText = Color(0xFFE6F1FF)
private val ZGreen = Color(0xFF3DFFA2)
private val ZRed = Color(0xFFFF6B6B)
private val ZAccent: Color get() = NTheme.p.accent

private fun hex(s: String, def: Color): Color = try {
    if (s.startsWith("rgba")) {
        val p = s.substringAfter("(").substringBefore(")").split(",").map { it.trim() }
        Color(p[0].toInt(), p[1].toInt(), p[2].toInt(), (p[3].toFloat() * 255).toInt())
    } else Color(android.graphics.Color.parseColor(s))
} catch (e: Exception) { def }
private fun num(n: Long) = String.format(java.util.Locale("pt", "BR"), "%,d", n).replace(',', '.')
private fun num(n: Int) = num(n.toLong())
/** "2026-11-26T19:43:00Z" → "26/11 19:43" (no fuso do celular) */
private fun dt(iso: String): String {
    val t = NJson.time(iso); if (t <= 0) return iso.take(16).replace('T', ' ')
    return java.text.SimpleDateFormat("dd/MM HH:mm", java.util.Locale("pt", "BR")).format(java.util.Date(t))
}

/** desenhos dos itens (assets/vyitems-art.json, gerado do items.js) */
object VyArt {
    @Volatile private var data: JSONObject? = null
    private val cache = ConcurrentHashMap<String, ImageBitmap>()
    private fun load(c: Context): JSONObject {
        data?.let { return it }
        val d = try { JSONObject(c.assets.open("vyitems-art.json").bufferedReader().use { it.readText() }) } catch (e: Exception) { JSONObject() }
        data = d; return d
    }
    fun rarity(c: Context, r: String): Pair<String, Color> {
        val o = load(c).optJSONObject("rar")?.optJSONObject(r) ?: load(c).optJSONObject("rar")?.optJSONObject("comum")
        return (o?.optString("label") ?: r.uppercase()) to hex(o?.optString("color") ?: "#93a9c6", ZMuted)
    }
    fun badge(c: Context, id: String): Triple<String, Color, Color>? {
        val o = load(c).optJSONObject("badges")?.optJSONObject(id) ?: return null
        return Triple(o.optString("label"), hex(o.optString("bg"), ZCard), hex(o.optString("fg"), ZText))
    }
    suspend fun image(c: Context, id: String, px: Int): ImageBitmap? {
        val k = "$id@$px"
        cache[k]?.let { return it }
        val svg = load(c).optJSONObject("art")?.optString(id)?.takeIf { it.isNotEmpty() } ?: return null
        return withContext(Dispatchers.Default) {
            try {
                val s = com.caverock.androidsvg.SVG.getFromString(svg)
                val banner = id.startsWith("banner.")
                val w = px; val h = if (banner) (px * 150 / 440) else px
                s.setDocumentWidth(w.toFloat()); s.setDocumentHeight(h.toFloat())
                val bmp = Bitmap.createBitmap(w, maxOf(1, h), Bitmap.Config.ARGB_8888)
                s.renderToCanvas(Canvas(bmp))
                bmp.asImageBitmap().also { cache[k] = it }
            } catch (e: Throwable) { null }
        }
    }
}

@Composable
fun ItemArt(id: String, size: Int, modifier: Modifier = Modifier) {
    val ctx = LocalContext.current
    val px = with(androidx.compose.ui.platform.LocalDensity.current) { size.dp.roundToPx() }
    val img by produceState<ImageBitmap?>(null, id, px) { value = VyArt.image(ctx, id, px) }
    val banner = id.startsWith("banner.")
    Box(modifier.then(if (banner) Modifier.width(size.dp).height((size * 150 / 440).dp) else Modifier.size(size.dp)), contentAlignment = Alignment.Center) {
        val i = img
        when {
            i != null -> Image(i, null, Modifier.fillMaxSize(), contentScale = ContentScale.Fit)
            id.startsWith("badge.") -> VyArt.badge(ctx, id)?.let { (l, bg, fg) ->
                Text(l, color = fg, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.clip(RoundedCornerShape(8.dp)).background(bg).padding(horizontal = 6.dp, vertical = 2.dp))
            }
            id.startsWith("name.") -> Text("Aa", color = ZAccent, fontWeight = FontWeight.Black, fontSize = (size / 3).sp)
            id.startsWith("bubble.") -> Text("oi! 🌊", fontSize = 12.sp, modifier = Modifier.clip(RoundedCornerShape(10.dp)).background(Color(0xFF1B3358)).padding(horizontal = 8.dp, vertical = 4.dp))
            else -> Text("✨", fontSize = (size / 3).sp)
        }
    }
}

/** tela cheia com voltar (as telas daqui) */
@Composable
fun ZScreen(title: String, close: () -> Unit, actions: @Composable RowScope.() -> Unit = {}, content: @Composable ColumnScope.() -> Unit) {
    Dialog(onDismissRequest = close, properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        BackHandler(onBack = close)
        CompositionLocalProvider(LocalContentColor provides ZText) {
            Column(Modifier.fillMaxSize().background(ZBg).statusBarsPadding().navigationBarsPadding().imePadding()) {
                Row(Modifier.fillMaxWidth().padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = close) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Voltar") }
                    Text(title, fontSize = 19.sp, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    actions()
                }
                content()
            }
        }
    }
}

@Composable private fun ZChip(text: String, on: Boolean, click: () -> Unit) {
    Text(text, fontSize = 13.sp, color = if (on) Color(0xFF04201E) else ZText, fontWeight = if (on) FontWeight.Bold else FontWeight.Normal,
        modifier = Modifier.clip(RoundedCornerShape(16.dp)).background(if (on) ZAccent else ZCard).clickable(onClick = click).padding(horizontal = 12.dp, vertical = 7.dp))
}

// ───────────────────────────── Arsenal ─────────────────────────────

private val REGIONS = listOf("" to "Tudo", "featured" to "⭐ Destaques", "cosmo" to "🌊 Mergulho Cósmico", "Brasil" to "🇧🇷 Brasil", "Norte" to "Norte", "Nordeste" to "Nordeste",
    "Centro-Oeste" to "Centro-Oeste", "Sudeste" to "Sudeste", "Sul" to "Sul", "limited" to "⏳ Edição limitada")
private val REASON = mapOf("login diário" to "Entrada do dia", "voz" to "Tempo em sala de voz", "mensagens" to "Mensagens")

@Composable
fun ArsenalScreen(vm: NativeVm, startTab: String = "loja", close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var cat by remember { mutableStateOf<JSONObject?>(null) }
    var me by remember { mutableStateOf<JSONObject?>(null) }
    var gift by remember { mutableStateOf<JSONObject?>(null) }
    var err by remember { mutableStateOf("") }
    var tab by remember { mutableStateOf(startTab) }
    var slot by remember { mutableStateOf("") }
    var region by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var ask by remember { mutableStateOf<JSONObject?>(null) }        // comprar
    var giftOf by remember { mutableStateOf<JSONObject?>(null) }     // presentear item
    var prem by remember { mutableStateOf<Boolean?>(null) }          // Premium (false = para mim, true = presente)
    var cert by remember { mutableStateOf<Pair<String, Int>?>(null) }
    var rev by remember { mutableStateOf(0) }
    LaunchedEffect(rev) {
        try {
            val c = cat ?: VyHttp.obj(ctx, "/api/items/catalog")
            val m = VyHttp.obj(ctx, "/api/items/me")
            gift = try { VyHttp.obj(ctx, "/api/items/gift-info") } catch (e: Exception) { null }
            cat = c; me = m
            if (slot.isEmpty()) slot = c.optJSONArray("slots")?.optJSONObject(0)?.optString("id") ?: "frame"
        } catch (e: Exception) { err = e.message ?: "Não deu para abrir o Arsenal." }
    }
    fun items(): List<JSONObject> { val a = cat?.optJSONArray("items") ?: return emptyList(); return (0 until a.length()).mapNotNull { a.optJSONObject(it) } }
    fun item(id: String) = items().firstOrNull { it.optString("id") == id }
    fun owned(): List<JSONObject> { val a = me?.optJSONArray("owned") ?: return emptyList(); return (0 until a.length()).mapNotNull { a.optJSONObject(it) } }
    fun owns(id: String) = owned().any { it.optString("itemId") == id }
    fun serial(id: String) = owned().firstOrNull { it.optString("itemId") == id }?.optInt("serial") ?: 0
    val pearls = me?.optLong("pearls") ?: 0L
    fun act(path: String, body: JSONObject, ok: (JSONObject) -> String) {
        if (busy) return
        busy = true
        scope.launch {
            try { val r = VyHttp.post(ctx, path, body) as? JSONObject ?: JSONObject(); NativeMedia.toast(ok(r)); rev++ }
            catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } finally { busy = false }
        }
    }

    ZScreen("🔱 Arsenal Abissal", close, actions = { Text("🫧 " + num(pearls), fontWeight = FontWeight.Bold, modifier = Modifier.padding(end = 14.dp)) }) {
        val c = cat; val m = me
        if (c == null || m == null) { Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { if (err.isNotEmpty()) Text(err, color = ZMuted) else CircularProgressIndicator(color = ZAccent) }; return@ZScreen }
        if (!m.optBoolean("enabled", true)) { Text("O Arsenal está fechado no momento. Volte mais tarde 🌊", color = ZMuted, modifier = Modifier.padding(20.dp)); return@ZScreen }
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item {   // pérolas do dia e progresso
                val t = m.optJSONObject("today") ?: JSONObject()
                Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(14.dp)) {
                    Text("🫧 ${num(pearls)} pérolas", fontSize = 22.sp, fontWeight = FontWeight.Black)
                    Text("Ganhe pérolas usando o VYRON: entrando no dia, conversando em salas de voz e mandando mensagens (com limite por dia).", color = ZMuted, fontSize = 12.sp)
                    Button(enabled = !t.optBoolean("dailyTaken") && !busy, modifier = Modifier.padding(top = 8.dp), onClick = {
                        act("/api/items/daily", JSONObject()) { r -> if (r.optInt("got") > 0) "🎁 +${r.optInt("got")} pérolas!" else "Você já pegou as pérolas de hoje." }
                    }) { Text(if (t.optBoolean("dailyTaken")) "✓ Pérolas do dia pegas" else "🎁 Pegar ${t.optInt("daily")} pérolas do dia") }
                    for ((lbl, v, cap) in listOf(Triple("🎙️ Voz", t.optInt("voice"), t.optInt("voiceCap")), Triple("💬 Mensagens", t.optInt("msgs"), t.optInt("msgsCap")))) {
                        Row(Modifier.padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                            Text(lbl, fontSize = 12.sp, modifier = Modifier.width(100.dp))
                            LinearProgressIndicator(progress = { if (cap > 0) (v.toFloat() / cap).coerceIn(0f, 1f) else 0f }, modifier = Modifier.weight(1f), color = ZAccent, trackColor = Color(0xFF1B3358))
                            Text(" $v/$cap", fontSize = 12.sp, color = ZMuted)
                        }
                    }
                    val g = gift
                    if (g != null && g.optLong("premiumPearls30") > 0) Row(Modifier.padding(top = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                        Text("💎 Premium com pérolas · 🫧 ${num(g.optLong("premiumPearls30"))}/mês", fontSize = 13.sp, modifier = Modifier.weight(1f))
                        TextButton(onClick = { prem = false }) { Text("Para mim") }
                        TextButton(onClick = { prem = true }) { Text("🎁 Dar") }
                    }
                }
            }
            item {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    for ((k, t) in listOf("loja" to "🛒 Loja", "inventario" to "🎒 Inventário", "extrato" to "📜 Extrato")) ZChip(t, tab == k) { tab = k }
                }
            }
            when (tab) {
                "loja" -> {
                    cat?.optJSONObject("sale")?.let { s -> item { Text("🏷️ " + s.optString("title").ifEmpty { "Promoção" } + " · ${s.optInt("percent")}% de desconto em toda a loja", color = Color(0xFFFFD166), fontSize = 13.sp) } }
                    item { Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) { for ((k, t) in REGIONS) ZChip(t, region == k) { region = k } } }
                    if (region.isEmpty()) item {
                        val sl = c.optJSONArray("slots") ?: JSONArray()
                        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            for (i in 0 until sl.length()) { val s = sl.optJSONObject(i) ?: continue; ZChip(s.optString("name"), slot == s.optString("id")) { slot = s.optString("id") } }
                        }
                    }
                    val inRegion = { it: JSONObject ->
                        val tag = it.optString("tag")
                        when (region) {
                            "" -> true; "cosmo" -> tag.isEmpty() || tag == "Mergulho Cósmico"; "limited" -> it.optBoolean("limited")
                            "featured" -> it.optBoolean("featured") || it.optBoolean("isNew"); "Brasil" -> tag.isNotEmpty() && tag != "Mergulho Cósmico"; else -> tag == region
                        }
                    }
                    val list = items().filter { (region.isNotEmpty() || it.optString("slot") == slot) && inRegion(it) }
                        .sortedByDescending { if (it.optBoolean("featured")) 2 else if (it.optBoolean("isNew")) 1 else 0 }
                    if (list.isEmpty()) item { Text("Nada aqui ainda.", color = ZMuted) }
                    items(list, key = { it.optString("id") }) { it ->
                        val id = it.optString("id"); val price = it.optLong("price"); val lim = it.optBoolean("limited"); val sold = it.optInt("sold"); val max = it.optInt("maxCopies")
                        ItemCard(it) {
                            when {
                                owns(id) -> {
                                    Text("✓ Você tem" + (if (serial(id) > 0) " Nº %03d".format(serial(id)) else ""), color = ZGreen, fontSize = 13.sp, modifier = Modifier.weight(1f))
                                    if (max > 0) TextButton(onClick = { cert = id to maxOf(1, serial(id)) }) { Text("📜") }
                                    val eq = m.optJSONObject("equipped")?.optString(it.optString("slot")) == id
                                    TextButton(onClick = { act("/api/items/equip", JSONObject().put("slot", it.optString("slot")).put("itemId", if (eq) "" else id)) { if (eq) "Tirado." else "Equipado!" } }) { Text(if (eq) "Tirar" else "Equipar") }
                                }
                                lim && it.optBoolean("shop") && sold >= max -> Text("Esgotado", color = ZMuted, fontSize = 13.sp, modifier = Modifier.weight(1f))
                                (it.optBoolean("unique") || max > 0) && !(lim && it.optBoolean("shop")) -> {
                                    val o = it.optJSONArray("owners")?.optJSONObject(0)
                                    Text(if (o != null) "De " + o.optString("name") else "Ainda sem dono", color = ZMuted, fontSize = 13.sp, modifier = Modifier.weight(1f))
                                    TextButton(onClick = { cert = id to 1 }) { Text("📜 Certificado") }
                                }
                                !it.optBoolean("shop") -> Text("Só em eventos", color = ZMuted, fontSize = 13.sp, modifier = Modifier.weight(1f))
                                else -> {
                                    Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
                                        if (it.optLong("basePrice") > price) Text(num(it.optLong("basePrice")) + " ", color = ZMuted, fontSize = 12.sp, textDecoration = TextDecoration.LineThrough)
                                        Text("🫧 " + num(price), fontWeight = FontWeight.Bold)
                                        if (lim) Text("  ⏳ ${maxOf(0, max - sold)} de $max", color = ZMuted, fontSize = 11.sp)
                                    }
                                    Button(enabled = pearls >= price && !busy, onClick = { ask = it }, contentPadding = PaddingValues(horizontal = 14.dp)) { Text("Comprar") }
                                }
                            }
                            if (it.optBoolean("shop") && price > 0 && !it.optBoolean("unique") && !(lim && sold >= max)) TextButton(onClick = { giftOf = it }) { Text("🎁") }
                        }
                    }
                }
                "inventario" -> {
                    val eq = m.optJSONObject("equipped") ?: JSONObject()
                    val mine = owned().mapNotNull { o -> item(o.optString("itemId"))?.let { it to o.optInt("serial") } }
                    item { InvPreview(vm, eq) }
                    item {
                        val show = m.optJSONArray("showcase")?.let { a -> (0 until a.length()).map { a.optString(it) } } ?: emptyList()
                        Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                            Text("Vitrine do perfil (até 3 itens)", fontWeight = FontWeight.SemiBold)
                            if (mine.isEmpty()) Text("Você ainda não tem itens.", color = ZMuted, fontSize = 13.sp)
                            for ((x, _) in mine) {
                                val xid = x.optString("id"); val on = xid in show
                                Row(Modifier.fillMaxWidth().clickable {
                                    val next = if (on) show - xid else show + xid
                                    if (next.size > 3) { NativeMedia.toast("A vitrine mostra até 3 itens."); return@clickable }
                                    act("/api/items/showcase", JSONObject().put("ids", JSONArray(next))) { "Vitrine atualizada." }
                                }, verticalAlignment = Alignment.CenterVertically) { Checkbox(on, null); Text(x.optString("name"), fontSize = 14.sp) }
                            }
                        }
                    }
                    val sl = c.optJSONArray("slots") ?: JSONArray()
                    for (i in 0 until sl.length()) {
                        val s = sl.optJSONObject(i) ?: continue; val sid = s.optString("id"); val cur = eq.optString(sid)
                        val own = mine.filter { it.first.optString("slot") == sid }
                        item(key = "slot-$sid") {
                            Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    Text(s.optString("name"), fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                                    if (cur.isNotEmpty()) TextButton(onClick = { act("/api/items/equip", JSONObject().put("slot", sid).put("itemId", "")) { "Tirado." } }) { Text("Tirar") }
                                }
                                if (own.isEmpty()) Text("Nenhum. Veja na Loja.", color = ZMuted, fontSize = 13.sp, modifier = Modifier.clickable { slot = sid; region = ""; tab = "loja" })
                                else Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    for ((x, ser) in own) {
                                        val xid = x.optString("id"); val on = cur == xid
                                        Column(Modifier.width(84.dp).clip(RoundedCornerShape(12.dp)).border(2.dp, if (on) ZAccent else Color.Transparent, RoundedCornerShape(12.dp)).background(ZBg)
                                            .clickable { act("/api/items/equip", JSONObject().put("slot", sid).put("itemId", if (on) "" else xid)) { if (on) "Tirado." else "Equipado!" } }.padding(6.dp),
                                            horizontalAlignment = Alignment.CenterHorizontally) {
                                            ItemArt(xid, if (xid.startsWith("banner.")) 72 else 48)
                                            Text(x.optString("name") + (if (ser > 0) " #$ser" else ""), fontSize = 10.sp, maxLines = 2, color = if (on) ZAccent else ZText)
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                else -> item { Ledger() }
            }
            item { Text("Comprar pérolas com dinheiro fica na versão web (vyronbr.com.br), não no app do celular.", color = ZMuted, fontSize = 11.sp, modifier = Modifier.padding(vertical = 10.dp)) }
        }
    }
    ask?.let { it ->
        val price = it.optLong("price")
        AlertDialog(onDismissRequest = { ask = null }, title = { Text("Comprar " + it.optString("name")) },
            text = { Text("Custa ${num(price)} pérolas. Você fica com ${num(pearls - price)}." + if (it.optBoolean("limited")) " Edição limitada: você recebe o próximo número livre." else "") },
            confirmButton = { Button(onClick = { val id = it.optString("id"); val nm = it.optString("name"); ask = null
                act("/api/items/buy", JSONObject().put("itemId", id)) { r -> "✨ $nm" + (if (r.optInt("serial") > 0) " Nº %03d".format(r.optInt("serial")) else "") + " é seu! Equipe no Inventário." } }) { Text("Comprar") } },
            dismissButton = { TextButton(onClick = { ask = null }) { Text("Cancelar") } })
    }
    giftOf?.let { it ->
        var to by remember { mutableStateOf("") }; var note by remember { mutableStateOf("") }
        AlertDialog(onDismissRequest = { giftOf = null }, title = { Text("🎁 Presentear: " + it.optString("name")) }, text = {
            Column {
                Text("Custa 🫧 ${num(it.optLong("price"))} do seu saldo (você tem ${num(pearls)})." + (gift?.let { g -> " Você ainda pode mandar ${g.optInt("giftsLeft")} presente(s) hoje." } ?: ""), fontSize = 13.sp, color = ZMuted)
                OutlinedTextField(to, { to = it.take(40) }, label = { Text("Para quem (@usuario)") }, singleLine = true, modifier = Modifier.padding(top = 8.dp))
                OutlinedTextField(note, { note = it.take(120) }, label = { Text("Recado (opcional)") }, singleLine = true)
            }
        }, confirmButton = { Button(enabled = to.isNotBlank(), onClick = { val id = it.optString("id"); val nm = it.optString("name"); val who = to.trim(); giftOf = null
            act("/api/items/gift-buy", JSONObject().put("itemId", id).put("toUsername", who).put("note", note.trim())) { "🎁 $nm foi para @" + who.removePrefix("@") + "!" } }) { Text("🎁 Presentear") } },
            dismissButton = { TextButton(onClick = { giftOf = null }) { Text("Cancelar") } })
    }
    prem?.let { isGift ->
        var months by remember { mutableStateOf(1) }; var to by remember { mutableStateOf("") }; var note by remember { mutableStateOf("") }
        val per = gift?.optLong("premiumPearls30") ?: 0L
        AlertDialog(onDismissRequest = { prem = null }, title = { Text(if (isGift) "🎁 Dar Premium de presente" else "💎 Premium com pérolas") }, text = {
            Column {
                Text("Sai do seu saldo (você tem 🫧 ${num(pearls)}). Se a pessoa já tem Premium, os dias se somam.", fontSize = 13.sp, color = ZMuted)
                Row(Modifier.padding(top = 8.dp).horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for (mo in listOf(1, 3, 6, 12)) ZChip((if (mo == 1) "1 mês" else "$mo meses") + " · " + num(per * mo), months == mo) { months = mo }
                }
                if (isGift) {
                    OutlinedTextField(to, { to = it.take(40) }, label = { Text("Para quem (@usuario)") }, singleLine = true, modifier = Modifier.padding(top = 8.dp))
                    OutlinedTextField(note, { note = it.take(120) }, label = { Text("Recado (opcional)") }, singleLine = true)
                }
            }
        }, confirmButton = { Button(enabled = !isGift || to.isNotBlank(), onClick = { val who = to.trim(); val mo = months; prem = null
            act("/api/items/premium", JSONObject().put("months", mo).put("toUsername", if (isGift) who else JSONObject.NULL).put("note", if (isGift) note.trim() else "")) {
                if (isGift) "🎁 Premium enviado para @" + who.removePrefix("@") + "!" else "💎 Premium ativo!" } }) { Text(if (isGift) "🎁 Presentear" else "💎 Ativar") } },
            dismissButton = { TextButton(onClick = { prem = null }) { Text("Cancelar") } })
    }
    cert?.let { (id, ser) -> CertificateDialog(id, ser) { cert = null } }
}

@Composable
private fun ItemCard(it: JSONObject, foot: @Composable RowScope.() -> Unit) {
    val ctx = LocalContext.current
    val (rl, rc) = VyArt.rarity(ctx, it.optString("rarity"))
    val id = it.optString("id")
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).border(1.dp, rc.copy(alpha = .5f), RoundedCornerShape(14.dp)).padding(12.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.clip(RoundedCornerShape(12.dp)).background(ZBg).padding(6.dp)) { ItemArt(id, if (id.startsWith("banner.")) 120 else 64) }
            Column(Modifier.padding(start = 12.dp).weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (it.optBoolean("featured") || it.optBoolean("isNew")) Text(if (it.optBoolean("featured")) "⭐ " else "✨ ", fontSize = 12.sp)
                    Text(it.optString("name"), fontWeight = FontWeight.Bold, fontSize = 15.sp)
                }
                Text(rl + (if (it.optBoolean("unique")) " · 1 DE 1" else if (it.optBoolean("limited")) " · EDIÇÃO LIMITADA" else "") + (it.optString("tag").takeIf { t -> t.isNotEmpty() }?.let { t -> " · $t" } ?: ""),
                    color = rc, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                Text(it.optString("desc"), color = ZMuted, fontSize = 12.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically, content = foot)
    }
}

@Composable
private fun InvPreview(vm: NativeVm, eq: JSONObject) {
    val me = vm.me
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard)) {
        val banner = eq.optString("banner")
        if (banner.isNotEmpty()) BoxWithConstraints(Modifier.fillMaxWidth()) { ItemArt(banner, maxWidth.value.toInt()) }
        Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(64.dp), contentAlignment = Alignment.Center) {
                Box(Modifier.size(46.dp).clip(CircleShape).background(Color(0xFF1B3358)), contentAlignment = Alignment.Center) { Text(NText.initials(me?.name ?: "V"), fontWeight = FontWeight.Bold) }
                val fr = eq.optString("frame"); if (fr.isNotEmpty()) ItemArt(fr, 64)
            }
            Column(Modifier.padding(start = 10.dp).weight(1f)) {
                Text(me?.name ?: "", fontWeight = FontWeight.Bold, color = if (eq.optString("name").isNotEmpty()) ZAccent else ZText)
                val b = eq.optString("badge"); if (b.isNotEmpty()) ItemArt(b, 20)
                Text("@" + (me?.username ?: ""), color = ZMuted, fontSize = 12.sp)
            }
            val pet = eq.optString("pet"); if (pet.isNotEmpty()) ItemArt(pet, 52)
        }
        Text("Olá, tripulação! 🚀🌊", fontSize = 13.sp, modifier = Modifier.padding(start = 12.dp, bottom = 12.dp).clip(RoundedCornerShape(12.dp))
            .background(if (eq.optString("bubble").isNotEmpty()) ZAccent.copy(alpha = .25f) else Color(0xFF1B3358)).padding(horizontal = 10.dp, vertical = 6.dp))
    }
}

@Composable
private fun Ledger() {
    val ctx = LocalContext.current
    var rows by remember { mutableStateOf<JSONArray?>(null) }
    var err by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { try { rows = VyHttp.arr(ctx, "/api/items/ledger") } catch (e: Exception) { err = e.message ?: "Não deu." } }
    val r = rows
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
        if (r == null) { if (err.isNotEmpty()) Text(err, color = ZMuted) else CircularProgressIndicator(color = ZAccent); return@Column }
        if (r.length() == 0) Text("Nenhuma movimentação ainda. Pegue as pérolas do dia! 🎁", color = ZMuted)
        for (i in 0 until r.length()) {
            val l = r.optJSONObject(i) ?: continue; val d = l.optLong("delta")
            Row(Modifier.fillMaxWidth().padding(vertical = 4.dp)) {
                Column(Modifier.weight(1f)) {
                    Text(REASON[l.optString("reason")] ?: l.optString("reason"), fontSize = 14.sp)
                    Text(dt(l.optString("at")), color = ZMuted, fontSize = 11.sp)
                }
                Text((if (d > 0) "+" else "") + num(d), color = if (d < 0) ZRed else ZGreen, fontWeight = FontWeight.Bold)
            }
        }
    }
}

@Composable
private fun CertificateDialog(id: String, serial: Int, close: () -> Unit) {
    val ctx = LocalContext.current
    var c by remember { mutableStateOf<JSONObject?>(null) }
    var err by remember { mutableStateOf("") }
    LaunchedEffect(id, serial) { try { c = VyHttp.obj(ctx, "/api/items/unique/" + java.net.URLEncoder.encode(id, "UTF-8") + "?serial=" + maxOf(1, serial)) } catch (e: Exception) { err = e.message ?: "Não deu." } }
    AlertDialog(onDismissRequest = close, confirmButton = { TextButton(onClick = close) { Text("Fechar") } }, title = { Text("📜 Certificado") }, text = {
        val o = c
        if (o == null) { Text(err.ifEmpty { "Carregando…" }); return@AlertDialog }
        val it = o.optJSONObject("item") ?: JSONObject()
        val (rl, rc) = VyArt.rarity(ctx, it.optString("rarity"))
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            ItemArt(it.optString("id"), 110)
            Text(rl + " · " + (if (o.optInt("copies") == 1) "1 DE 1" else "Nº ${o.optInt("serial")} de ${o.optInt("copies")}"), color = rc, fontWeight = FontWeight.Bold, fontSize = 12.sp)
            Text(it.optString("name"), fontWeight = FontWeight.Bold, fontSize = 18.sp)
            Text(it.optString("desc"), color = ZMuted, fontSize = 13.sp)
            o.optJSONObject("owner")?.let { w -> Text("Pertence a " + w.optString("name") + " (@" + w.optString("username") + ")", fontSize = 13.sp, modifier = Modifier.padding(top = 8.dp)) }
            val hist = o.optJSONArray("history")
            if (hist != null) for (i in 0 until minOf(hist.length(), 8)) { val h = hist.optJSONObject(i) ?: continue
                Text("• " + dt(h.optString("at")) + " — " + h.optString("name").ifEmpty { h.optString("who") }, color = ZMuted, fontSize = 11.sp) }
        }
    })
}

// ───────────────────────────── Minhas compras ─────────────────────────────

@Composable
fun PurchasesScreen(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var rows by remember { mutableStateOf<JSONArray?>(null) }
    var err by remember { mutableStateOf("") }
    var rev by remember { mutableStateOf(0) }
    var text by remember { mutableStateOf<Pair<String, String>?>(null) }   // título, texto (entrega)
    var transcript by remember { mutableStateOf<JSONArray?>(null) }
    var review by remember { mutableStateOf<JSONObject?>(null) }
    LaunchedEffect(rev) { try { rows = VyHttp.arr(ctx, "/api/shop/me/purchases") } catch (e: Exception) { err = e.message ?: "Não deu." } }
    ZScreen("🛍️ Minhas compras", close) {
        val r = rows
        if (r == null) { Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { if (err.isNotEmpty()) Text(err, color = ZMuted) else CircularProgressIndicator(color = ZAccent) }; return@ZScreen }
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item { Text("Tudo o que você pediu nas lojas dos servidores — com a conversa do ticket guardada. O pagamento é sempre combinado direto com a loja: o VYRON não cobra nem recebe nada.", color = ZMuted, fontSize = 12.sp) }
            if (r.length() == 0) item { Text("Você ainda não comprou em nenhuma loja. Quando um servidor tiver loja, é só apertar \"Comprar\" no cartão do produto.", color = ZMuted) }
            items((0 until r.length()).mapNotNull { r.optJSONObject(it) }, key = { it.optLong("id") }) { t ->
                val num4 = "%04d".format(t.optInt("number"))
                Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                    Row { Text(t.optString("productName").ifEmpty { "Pedido" }, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f)); Text(t.optString("amount"), color = ZAccent) }
                    Text(t.optString("shop").ifEmpty { t.optString("server") } + " • ticket nº $num4 • " + dt(t.optString("createdAt")), color = ZMuted, fontSize = 12.sp)
                    val open = t.optString("status") == "open"; val sold = t.optBoolean("sold")
                    Text(when { open && sold -> "vendido • em atendimento"; open -> "em atendimento"; sold -> "concluída"; else -> "fechada" } +
                        (t.optJSONObject("review")?.let { "  " + "★".repeat(it.optInt("stars")) } ?: ""), color = if (sold) ZGreen else ZMuted, fontSize = 12.sp)
                    Row(Modifier.padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (open && t.optInt("channelId") > 0) Button(onClick = { close(); vm.openServer(t.optInt("serverId"), t.optInt("channelId")) }) { Text("Abrir ticket") }
                        if (t.optBoolean("hasTranscript")) OutlinedButton(onClick = { scope.launch { try { transcript = VyHttp.arr(ctx, "/api/shop/tickets/${t.optLong("id")}/transcript") } catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } } }) { Text("Conversa") }
                        if (t.optBoolean("delivered")) OutlinedButton(onClick = { scope.launch { try { val d = VyHttp.obj(ctx, "/api/shop/tickets/${t.optLong("id")}/delivery"); text = ("Sua entrega" + d.optString("product").let { if (it.isNotEmpty()) " — $it" else "" }) to d.optString("text") } catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } } }) { Text("Entrega") }
                        if (t.optBoolean("canReview")) OutlinedButton(onClick = { review = t }) { Text("Avaliar") }
                    }
                }
            }
        }
    }
    text?.let { (t, body) -> TextDialog(t, body, copy = true) { text = null } }
    transcript?.let { tr ->
        AlertDialog(onDismissRequest = { transcript = null }, confirmButton = { TextButton(onClick = { transcript = null }) { Text("Fechar") } }, title = { Text("Conversa do ticket") }, text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                if (tr.length() == 0) Text("Sem mensagens.", color = ZMuted)
                for (i in 0 until tr.length()) { val m = tr.optJSONObject(i) ?: continue
                    Text(m.optString("user") + " • " + dt(m.optString("at")), color = ZMuted, fontSize = 11.sp, modifier = Modifier.padding(top = 6.dp))
                    Text(m.optString("text") + (if (m.optString("file").isNotEmpty()) "\n📎 " + m.optString("file") else ""), fontSize = 14.sp) }
            }
        })
    }
    review?.let { t -> ReviewDialog(t.optLong("id"), t.optString("productName"), { review = null }) { review = null; rev++ } }
}

@Composable
fun TextDialog(title: String, body: String, copy: Boolean = false, close: () -> Unit) {
    val ctx = LocalContext.current
    AlertDialog(onDismissRequest = close, title = { Text(title) }, text = { Text(body, modifier = Modifier.verticalScroll(rememberScrollState())) },
        confirmButton = { TextButton(onClick = close) { Text("Fechar") } },
        dismissButton = { if (copy) TextButton(onClick = { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("VYRON", body)); NativeMedia.toast("Copiado.") }) { Text("Copiar") } })
}

@Composable
private fun ReviewDialog(ticket: Long, product: String, close: () -> Unit, done: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var stars by remember { mutableStateOf(5) }
    var comment by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    AlertDialog(onDismissRequest = close, title = { Text("Avaliar a compra") }, text = {
        Column {
            Text(product, color = ZMuted)
            Row { for (n in 1..5) Text("★", fontSize = 34.sp, color = if (n <= stars) Color(0xFFFFD166) else ZMuted, modifier = Modifier.clickable { stars = n }.padding(4.dp)) }
            OutlinedTextField(comment, { comment = it.take(1000) }, label = { Text("Comentário (opcional)") }, minLines = 2)
        }
    }, confirmButton = { Button(enabled = !busy, onClick = { busy = true; scope.launch {
        try { VyHttp.post(ctx, "/api/shop/tickets/$ticket/review", JSONObject().put("stars", stars).put("comment", comment.trim())); NativeMedia.toast("Obrigado! A avaliação foi publicada."); done() }
        catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } finally { busy = false } } }) { Text("Publicar avaliação") } },
        dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

// ───────────────────────────── cartão da loja no chat ─────────────────────────────

object VyStaff {
    private val map = ConcurrentHashMap<Int, Boolean>()
    /** quem pode os botões da equipe (marcar vendido, fechar...) — só para mostrar; o servidor confere de novo */
    suspend fun isStaff(c: Context, sid: Int, myId: Int): Boolean {
        if (sid <= 0) return false
        map[sid]?.let { return it }
        val ok = try {
            val a = VyHttp.arr(c, "/api/servers/$sid/members")
            val me = (0 until a.length()).mapNotNull { a.optJSONObject(it) }.firstOrNull { it.optInt("userId") == myId }
            me != null && (me.optString("role") in setOf("Owner", "Admin", "Moderator") || (me.optLong("permissions") and 2L) != 0L)
        } catch (e: Exception) { false }
        map[sid] = ok; return ok
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ShopCard(vm: NativeVm, m: NMsg) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val c = remember(m.cardJson) { try { JSONObject(m.cardJson) } catch (e: Exception) { JSONObject() } }
    val staff by produceState(false, vm.serverId) { value = vm.view == "channel" && VyStaff.isStaff(ctx, vm.serverId, vm.me?.id ?: 0) }
    var dlg by remember { mutableStateOf<Pair<String, String>?>(null) }
    var dispute by remember { mutableStateOf(false) }
    var confirmClose by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    val kind = c.optString("kind").filter { it in 'a'..'z' }
    fun press(a: String, body: JSONObject = JSONObject()) {
        if (busy) return
        if (a == "copypix") { (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("Pix", c.optJSONObject("pix")?.optString("code") ?: "")); NativeMedia.toast("Código Pix copiado."); return }
        busy = true
        scope.launch {
            try {
                val r = VyHttp.post(ctx, "/api/messages/${m.id}/card/" + java.net.URLEncoder.encode(if (a == "ref") "ref" else a, "UTF-8"), body) as? JSONObject ?: JSONObject()
                when {
                    a == "dispute" -> NativeMedia.toast("Disputa aberta. A equipe do VYRON vai analisar a conversa.")
                    a == "terms" -> dlg = "Termos da loja" to r.optString("text")
                    a == "reveal" -> dlg = ("Sua entrega" + r.optString("product").let { if (it.isNotEmpty()) " — $it" else "" }) to r.optString("text")
                    a == "ref" -> dlg = "Convite de indicação" to (r.optString("url").ifEmpty { r.optString("link") }.ifEmpty { r.optString("code") } + "\n\n" + r.optString("text")).trim()
                    a == "watch" -> NativeMedia.toast(if (r.optBoolean("watching")) "Pronto! Você recebe um aviso quando voltar ao estoque ou baixar de preço." else "Aviso desligado.")
                    a == "pix" -> NativeMedia.toast("Pix gerado logo abaixo.")
                    r.optInt("openChannelId") > 0 -> {
                        vm.openServer(r.optInt("serverId"), r.optInt("openChannelId"))
                        if (a == "call") NativeMedia.toast("Sala de atendimento aberta: só você e a equipe.")
                        else if (a != "join" && !r.optBoolean("existing")) NativeMedia.toast("Ticket aberto! A equipe da loja responde por aqui.")
                    }
                    a == "sold" -> NativeMedia.toast("Venda marcada. O cliente já pode avaliar.")
                    a == "close" -> NativeMedia.toast("Ticket fechado.")
                }
            } catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } finally { busy = false }
        }
    }
    Column(Modifier.padding(top = 4.dp).widthIn(max = 340.dp).clip(RoundedCornerShape(12.dp)).background(ZCard).border(1.dp, ZAccent.copy(alpha = .35f), RoundedCornerShape(12.dp)).padding(12.dp)) {
        val img = c.optString("image")
        if (img.startsWith("/media/") || img.startsWith("/api/")) {
            val bmp by produceState<ImageBitmap?>(null, img) { value = VyImages.load(ctx, img, 600) }
            bmp?.let { Image(it, null, Modifier.fillMaxWidth().heightIn(max = 180.dp).clip(RoundedCornerShape(8.dp)), contentScale = ContentScale.Crop) }
        }
        if (c.optString("title").isNotEmpty()) Text(c.optString("title"), fontWeight = FontWeight.Bold, fontSize = 16.sp, color = if (kind == "review") Color(0xFFFFD166) else ZText)
        if (c.optString("price").isNotEmpty()) Text(c.optString("price") + (c.optString("stock").takeIf { it.isNotEmpty() }?.let { "  $it" } ?: ""), color = ZAccent, fontWeight = FontWeight.Bold)
        if (c.optString("text").isNotEmpty()) Text(c.optString("text"), fontSize = 14.sp, modifier = Modifier.padding(top = 4.dp))
        c.optJSONObject("pix")?.optString("code")?.takeIf { it.isNotEmpty() }?.let { code ->
            val qr = c.optJSONObject("pix")?.optString("qr") ?: ""
            if (Regex("^data:image/png;base64,[A-Za-z0-9+/=]+$").matches(qr)) {
                val b = remember(qr) { try { val raw = android.util.Base64.decode(qr.substringAfter(","), 0); android.graphics.BitmapFactory.decodeByteArray(raw, 0, raw.size)?.asImageBitmap() } catch (e: Exception) { null } }
                b?.let { Image(it, "QR Code Pix", Modifier.size(170.dp).padding(top = 6.dp).background(Color.White)) }
            }
            Text(code, fontSize = 11.sp, color = ZMuted, maxLines = 3, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 4.dp))
        }
        val f = c.optJSONArray("fields")
        if (f != null) for (i in 0 until minOf(10, f.length())) { val p = f.optJSONArray(i) ?: continue
            Row(Modifier.padding(top = 2.dp)) { Text(p.optString(0) + ": ", color = ZMuted, fontSize = 12.sp); Text(p.optString(1), fontSize = 12.sp, fontWeight = FontWeight.SemiBold) } }
        val bs = c.optJSONArray("buttons")
        val btns = if (bs == null) emptyList() else (0 until bs.length()).mapNotNull { bs.optJSONObject(it) }.filter { !it.optBoolean("staff") || staff }.take(5)
        if (btns.isNotEmpty()) FlowRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            for (b in btns) {
                val a = b.optString("a"); val st = b.optString("style")
                val col = when (st) { "primary" -> ZAccent; "success" -> ZGreen; "danger" -> ZRed; else -> Color(0xFF1B3358) }
                Button(enabled = !busy, onClick = { when (a) { "dispute" -> dispute = true; "close" -> confirmClose = true; else -> press(a) } }, colors = ButtonDefaults.buttonColors(containerColor = col,
                    contentColor = if (st == "primary" || st == "success") Color(0xFF04201E) else Color.White), contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) { Text(b.optString("label").ifEmpty { a }, fontSize = 13.sp) }
            }
        }
        if (c.optString("footer").isNotEmpty()) Text(c.optString("footer"), color = ZMuted, fontSize = 11.sp, modifier = Modifier.padding(top = 6.dp))
    }
    dlg?.let { (t, b) -> TextDialog(t, b, copy = t != "Termos da loja") { dlg = null } }
    if (confirmClose) AlertDialog(onDismissRequest = { confirmClose = false }, title = { Text("Fechar ticket") }, text = { Text("A conversa fica guardada em \"Minhas compras\" e o canal do ticket some. Fechar?") },
        confirmButton = { Button(colors = ButtonDefaults.buttonColors(containerColor = ZRed), onClick = { confirmClose = false; press("close") }) { Text("Fechar ticket") } },
        dismissButton = { TextButton(onClick = { confirmClose = false }) { Text("Cancelar") } })
    if (dispute) {
        var why by remember { mutableStateOf("") }
        AlertDialog(onDismissRequest = { dispute = false }, title = { Text("Abrir disputa") }, text = {
            Column {
                Text("A conversa deste ticket fica guardada como prova e a equipe do VYRON é avisada para mediar. Use quando houver golpe, cobrança indevida ou produto não entregue.", fontSize = 13.sp)
                OutlinedTextField(why, { why = it.take(500) }, label = { Text("O que aconteceu") }, minLines = 2, modifier = Modifier.padding(top = 8.dp))
            }
        }, confirmButton = { Button(colors = ButtonDefaults.buttonColors(containerColor = ZRed), onClick = { dispute = false; press("dispute", JSONObject().put("reason", why.trim())) }) { Text("Abrir disputa") } },
            dismissButton = { TextButton(onClick = { dispute = false }) { Text("Cancelar") } })
    }
}

// ───────────────────────────── Jogos ─────────────────────────────

@Composable
fun GamesScreen(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var d by remember { mutableStateOf<JSONObject?>(null) }
    var err by remember { mutableStateOf("") }
    var rev by remember { mutableStateOf(0) }
    var allow by remember { mutableStateOf<JSONObject?>(null) }
    LaunchedEffect(rev) { try { d = VyHttp.obj(ctx, "/api/games") } catch (e: Exception) { err = e.message ?: "Não deu." } }
    ZScreen("🕹️ Jogos", close, actions = { d?.let { Text("🫧 " + num(it.optLong("balance")), fontWeight = FontWeight.Bold, modifier = Modifier.padding(end = 14.dp)) } }) {
        val o = d
        if (o == null) { Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { if (err.isNotEmpty()) Text(err, color = ZMuted) else CircularProgressIndicator(color = ZAccent) }; return@ZScreen }
        val gs = o.optJSONArray("games") ?: JSONArray()
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (gs.length() == 0) item { Text("Nenhum jogo ainda. Volte em breve!", color = ZMuted) }
            items((0 until gs.length()).mapNotNull { gs.optJSONObject(it) }, key = { it.optString("slug") }) { g ->
                Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        val ic = g.optString("iconUrl")
                        val bmp by produceState<ImageBitmap?>(null, ic) { if (ic.startsWith("https://") || ic.startsWith("/")) value = VyImages.load(ctx, ic, 160) }
                        Box(Modifier.size(54.dp).clip(RoundedCornerShape(12.dp)).background(ZBg), contentAlignment = Alignment.Center) { bmp?.let { Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) } ?: Text("🎮", fontSize = 26.sp) }
                        Column(Modifier.padding(start = 12.dp).weight(1f)) {
                            Text(g.optString("name"), fontWeight = FontWeight.Bold, fontSize = 16.sp)
                            Text(g.optString("description"), color = ZMuted, fontSize = 12.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
                            Text(listOfNotNull(if (g.optBoolean("canRoom")) "👥 joga com a sala" else null, if (g.optBoolean("canSpend")) "🔱 usa pérolas" else null, if (g.optBoolean("canEarn")) "🎁 dá pérolas" else null).joinToString("  "), fontSize = 11.sp, color = ZAccent)
                        }
                    }
                    Row(Modifier.padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                        // o jogo roda no site DELE, numa janela isolada da página (ela é quem faz a ponte segura com o VYRON)
                        Button(onClick = { close(); vm.openWeb.tryEmit("#/jogos/" + g.optString("slug")) }) { Text("Jogar") }
                        if (g.optBoolean("canSpend")) TextButton(onClick = { allow = g }) {
                            Text("⚙ Limite: " + if (g.isNull("allowance")) "não definido" else if (g.optLong("allowance") > 0) num(g.optLong("allowance")) + "/dia" else "sempre perguntar", fontSize = 12.sp)
                        }
                    }
                }
            }
        }
    }
    allow?.let { g ->
        var v by remember { mutableStateOf(if (g.isNull("allowance")) "" else g.optLong("allowance").toString()) }
        AlertDialog(onDismissRequest = { allow = null }, title = { Text("Quanto " + g.optString("name") + " pode gastar por dia") }, text = {
            Column {
                Text("Até esse limite o jogo desconta sozinho; acima dele, o VYRON pergunta antes. 0 = sempre perguntar.", fontSize = 13.sp, color = ZMuted)
                OutlinedTextField(v, { v = it.filter { c -> c.isDigit() }.take(7) }, label = { Text("Pérolas por dia") }, singleLine = true, modifier = Modifier.padding(top = 8.dp))
            }
        }, confirmButton = { Button(onClick = { val n = v.toLongOrNull() ?: 0L; val slug = g.optString("slug"); allow = null
            scope.launch { try { VyHttp.call(ctx, "PUT", "/api/games/" + java.net.URLEncoder.encode(slug, "UTF-8") + "/allowance", JSONObject().put("perDay", n)); NativeMedia.toast("Limite salvo."); rev++ } catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } } }) { Text("Salvar") } },
            dismissButton = { TextButton(onClick = { allow = null }) { Text("Cancelar") } })
    }
}

// ───────────────────────────── Steam ─────────────────────────────

private val STEAM_PROBLEM = mapOf("private" to "O seu perfil da Steam está privado: só o nível aparece. Na Steam, deixe Detalhes de jogos = Público.",
    "gone" to "Não achamos mais a sua conta da Steam. Conecte de novo.", "error" to "A Steam não respondeu da última vez. Tentamos de novo daqui a pouco.")

@Composable
fun SteamScreen(close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var me by remember { mutableStateOf<JSONObject?>(null) }
    var ch by remember { mutableStateOf<JSONObject?>(null) }
    var err by remember { mutableStateOf("") }
    var rev by remember { mutableStateOf(0) }
    var waiting by remember { mutableStateOf(false) }
    var off by remember { mutableStateOf(false) }
    LaunchedEffect(rev) {
        try { me = VyHttp.obj(ctx, "/api/steam/me"); ch = try { VyHttp.obj(ctx, "/api/steam/challenges") } catch (e: Exception) { null } } catch (e: Exception) { err = e.message ?: "Não deu." }
    }
    // voltou do site da Steam: confere de novo
    val owner = androidx.compose.ui.platform.LocalLifecycleOwner.current
    DisposableEffect(owner) {
        val obs = androidx.lifecycle.LifecycleEventObserver { _, e -> if (e == androidx.lifecycle.Lifecycle.Event.ON_RESUME && waiting) { waiting = false; rev++ } }
        owner.lifecycle.addObserver(obs); onDispose { owner.lifecycle.removeObserver(obs) }
    }
    fun go(block: suspend () -> Unit) { scope.launch { try { block() } catch (e: Exception) { NativeMedia.toast(e.message ?: "Não deu.") } } }
    ZScreen("🎮 Steam", close) {
        val m = me
        if (m == null) { Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { if (err.isNotEmpty()) Text(err, color = ZMuted) else CircularProgressIndicator(color = ZAccent) }; return@ZScreen }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (!m.optBoolean("enabled")) { Text("A integração com a Steam não está disponível agora.", color = ZMuted); return@Column }
            if (!m.optBoolean("linked")) {
                Text("Mostre seus jogos, horas e conquistas no seu perfil do VYRON.", color = ZMuted)
                Button(onClick = { go { val r = VyHttp.post(ctx, "/api/steam/start") as? JSONObject; val u = r?.optString("url") ?: ""
                    if (u.startsWith("https://steamcommunity.com/")) { waiting = true; ctx.startActivity(android.content.Intent(android.content.Intent.ACTION_VIEW, android.net.Uri.parse(u)).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)) }
                    else NativeMedia.toast("Endereço da Steam inesperado.") } }) { Text("Entrar com a Steam") }
                if (waiting) OutlinedButton(onClick = { waiting = false; rev++ }) { Text("Já entrei") }
                Text("Você entra no site da Steam — o VYRON nunca vê a sua senha, só o seu ID público. Dica: na Steam, deixe Detalhes de jogos = Público.", color = ZMuted, fontSize = 12.sp)
                return@Column
            }
            val c = m.optJSONObject("card") ?: JSONObject(); val p = m.optJSONObject("prefs") ?: JSONObject()
            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(c.optString("persona").ifEmpty { "Conta da Steam" }, fontWeight = FontWeight.Bold)
                    Text("● Conectada" + (if (c.optInt("level") > 0) " · nível ${c.optInt("level")}" else ""), color = ZGreen, fontSize = 12.sp)
                }
                TextButton(onClick = { go { VyHttp.post(ctx, "/api/steam/refresh"); NativeMedia.toast("Dados da Steam atualizados."); rev++ } }) { Text("Atualizar") }
                TextButton(onClick = { off = true }) { Text("Desconectar", color = ZRed) }
            }
            m.optString("problem").takeIf { it.isNotEmpty() }?.let { Text("⚠ " + (STEAM_PROBLEM[it] ?: it), color = Color(0xFFFFD166), fontSize = 13.sp) }
            Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                Text("O que aparece no seu perfil", fontWeight = FontWeight.SemiBold)
                for ((k, t) in listOf("card" to "Cartão Steam no perfil", "games" to "Jogos mais jogados", "achievements" to "Conquistas e a mais rara", "nowPlaying" to "\"Jogando agora\"",
                    "hours" to "Mostrar quantas horas eu jogo", "ranking" to "Participar dos rankings dos meus servidores")) {
                    val on = if (k == "ranking") p.optBoolean(k, true) else p.optBoolean(k)
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        Text(t, fontSize = 14.sp, modifier = Modifier.weight(1f))
                        Switch(on, { v -> go { val b = JSONObject(); for (kk in listOf("card", "games", "achievements", "nowPlaying", "hours", "ranking")) b.put(kk, if (kk == k) v else if (kk == "ranking") p.optBoolean(kk, true) else p.optBoolean(kk))
                            VyHttp.call(ctx, "PUT", "/api/steam/prefs", b); rev++ } })
                    }
                }
            }
            val d = ch
            if (d != null && d.optBoolean("enabled")) Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).padding(12.dp)) {
                Text("🎯 Desafios da semana", fontWeight = FontWeight.SemiBold)
                Text(num(d.optLong("earned")) + " de " + num(d.optLong("cap")) + " pérolas nesta semana", color = ZMuted, fontSize = 12.sp)
                val its = d.optJSONArray("items") ?: JSONArray()
                for (i in 0 until its.length()) { val x = its.optJSONObject(i) ?: continue
                    val goal = maxOf(1, x.optInt("goal")); val pr = x.optInt("progress")
                    Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text(x.optString("title"), fontSize = 14.sp)
                            LinearProgressIndicator(progress = { (pr.toFloat() / goal).coerceIn(0f, 1f) }, modifier = Modifier.fillMaxWidth().padding(top = 3.dp), color = ZAccent, trackColor = Color(0xFF1B3358))
                        }
                        when {
                            x.optBoolean("claimed") -> Text("  ✓ ${x.optInt("reward")} 🫧", color = ZGreen, fontSize = 12.sp)
                            x.optBoolean("done") -> TextButton(onClick = { go { val r = VyHttp.post(ctx, "/api/steam/challenges/" + java.net.URLEncoder.encode(x.optString("id"), "UTF-8") + "/claim") as? JSONObject; NativeMedia.toast(r?.optString("message")?.ifEmpty { null } ?: "Resgatado!"); rev++ } }) { Text("Resgatar +${x.optInt("reward")}") }
                            else -> Text("  +${x.optInt("reward")} 🫧", color = ZMuted, fontSize = 12.sp)
                        }
                    }
                }
            }
        }
    }
    if (off) AlertDialog(onDismissRequest = { off = false }, title = { Text("Desconectar a Steam") }, text = { Text("O cartão Steam sai do seu perfil e tudo o que veio da Steam é apagado do VYRON. Você pode conectar de novo quando quiser.") },
        confirmButton = { Button(colors = ButtonDefaults.buttonColors(containerColor = ZRed), onClick = { off = false; go { VyHttp.call(ctx, "DELETE", "/api/steam"); NativeMedia.toast("Steam desconectada."); rev++ } }) { Text("Desconectar") } },
        dismissButton = { TextButton(onClick = { off = false }) { Text("Cancelar") } })
}

// ───────────────────────────── Ajuda ─────────────────────────────

@Composable
fun HelpScreen(close: () -> Unit) {
    val ctx = LocalContext.current
    ZScreen("❓ Ajuda e termos", close) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text("✔ Você está usando o app do VYRON para Android (versão ${VyHttp.VERSION.substringBefore("-")}).", color = ZGreen)
            for ((t, sub, path) in listOf(Triple("📘 Central de ajuda", "Guia completo das funções, atalhos e como criar bots e webhooks.", "/ajuda/"),
                Triple("📜 Termos de uso", "Regras de uso e como cuidamos dos seus dados (LGPD).", "/termos/"),
                Triple("🍪 Cookies e privacidade", "O que fica guardado no seu aparelho.", "/cookies/"))) {
                Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(ZCard).clickable { openSite(ctx, path) }.padding(14.dp)) {
                    Text(t, fontWeight = FontWeight.SemiBold); Text(sub, color = ZMuted, fontSize = 12.sp)
                }
            }
            Text("Precisa falar com a equipe? Use a conversa 🛟 VYRON na lista de conversas.", color = ZMuted, fontSize = 12.sp)
        }
    }
}
