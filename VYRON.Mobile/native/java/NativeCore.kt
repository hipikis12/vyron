package br.com.vyronbr.app

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.util.LruCache
import android.webkit.CookieManager
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import com.getcapacitor.CapConfig
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import okhttp3.Cookie
import okhttp3.CookieJar
import okhttp3.HttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/*
 * VYRON v7.59 — base das telas nativas (HomeActivity): preferências, a API do servidor, o tempo real, imagens e downloads.
 *
 * Segurança (a mesma regra do resto do app): nenhuma chave nem senha fica no app. A sessão é o MESMO cookie HttpOnly do
 * WebView (CookieManager) — a página e as telas nativas são uma conta só, entrar/sair numa vale para a outra. O cookie só vai
 * para o próprio servidor; arquivos guardados fora (R2) são baixados pelo link assinado SEM o cookie.
 */

/** Liga/desliga das telas nativas e a proteção contra falhas (2 fechamentos seguidos nas telas nativas → volta para a web). */
object NatPrefs {
    private fun p(c: Context) = c.applicationContext.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE)

    /** Telas nativas visíveis agora (o CrashLog usa para saber se o erro foi nelas). */
    @Volatile @JvmStatic var inNative = false
    /** Conversa aberta nas telas nativas ("ch-5", "dm-9"): o aviso dela não aparece por cima de quem já está lendo. */
    @Volatile @JvmStatic var visibleKey = ""

    // v7.78: telas nativas aposentadas — o app abre só a página (o código fica até a próxima limpeza, sem ser usado)
    @JvmStatic fun on(c: Context): Boolean = false
    @JvmStatic fun wanted(c: Context): Boolean = false
    @JvmStatic fun set(c: Context, on: Boolean) { p(c).edit().putBoolean("on", on).putInt("crashes", 0).putBoolean("crashOff", false).apply() }

    /** Chamado pelo CrashLog quando o app fecha com as telas nativas na frente. */
    @JvmStatic fun crashed(c: Context) {
        val pr = p(c); val now = System.currentTimeMillis()
        val first = pr.getLong("crashAt", 0)
        val n = if (now - first > 24 * 3600_000L) 1 else pr.getInt("crashes", 0) + 1
        pr.edit().putInt("crashes", n).putLong("crashAt", if (n == 1) now else first).putBoolean("crashOff", n >= 2).commit()
    }

    /** As telas nativas foram desligadas por falha (avisa uma vez só). */
    @JvmStatic fun takeCrashOff(c: Context): Boolean {
        val pr = p(c); val v = pr.getBoolean("crashOff", false)
        if (v) pr.edit().putBoolean("crashOff", false).apply()
        return v
    }

    fun lastServer(c: Context) = p(c).getInt("server", 0)
    fun lastDm(c: Context) = p(c).getLong("dm", 0)
    fun setLastDm(c: Context, id: Long) { p(c).edit().putLong("dm", id).apply() }
    /** a última coisa aberta foi o Início (conversas/amigos)? */
    fun home(c: Context) = p(c).getBoolean("home", false)
    fun setHome(c: Context, on: Boolean) { p(c).edit().putBoolean("home", on).apply() }
    fun lastChannel(c: Context, server: Int) = p(c).getInt("ch:$server", 0)
    fun setLast(c: Context, server: Int, channel: Int) {
        val e = p(c).edit().putInt("server", server)
        if (channel > 0) e.putInt("ch:$server", channel)
        e.apply()
    }
}

class ApiError(val status: Int, message: String) : IOException(message)

/**
 * v7.63: o último estado das telas nativas guardado no celular (servidores, canais, conversas e as últimas 50 mensagens de
 * cada conversa aberta) — o app abre na hora mostrando isso e atualiza por trás. Fica na pasta privada do app (ninguém
 * mais lê) e é apagado ao sair da conta.
 */
object NatCache {
    private fun dir(c: Context): File { VyCrypt.init(c); return File(c.applicationContext.filesDir, "vynat") }
    private fun name(key: String) = key.replace(Regex("[^A-Za-z0-9_-]"), "_")
    private fun file(c: Context, key: String) = File(dir(c), name(key) + ".v1")   // v7.70: criptografado (VyCrypt)
    private fun old(c: Context, key: String) = File(dir(c), name(key) + ".json")   // até a v7.69: texto aberto
    fun put(c: Context, key: String, text: String) {
        try {
            dir(c).mkdirs(); val f = file(c, key); val tmp = File(f.path + ".tmp")
            tmp.writeBytes(VyCrypt.seal(text.toByteArray(Charsets.UTF_8)))
            if (!tmp.renameTo(f)) { f.writeBytes(tmp.readBytes()); tmp.delete() }
            old(c, key).let { if (it.exists()) VyCrypt.wipe(it) }
        } catch (e: Exception) { }
    }
    fun get(c: Context, key: String): String? = try {
        val f = file(c, key)
        if (f.exists()) VyCrypt.open(f.readBytes())?.toString(Charsets.UTF_8)
        else old(c, key).takeIf { it.exists() }?.let { o -> val t = o.readText(); put(c, key, t); t }   // migra o que estava aberto
    } catch (e: Exception) { null }
    fun arr(c: Context, key: String): JSONArray? = get(c, key)?.let { try { JSONArray(it) } catch (e: Exception) { null } }
    fun json(c: Context, key: String): JSONObject? = get(c, key)?.let { try { JSONObject(it) } catch (e: Exception) { null } }
    fun clear(c: Context) {
        try { dir(c).listFiles()?.forEach { VyCrypt.wipe(it) } } catch (e: Exception) { }
        VyDownloads.clearAudio(c)   // v7.70: sair da conta também apaga os áudios guardados
        VyImages.clearDisk(c)       // v7.71: e as miniaturas guardadas
        VyCrypt.rotate()            // v7.71: e troca a chave de dados
    }
}

/**
 * v7.70 — o que o app guarda no celular (conversas para abrir rápido, áudios já ouvidos) fica CRIPTOGRAFADO com AES-256-GCM.
 * A chave nasce e fica dentro do Android Keystore (no chip de segurança quando o celular tem): não sai do aparelho, não vai
 * para backup e outro app não lê. Copiar a pasta do app não abre nada.
 */
object VyCrypt {
    private const val ALIAS = "vyron_local_v1"
    private val MAGIC = byteArrayOf(0x56, 0x59, 0x45, 0x31)   // "VYE1"
    @Volatile private var cached: java.security.Key? = null

    @Synchronized private fun key(): java.security.Key {
        cached?.let { return it }
        val ks = java.security.KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val k = (ks.getKey(ALIAS, null) as? java.security.Key) ?: run {
            val g = javax.crypto.KeyGenerator.getInstance(android.security.keystore.KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
            g.init(android.security.keystore.KeyGenParameterSpec.Builder(ALIAS, android.security.keystore.KeyProperties.PURPOSE_ENCRYPT or android.security.keystore.KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(android.security.keystore.KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(android.security.keystore.KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256).build())
            g.generateKey()
        }
        cached = k; return k
    }

    /*
     * v7.71 — "envelope": uma chave de dados AES-256 aleatória faz o trabalho pesado DENTRO do app (rápido, sem ir ao chip a
     * cada arquivo); ela só fica gravada EMBRULHADA pela chave do Keystore (vykey.v1). Sem o Keystore deste celular, o arquivo
     * da chave não abre — a proteção é a mesma, só que cifrar/decifrar fica várias vezes mais rápido.
     * Formato novo "VYE2"; os arquivos "VYE1" (v7.70) continuam abrindo. Se o envelope falhar, usa o jeito de antes.
     */
    private val MAGIC2 = byteArrayOf(0x56, 0x59, 0x45, 0x32)   // "VYE2"
    @Volatile private var dir: File? = null
    @Volatile private var data: java.security.Key? = null
    @Volatile private var dataFailed = false
    fun init(c: Context) { if (dir == null) dir = c.applicationContext.filesDir }

    @Synchronized private fun dataKey(): java.security.Key? {
        data?.let { return it }
        if (dataFailed) return null
        val d = dir ?: return null
        return try {
            val f = File(d, "vykey.v1")
            val k: java.security.Key = if (f.exists()) {
                val b = f.readBytes(); val n = b[0].toInt()
                val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
                c.init(javax.crypto.Cipher.UNWRAP_MODE, key(), javax.crypto.spec.GCMParameterSpec(128, b.copyOfRange(1, 1 + n)))
                c.unwrap(b.copyOfRange(1 + n, b.size), "AES", javax.crypto.Cipher.SECRET_KEY)
            } else {
                val g = javax.crypto.KeyGenerator.getInstance("AES"); g.init(256, java.security.SecureRandom())
                val nk = g.generateKey()
                val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
                c.init(javax.crypto.Cipher.WRAP_MODE, key())
                val iv = c.iv; val w = c.wrap(nk)
                val tmp = File(d, "vykey.v1.tmp"); tmp.writeBytes(byteArrayOf(iv.size.toByte()) + iv + w)
                if (!tmp.renameTo(f)) { f.writeBytes(tmp.readBytes()); tmp.delete() }
                nk
            }
            data = k; k
        } catch (e: Exception) { dataFailed = true; null }
    }

    /** sair da conta: a chave de dados é trocada (o que sobrou de antes não abre mais) */
    @Synchronized fun rotate() { data = null; dataFailed = false; dir?.let { wipe(File(it, "vykey.v1")) } }

    fun seal(plain: ByteArray): ByteArray {
        val dk = dataKey()
        val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
        c.init(javax.crypto.Cipher.ENCRYPT_MODE, dk ?: key())
        val iv = c.iv; val body = c.doFinal(plain)
        return (if (dk != null) MAGIC2 else MAGIC) + byteArrayOf(iv.size.toByte()) + iv + body
    }

    /** null = não é deste celular/estragado (o arquivo é ignorado) */
    fun open(sealed: ByteArray): ByteArray? = try {
        val head = if (sealed.size < 6) null else sealed.copyOfRange(0, 4)
        val k: java.security.Key? = when {
            head == null -> null
            head.contentEquals(MAGIC2) -> dataKey()
            head.contentEquals(MAGIC) -> key()
            else -> null
        }
        if (k == null) null
        else {
            val n = sealed[4].toInt(); val iv = sealed.copyOfRange(5, 5 + n)
            val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
            c.init(javax.crypto.Cipher.DECRYPT_MODE, k, javax.crypto.spec.GCMParameterSpec(128, iv))
            c.doFinal(sealed, 5 + n, sealed.size - 5 - n)
        }
    } catch (e: Exception) { null }

    /*
     * v7.71 — áudio em PEDAÇOS ("VYC1"): cada pedaço de 64 KB é cifrado à parte (com o número dele amarrado, não dá para trocar
     * a ordem). Ao tocar de novo, só o pedaço que está tocando é decifrado — o áudio inteiro não vai mais para a memória.
     */
    private val MAGICC = byteArrayOf(0x56, 0x59, 0x43, 0x31)   // "VYC1"
    const val CHUNK = 64 * 1024
    /** grava enquanto baixa: nada aberto vai para o disco */
    fun sealStream(input: java.io.InputStream, out: File, maxBytes: Long): Boolean {
        val k = dataKey() ?: return false
        val tmp = File(out.path + ".tmp")
        try {
            java.io.RandomAccessFile(tmp, "rw").use { raf ->
                raf.setLength(0)
                raf.write(MAGICC); raf.writeInt(CHUNK); raf.writeLong(0L)
                val buf = ByteArray(CHUNK); var idx = 0L; var total = 0L
                while (true) {
                    var got = 0
                    while (got < CHUNK) { val r = input.read(buf, got, CHUNK - got); if (r < 0) break; got += r }
                    if (got == 0) break
                    total += got; if (total > maxBytes) throw IOException("grande demais")
                    val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
                    c.init(javax.crypto.Cipher.ENCRYPT_MODE, k)
                    c.updateAAD(java.nio.ByteBuffer.allocate(8).putLong(idx).array())
                    raf.write(c.iv); raf.write(c.doFinal(buf, 0, got))
                    idx++
                    if (got < CHUNK) break
                }
                raf.seek(8); raf.writeLong(total)
            }
            if (!tmp.renameTo(out)) { out.writeBytes(tmp.readBytes()); tmp.delete() }
            return true
        } catch (e: Exception) { wipe(tmp); return false }
    }
    /** a chave de dados abriu (dá para cifrar em pedaços) */
    fun ready(): Boolean = dataKey() != null
    fun isChunked(f: File): Boolean = try { java.io.FileInputStream(f).use { val h = ByteArray(4); it.read(h) == 4 && h.contentEquals(MAGICC) } } catch (e: Exception) { false }

    /** toca o arquivo em pedaços: decifra só o pedaço pedido (guarda o último na memória) */
    class ChunkSource(f: File) : android.media.MediaDataSource() {
        private val raf = java.io.RandomAccessFile(f, "r")
        private val size: Long; private val chunk: Int
        private val k = dataKey() ?: throw IOException("chave")
        private var curIdx = -1L; private var cur = ByteArray(0)
        init { raf.seek(4); chunk = raf.readInt(); size = raf.readLong() }
        private fun load(i: Long): ByteArray {
            if (i == curIdx) return cur
            val plainLen = minOf(chunk.toLong(), size - i * chunk).toInt()
            raf.seek(16 + i * (12 + chunk + 16))
            val iv = ByteArray(12); raf.readFully(iv)
            val ct = ByteArray(plainLen + 16); raf.readFully(ct)
            val c = javax.crypto.Cipher.getInstance("AES/GCM/NoPadding")
            c.init(javax.crypto.Cipher.DECRYPT_MODE, k, javax.crypto.spec.GCMParameterSpec(128, iv))
            c.updateAAD(java.nio.ByteBuffer.allocate(8).putLong(i).array())
            cur = c.doFinal(ct); curIdx = i; return cur
        }
        @Synchronized override fun readAt(position: Long, buffer: ByteArray, offset: Int, size0: Int): Int {
            if (position >= size) return -1
            return try {
                val i = position / chunk; val b = load(i); val at = (position - i * chunk).toInt()
                val n = minOf(size0, b.size - at); System.arraycopy(b, at, buffer, offset, n); n
            } catch (e: Exception) { -1 }
        }
        override fun getSize(): Long = size
        override fun close() { try { raf.close() } catch (e: Exception) { } }
    }

    /** apaga de vez: escreve zeros por cima antes de apagar (o conteúdo não fica sobrando no armazenamento do app) */
    fun wipe(f: File) {
        try { if (f.isFile && f.length() in 1..(64L * 1024 * 1024)) java.io.RandomAccessFile(f, "rw").use { r -> val z = ByteArray(64 * 1024); var left = r.length(); r.seek(0); while (left > 0) { val n = minOf(left, z.size.toLong()).toInt(); r.write(z, 0, n); left -= n } } } catch (e: Exception) { }
        try { f.delete() } catch (e: Exception) { }
    }
}

/** v7.70: toca áudio direto da memória (decifrado só na hora) — nenhum arquivo aberto no celular */
class BytesSource(private val b: ByteArray) : android.media.MediaDataSource() {
    override fun readAt(position: Long, buffer: ByteArray, offset: Int, size: Int): Int {
        if (position >= b.size) return -1
        val n = minOf(size.toLong(), b.size - position).toInt()
        System.arraycopy(b, position.toInt(), buffer, offset, n); return n
    }
    override fun getSize(): Long = b.size.toLong()
    override fun close() { }
}

/** O cookie da sessão é o do WebView: lê de lá; o que o servidor manda (Set-Cookie cru, com SameSite) volta para lá. */
private object WebCookies : CookieJar {
    override fun saveFromResponse(url: HttpUrl, cookies: List<Cookie>) { /* gravado cru pelo interceptor (mantém SameSite=Strict) */ }
    override fun loadForRequest(url: HttpUrl): List<Cookie> {
        val raw = try { CookieManager.getInstance().getCookie(url.toString()) } catch (e: Exception) { null } ?: return emptyList()
        return raw.split(";").mapNotNull { Cookie.parse(url, it.trim()) }
    }
}

object VyHttp {
    const val VERSION = "7.83.0-web"          // o servidor trata como a página (sessão por cookie, anti-CSRF por cabeçalho)
    const val AGENT = "VYRON-Android/7.83 nativo"
    private val JSON = "application/json; charset=utf-8".toMediaType()
    @Volatile private var base: String? = null

    @Volatile private var cacheDir: File? = null
    fun origin(c: Context): String? {
        if (cacheDir == null) cacheDir = File(c.applicationContext.cacheDir, "vyhttp")
        base?.let { return it }
        val o = CallServer.origin(CapConfig.loadDefault(c.applicationContext).serverUrl)
        base = o; return o
    }

    /** Cliente do próprio servidor: cookie da sessão, Origin e versão (só para o próprio endereço). Não segue redirecionamento. */
    val client: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .apply { cacheDir?.let { d ->
                val k = okhttp3.Cache(d, 60L * 1024 * 1024)
                // v7.70: até a v7.69 o cache guardava também fotos e arquivos das conversas (abertos): limpa uma vez
                val flag = File(d.parentFile, "vyhttp-v2"); if (!flag.exists()) { try { k.evictAll() } catch (e: Exception) { }; try { flag.createNewFile() } catch (e: Exception) { } }
                cache(k)
            } }   // v7.63: ícones e fotos de perfil não baixam de novo
            // v7.70: no disco do celular só fica o que é público (/media/: fotos de perfil, ícones, emojis). Fotos, vídeos, áudios e
            // figurinhas das conversas ficam só na memória enquanto o app está aberto.
            .addNetworkInterceptor { chain ->
                val resp = chain.proceed(chain.request())
                if (chain.request().url.encodedPath.startsWith("/media/")) resp
                else resp.newBuilder().header("Cache-Control", "no-store").removeHeader("Expires").removeHeader("ETag").removeHeader("Last-Modified").build()
            }
            .cookieJar(WebCookies)
            .followRedirects(false).followSslRedirects(false)
            .connectTimeout(15, TimeUnit.SECONDS).readTimeout(60, TimeUnit.SECONDS).writeTimeout(60, TimeUnit.SECONDS)
            .pingInterval(0, TimeUnit.SECONDS)
            .addInterceptor { chain ->
                val req = chain.request()
                val own = base?.let { req.url.toString().startsWith("$it/") } == true
                val b = req.newBuilder().header("User-Agent", AGENT)
                if (own) b.header("X-Vyron-Version", VERSION).header("Origin", base!!)
                val resp = chain.proceed(b.build())
                if (own) {
                    val set = resp.headers("Set-Cookie")
                    if (set.isNotEmpty()) {
                        val cm = CookieManager.getInstance()
                        for (h in set) cm.setCookie(base, h)
                        cm.flush()
                    }
                }
                resp
            }
            .build()
    }

    /** Arquivos guardados fora (link assinado do R2): sem cookie nem cabeçalhos do VYRON. */
    val plain: OkHttpClient by lazy { OkHttpClient.Builder().cookieJar(CookieJar.NO_COOKIES).connectTimeout(15, TimeUnit.SECONDS).readTimeout(60, TimeUnit.SECONDS).build() }

    fun url(c: Context, path: String): String = (origin(c) ?: throw ApiError(0, "Servidor não configurado.")) + path

    fun message(code: Int, body: String): String {
        var t = body.trim()
        try {
            val j = org.json.JSONTokener(t).nextValue()
            t = when (j) { is String -> j; is JSONObject -> j.optString("error", j.optString("message", j.optString("title", ""))); else -> t }
        } catch (e: Exception) { }
        if (t.isEmpty() || t.length > 400 || t.startsWith("<")) t = when (code) {
            0 -> "Sem conexão com o servidor."
            401 -> "Sua sessão terminou. Entre de novo."
            403 -> "Você não tem permissão para isso."
            404 -> "Não encontrado."
            429 -> "Muitas tentativas. Espere um pouco."
            in 500..599 -> "O servidor está com problema agora. Tente de novo."
            else -> "Falha ($code)."
        }
        return t
    }

    /** Chama a API. Devolve JSONObject, JSONArray, String ou null. */
    suspend fun call(c: Context, method: String, path: String, body: Any? = null): Any? = withContext(Dispatchers.IO) {
        val rb = when (body) {
            null -> if (method == "GET" || method == "DELETE") null else "{}".toRequestBody(JSON)
            is JSONObject, is JSONArray -> body.toString().toRequestBody(JSON)
            else -> body.toString().toRequestBody(JSON)
        }
        val req = Request.Builder().url(url(c, path)).method(method, rb).build()
        val resp = try { client.newCall(req).execute() } catch (e: IOException) { throw ApiError(0, "Sem conexão com o servidor.") }
        resp.use { r ->
            val text = r.body?.string() ?: ""
            if (!r.isSuccessful) throw ApiError(r.code, message(r.code, text))
            if (text.isBlank()) null else try { org.json.JSONTokener(text).nextValue() } catch (e: Exception) { text }
        }
    }

    suspend fun get(c: Context, path: String) = call(c, "GET", path)
    suspend fun post(c: Context, path: String, body: Any? = null) = call(c, "POST", path, body)
    suspend fun arr(c: Context, path: String): JSONArray = (get(c, path) as? JSONArray) ?: JSONArray()
    suspend fun obj(c: Context, path: String): JSONObject = (get(c, path) as? JSONObject) ?: JSONObject()

    /**
     * Abre um arquivo do servidor (anexo, miniatura, imagem). Redirecionamento para fora (R2) é seguido SEM o cookie.
     * Quem chama fecha a resposta.
     */
    fun open(c: Context, pathOrUrl: String, store: Boolean = true): Response {
        val u = if (pathOrUrl.startsWith("/")) url(c, pathOrUrl) else pathOrUrl
        val own = origin(c)?.let { u.startsWith("$it/") } == true
        val nostore = okhttp3.CacheControl.Builder().noStore().build()
        val r = (if (own) client else plain).newCall(Request.Builder().url(u).apply { if (!store) cacheControl(nostore) }.build()).execute()
        if (r.code in 300..399) {
            val loc = r.header("Location"); r.close()
            if (loc.isNullOrEmpty()) throw ApiError(r.code, "Arquivo indisponível.")
            val next = r.request.url.resolve(loc)?.toString() ?: throw ApiError(0, "Endereço inválido.")
            val nextOwn = origin(c)?.let { next.startsWith("$it/") } == true
            val r2 = (if (nextOwn) client else plain).newCall(Request.Builder().url(next).apply { if (!store) cacheControl(nostore) }.build()).execute()
            if (!r2.isSuccessful) { val code = r2.code; r2.close(); throw ApiError(code, message(code, "")) }
            return r2
        }
        if (!r.isSuccessful) { val code = r.code; val t = r.body?.string() ?: ""; r.close(); throw ApiError(code, message(code, t)) }
        return r
    }

    fun hasSession(c: Context): Boolean {
        val o = origin(c) ?: return false
        val raw = try { CookieManager.getInstance().getCookie(o) } catch (e: Exception) { null } ?: return false
        return raw.contains("__Host-vyron=") || raw.contains("vyron_dev=")
    }

    fun clearSession(c: Context) {
        val o = origin(c) ?: return
        val cm = CookieManager.getInstance()
        cm.setCookie(o, "__Host-vyron=; Max-Age=0; Path=/; Secure; HttpOnly; SameSite=Strict")
        cm.setCookie(o, "vyron_dev=; Max-Age=0; Path=/; HttpOnly; SameSite=Strict")
        cm.flush()
    }
}

/**
 * Tempo real (protocolo JSON do SignalR por WebSocket — o mesmo do shared/rt.js): eventos do servidor e chamadas ao hub.
 * Reconecta sozinho com espera aleatória (não derruba o servidor quando ele reinicia), ping a cada 15 s e vigia de 35 s.
 */
class VyRealtime(private val ctx: Context, private val scope: CoroutineScope) {
    private val RS = '\u001e'
    val events = MutableSharedFlow<Pair<String, JSONArray>>(extraBufferCapacity = 512)
    val state = MutableStateFlow("disconnected")    // disconnected | connecting | connected
    var onReconnected: (() -> Unit)? = null
    /** v7.63: toda conexão (a primeira também) — para entrar de novo nos grupos do canal/conversa aberto */
    var onConnected: (() -> Unit)? = null
    private var ws: WebSocket? = null
    @Volatile private var stopped = true
    private var attempt = 0
    private var everConnected = false
    private val ids = AtomicInteger(1)
    private val pending = ConcurrentHashMap<String, CompletableDeferred<Any?>>()
    @Volatile private var lastSeen = 0L
    private var timers: Job? = null
    private var retryJob: Job? = null

    fun start() { if (!stopped && ws != null) return; stopped = false; connect() }

    fun stop() {
        stopped = true; timers?.cancel(); retryJob?.cancel()
        ws?.close(1000, null); ws = null
        failPending(); state.value = "disconnected"
    }

    private fun failPending() { for ((_, d) in pending) d.completeExceptionally(IOException("Conexão de tempo real caiu.")); pending.clear() }

    private fun connect() {
        val o = VyHttp.origin(ctx) ?: return
        state.value = "connecting"
        val url = o.replaceFirst("https://", "wss://").replaceFirst("http://", "ws://") + "/hubs/chat?client=android&v=7.74.0"
        var handshake = false
        val buf = StringBuilder()
        val socket = VyHttp.client.newWebSocket(Request.Builder().url(url).build(), object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { webSocket.send("{\"protocol\":\"json\",\"version\":1}$RS") }
            override fun onMessage(webSocket: WebSocket, text: String) {
                lastSeen = System.currentTimeMillis()
                buf.append(text)
                while (true) {
                    val i = buf.indexOf(RS); if (i < 0) break
                    val frame = buf.substring(0, i); buf.delete(0, i + 1)
                    if (frame.isEmpty()) continue
                    val msg = try { JSONObject(frame) } catch (e: Exception) { continue }
                    if (!handshake) {
                        handshake = true
                        if (msg.has("error")) { webSocket.close(1000, null); return }
                        val wasRetry = everConnected
                        attempt = 0; everConnected = true; state.value = "connected"; startTimers(webSocket)
                        scope.launch { onConnected?.invoke() }
                        if (wasRetry) scope.launch { onReconnected?.invoke() }
                        continue
                    }
                    dispatch(webSocket, msg)
                }
            }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = gone(webSocket, code)
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = gone(webSocket, response?.code ?: 0)
        })
        ws = socket
    }

    private fun gone(s: WebSocket, code: Int) {
        if (ws !== s) return
        ws = null; timers?.cancel(); failPending()
        if (stopped || code == 1008 || code == 4401 || code == 401) { state.value = "disconnected"; return }
        state.value = "connecting"
        val delays = longArrayOf(0, 2000, 5000, 10000, 15000, 30000)
        val b = delays[minOf(attempt, delays.size - 1)]
        val wait = if (attempt == 0) (Math.random() * 3000).toLong() else (b * (0.7 + Math.random() * 0.6)).toLong()
        attempt++
        retryJob = scope.launch { delay(wait); if (!stopped && ws == null) connect() }
    }

    private fun startTimers(s: WebSocket) {
        timers?.cancel()
        timers = scope.launch {
            var n = 0
            while (isActive) {
                delay(5000); n++
                if (n % 3 == 0) s.send("{\"type\":6}$RS")
                if (System.currentTimeMillis() - lastSeen > 35000) { s.cancel(); break }
            }
        }
    }

    private fun dispatch(s: WebSocket, m: JSONObject) {
        when (m.optInt("type")) {
            1 -> events.tryEmit(m.optString("target").lowercase() to (m.optJSONArray("arguments") ?: JSONArray()))
            3 -> pending.remove(m.optString("invocationId"))?.let { d ->
                if (m.has("error")) d.completeExceptionally(ApiError(400, m.optString("error"))) else d.complete(if (m.isNull("result")) null else m.opt("result"))
            }
            7 -> s.close(if (m.optBoolean("allowReconnect")) 4000 else 1008, null)
        }
    }

    /** Chama um método do hub e espera a resposta (até 15 s). */
    suspend fun invoke(target: String, vararg args: Any?): Any? {
        val s = ws ?: throw IOException("Sem tempo real agora.")
        val id = ids.getAndIncrement().toString()
        val d = CompletableDeferred<Any?>()
        pending[id] = d
        val a = JSONArray(); for (x in args) a.put(x ?: JSONObject.NULL)
        val ok = s.send(JSONObject().put("type", 1).put("invocationId", id).put("target", target).put("arguments", a).toString() + RS)
        if (!ok) { pending.remove(id); throw IOException("Sem tempo real agora.") }
        return try { withTimeout(15000) { d.await() } } finally { pending.remove(id) }
    }

    /** Sem esperar resposta (digitando...). */
    fun send(target: String, vararg args: Any?) {
        val a = JSONArray(); for (x in args) a.put(x ?: JSONObject.NULL)
        ws?.send(JSONObject().put("type", 1).put("target", target).put("arguments", a).toString() + RS)
    }
}

/** Imagens (avatar, ícone, miniatura, foto inteira) com cache na memória; arquivos do servidor vão com a sessão. */
object VyImages {
    private val cache = object : LruCache<String, ImageBitmap>((Runtime.getRuntime().maxMemory() / 8).toInt()) {
        override fun sizeOf(key: String, value: ImageBitmap) = value.width * value.height * 4
    }
    private val locks = ConcurrentHashMap<String, Mutex>()

    fun cached(key: String, maxPx: Int): ImageBitmap? = cache.get("$key@$maxPx")

    /*
     * v7.71: as miniaturas de fotos das conversas (disk = true) ficam guardadas no celular CRIPTOGRAFADAS (VYE2) — reabrir a
     * conversa mostra na hora, sem baixar de novo. As de mensagens temporárias nunca vão para o disco. Até ~50 MB.
     */
    private fun diskDir(c: Context) = File(c.applicationContext.cacheDir, "vyimg")
    private fun diskFile(c: Context, key: String) = File(diskDir(c), "i-" + key.hashCode().toUInt() + "-" + key.length + ".v1")
    fun clearDisk(c: Context) { try { diskDir(c).listFiles()?.forEach { VyCrypt.wipe(it) } } catch (e: Exception) { } }
    fun forget(c: Context, key: String) { VyCrypt.wipe(diskFile(c, key)) }
    @Volatile private var lastTrim = 0L
    private fun trim(c: Context) {
        if (System.currentTimeMillis() - lastTrim < 60_000) return
        lastTrim = System.currentTimeMillis()
        try {
            val fs = diskDir(c).listFiles()?.sortedBy { it.lastModified() } ?: return
            var total = fs.sumOf { it.length() }
            for (f in fs) { if (total <= 50L * 1024 * 1024) break; total -= f.length(); VyCrypt.wipe(f) }
        } catch (e: Exception) { }
    }

    suspend fun load(c: Context, key: String, maxPx: Int, disk: Boolean = false): ImageBitmap? {
        val k = "$key@$maxPx"
        cache.get(k)?.let { return it }
        val lock = locks.getOrPut(k) { Mutex() }
        return lock.withLock {
            cache.get(k) ?: withContext(Dispatchers.IO) {
                try {
                    VyCrypt.init(c)
                    val df = if (disk) diskFile(c, key) else null
                    val bytes = df?.takeIf { it.exists() && it.length() > 0 }?.let { f -> VyCrypt.open(f.readBytes()).also { if (it == null) VyCrypt.wipe(f) else f.setLastModified(System.currentTimeMillis()) } }
                        ?: VyHttp.open(c, key).use { r ->
                            if (!r.isSuccessful) return@withContext null
                            val len = r.body?.contentLength() ?: -1
                            if (len > 40L * 1024 * 1024) return@withContext null
                            r.body?.bytes() ?: return@withContext null
                        }.also { b -> if (df != null && b.size in 1..(4 * 1024 * 1024)) try { diskDir(c).mkdirs(); df.writeBytes(VyCrypt.seal(b)); trim(c) } catch (e: Exception) { } }
                    val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, o)
                    if (o.outWidth <= 0) return@withContext null
                    var s = 1
                    while (maxOf(o.outWidth, o.outHeight) / (s * 2) >= maxPx) s *= 2
                    val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, BitmapFactory.Options().apply { inSampleSize = s }) ?: return@withContext null
                    bmp.asImageBitmap().also { cache.put(k, it) }
                } catch (e: Exception) { null }
            }
        }.also { locks.remove(k) }
    }
}

/** Baixar anexos direto para a pasta Downloads, com aviso de andamento (sem passar pela página). */
object VyDownloads {
    private const val CH = "downloads"

    private fun channel(c: Context) {
        if (Build.VERSION.SDK_INT < 26) return
        val nm = c.getSystemService(NotificationManager::class.java) ?: return
        if (nm.getNotificationChannel(CH) == null) nm.createNotificationChannel(NotificationChannel(CH, "Downloads", NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) })
    }

    private fun notify(c: Context, id: Int, b: NotificationCompat.Builder) {
        try { NotificationManagerCompat.from(c).notify("vydl", id, b.build()) } catch (e: SecurityException) { }
    }

    /** Baixa e devolve o endereço do arquivo salvo (ou erro). Roda fora da tela (Dispatchers.IO). */
    suspend fun download(ctx: Context, attId: Long, name: String, mime: String): Uri = downloadPath(ctx, "/api/files/$attId", name, mime)

    /** v7.62: só o que dá para baixar pela sessão: anexos e o arquivo "meus dados" (LGPD) */
    fun pathOk(p: String) = Regex("^/api/files/\\d{1,19}$").matches(p) || p == "/api/auth/my-data"

    private val bg = CoroutineScope(kotlinx.coroutines.SupervisorJob() + Dispatchers.Main)

    /**
     * v7.62: baixar SEM passar pela página — o Android pega do servidor e grava direto na pasta Downloads, aos poucos
     * (nada fica inteiro na memória). Volta na hora; o andamento e o "Baixado" ficam no aviso.
     */
    @JvmStatic fun start(ctx: Context, path: String, name: String, mime: String) {
        val c = ctx.applicationContext
        bg.launch {
            try { downloadPath(c, path, name, mime); NativeMedia.toast("Salvo em Downloads: " + VyronNativePlugin.cleanName(name)) }
            catch (e: Exception) { NativeMedia.toast("Não deu para baixar: " + (e.message ?: "")); failed(c, name, e.message ?: "") }
        }
    }

    private fun failed(c: Context, name: String, why: String) {
        notify(c, (name.hashCode() and 0xffff) + 70000, NotificationCompat.Builder(c, CH).setSmallIcon(R.drawable.ic_stat_vyron).setColor(0xFFE0242F.toInt())
            .setContentTitle("Não baixou: " + VyronNativePlugin.cleanName(name)).setContentText(why).setAutoCancel(true))
    }

    suspend fun downloadPath(ctx: Context, path: String, name: String, mime: String): Uri = withContext(Dispatchers.IO) {
        if (!pathOk(path)) throw ApiError(400, "Download não permitido.")
        val c = ctx.applicationContext
        channel(c)
        val nid = (path.hashCode() and 0xffff) + 5000
        val clean = VyronNativePlugin.cleanName(name)
        val base = NotificationCompat.Builder(c, CH).setSmallIcon(R.drawable.ic_stat_vyron).setColor(0xFFE0242F.toInt())
            .setContentTitle("Baixando $clean").setOnlyAlertOnce(true).setOngoing(true).setSilent(true)
        notify(c, nid, base.setProgress(100, 0, true))
        try {
            val uri = VyHttp.open(c, path, store = false).use { r ->   // arquivo grande: direto para Downloads, sem passar pelo cache
                val total = r.body?.contentLength() ?: -1
                val type = (r.header("Content-Type") ?: mime).substringBefore(';').ifBlank { "application/octet-stream" }
                val input = r.body?.byteStream() ?: throw ApiError(0, "Arquivo vazio.")
                val (out, uri, finish) = target(c, clean, type)
                out.use { o ->
                    val buf = ByteArray(256 * 1024); var got = 0L; var last = 0L
                    while (true) {
                        val n = input.read(buf); if (n <= 0) break
                        o.write(buf, 0, n); got += n
                        val now = System.currentTimeMillis()
                        if (total > 0 && now - last > 400) { last = now; notify(c, nid, base.setProgress(100, (got * 100 / total).toInt(), false)) }
                    }
                }
                finish()
                uri
            }
            val open = Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime.ifBlank { "*/*" }).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            val pi = PendingIntent.getActivity(c, nid, open, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            notify(c, nid, NotificationCompat.Builder(c, CH).setSmallIcon(R.drawable.ic_stat_vyron).setColor(0xFFE0242F.toInt())
                .setContentTitle("Baixado: $clean").setContentText("Na pasta Downloads. Toque para abrir.").setAutoCancel(true).setContentIntent(pi))
            uri
        } catch (e: Exception) {
            try { NotificationManagerCompat.from(c).cancel("vydl", nid) } catch (x: Exception) { }
            throw e
        }
    }

    private fun target(c: Context, name: String, mime: String): Triple<java.io.OutputStream, Uri, () -> Unit> {
        if (Build.VERSION.SDK_INT >= 29) {
            val cr = c.contentResolver
            val v = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, name); put(MediaStore.MediaColumns.MIME_TYPE, mime)
                put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS); put(MediaStore.MediaColumns.IS_PENDING, 1)
            }
            val uri = cr.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v) ?: throw IOException("O Android recusou criar o arquivo.")
            val out = cr.openOutputStream(uri) ?: throw IOException("O Android não abriu o arquivo.")
            return Triple(out, uri) { cr.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null) }
        }
        @Suppress("DEPRECATION")
        val dir = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
        if (!dir.isDirectory && !dir.mkdirs()) throw IOException("Não deu para usar a pasta Downloads.")
        var f = File(dir, name); var i = 1
        val dot = name.lastIndexOf('.'); val stem = if (dot > 0) name.substring(0, dot) else name; val ext = if (dot > 0) name.substring(dot) else ""
        while (f.exists() && i < 1000) { f = File(dir, "$stem ($i)$ext"); i++ }
        val uri = androidx.core.content.FileProvider.getUriForFile(c, c.packageName + ".fileprovider", f)
        return Triple(FileOutputStream(f), uri) { android.media.MediaScannerConnection.scanFile(c, arrayOf(f.absolutePath), arrayOf(mime), null) }
    }

    /**
     * Áudio (mensagem de voz, som de figurinha) para tocar. v7.70: devolve os bytes (para tocar da memória com BytesSource);
     * o que fica guardado para a próxima vez é CRIPTOGRAFADO; áudio temporário (POST /listen) e o de mensagem que some
     * sozinha (keep = false) não ficam guardados de jeito nenhum.
     */
    suspend fun audio(ctx: Context, path: String, method: String = "GET", keep: Boolean = true): android.media.MediaDataSource = withContext(Dispatchers.IO) {
        val c = ctx.applicationContext; VyCrypt.init(c)
        val f = File(audioDir(c), "a-" + path.hashCode().toUInt() + ".v1")
        val store = method == "GET" && keep
        if (store && f.exists() && f.length() > 0) {
            // v7.71: guardado em pedaços → toca decifrando só o pedaço da vez; do jeito da v7.70 → abre inteiro
            if (VyCrypt.isChunked(f)) try { return@withContext VyCrypt.ChunkSource(f) } catch (e: Exception) { }
            else VyCrypt.open(f.readBytes())?.let { return@withContext BytesSource(it) }
            VyCrypt.wipe(f)
        }
        val resp = if (method == "GET") VyHttp.open(c, path, store = false) else VyHttp.client.newCall(
            Request.Builder().url(VyHttp.url(c, path)).post("{}".toRequestBody("application/json".toMediaType())).build()).execute()
        resp.use { r ->
            if (!r.isSuccessful) throw ApiError(r.code, if (r.code == 403) "Esse áudio não está mais disponível." else "Não deu para baixar o áudio.")
            val len = r.body?.contentLength() ?: -1
            if (len > MAX_AUDIO) throw ApiError(0, "Áudio grande demais para tocar aqui.")
            val body = r.body ?: throw ApiError(0, "Não deu para baixar o áudio.")
            if (store && VyCrypt.ready()) {
                audioDir(c).mkdirs()
                // cifra enquanto baixa (nada aberto no disco) e já toca do arquivo
                if (body.byteStream().use { VyCrypt.sealStream(it, f, MAX_AUDIO) }) try { return@withContext VyCrypt.ChunkSource(f) } catch (e: Exception) { }
                throw ApiError(0, "Não deu para baixar o áudio.")
            }
            val bytes = body.bytes()
            if (store && bytes.isNotEmpty()) try { audioDir(c).mkdirs(); f.writeBytes(VyCrypt.seal(bytes)) } catch (e: Exception) { }   // sem a chave de dados: do jeito da v7.70
            BytesSource(bytes)   // temporário / ouvir uma vez: só na memória
        }
    }
    private const val MAX_AUDIO = 30L * 1024 * 1024

    /** v7.71: som de figurinha — público e reaproveitado por todo mundo: guardado SEM cifra (é só um som de figurinha) */
    suspend fun stickerSound(ctx: Context, key: String): android.media.MediaDataSource = withContext(Dispatchers.IO) {
        val c = ctx.applicationContext
        val safe = key.filter { it.isLetterOrDigit() }.take(64)
        val d = File(c.cacheDir, "vystk"); val f = File(d, "$safe.snd")
        if (f.exists() && f.length() > 0) return@withContext BytesSource(f.readBytes())
        val b = VyHttp.open(c, "/api/stickers/$safe/snd").use { r ->
            if (!r.isSuccessful) throw ApiError(r.code, "Não deu para tocar o som da figurinha.")
            if ((r.body?.contentLength() ?: -1) > 4L * 1024 * 1024) throw ApiError(0, "Som grande demais.")
            r.body?.bytes() ?: ByteArray(0)
        }
        if (b.isNotEmpty()) try { d.mkdirs(); val t = File(d, "$safe.tmp"); t.writeBytes(b); if (!t.renameTo(f)) t.delete() } catch (e: Exception) { }
        BytesSource(b)
    }
    private fun audioDir(c: Context) = File(c.cacheDir, "vyaudio")
    /** apaga o áudio guardado deste endereço (mensagem apagada ou que sumiu) */
    fun forgetAudio(c: Context, path: String) { VyCrypt.wipe(File(audioDir(c.applicationContext), "a-" + path.hashCode().toUInt() + ".v1")) }
    fun clearAudio(c: Context) {
        try { audioDir(c.applicationContext).listFiles()?.forEach { VyCrypt.wipe(it) } } catch (e: Exception) { }
        try { c.applicationContext.cacheDir.listFiles { f -> f.name.startsWith("vyaudio-") }?.forEach { VyCrypt.wipe(it) } } catch (e: Exception) { }   // os abertos de antes da v7.70
    }
}
