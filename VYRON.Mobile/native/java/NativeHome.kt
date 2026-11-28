package br.com.vyronbr.app

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color as AColor
import android.media.MediaPlayer
import android.os.Build
import android.os.Bundle
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Call
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Menu
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.core.content.ContextCompat
import androidx.fragment.app.FragmentActivity
import kotlinx.coroutines.launch
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale

/**
 * VYRON v7.59 — telas nativas do Android (Jetpack Compose): entrar, servidores e canais na gaveta da esquerda e o chat.
 *
 * Fica por cima da página (MainActivity), que continua viva por baixo cuidando das chamadas, das salas de voz e de tudo que
 * ainda não é nativo. Tocar numa sala de voz, numa conversa direta ou nas configurações abre a página no lugar certo; o
 * Voltar da página volta para cá. Dá para desligar em Configurações › Notificações e som (ou no ⋮ daqui).
 */
class HomeActivity : FragmentActivity() {
    companion object {
        const val EXTRA_SERVER = "serverId"
        const val EXTRA_CHANNEL = "channelId"
        const val EXTRA_DM = "dmId"
        /** prefixo da rota: "entrar/ligar e voltar para a tela nativa da sala depois de conectar" */
        const val ROOM = "room:"
        /** v7.62: o bloqueio desta tela (as configurações ligam/desligam com a digital) */
        fun lockOf(a: androidx.fragment.app.FragmentActivity?): AppLock? = (a as? HomeActivity)?.lock
        @JvmOverloads fun open(c: Context, serverId: Int = 0, channelId: Int = 0, dmId: Long = 0) {
            c.startActivity(Intent(c, HomeActivity::class.java).putExtra(EXTRA_SERVER, serverId).putExtra(EXTRA_CHANNEL, channelId).putExtra(EXTRA_DM, dmId)
                .addFlags(Intent.FLAG_ACTIVITY_NO_ANIMATION or (if (c is android.app.Activity) 0 else Intent.FLAG_ACTIVITY_NEW_TASK)))
        }
    }

    private lateinit var vm: NativeVm
    private var lock: AppLock? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge(SystemBarStyle.dark(AColor.TRANSPARENT), SystemBarStyle.dark(AColor.TRANSPARENT))
        window.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(0xFF0B1C33.toInt()))
        vm = NativeVm.get(application)
        NatPrefs.inNative = true
        setContent { VyTheme { HomeRoot(vm, ::openWeb, ::leaveNative) } }
        lock = AppLock(this).also { it.onCreate() }
        // v7.71: janelinha flutuante ao sair do app assistindo (Android 12+: entra sozinha no gesto de ir para o início)
        if (Build.VERSION.SDK_INT >= 26) lifecycleScope.launch {
            androidx.compose.runtime.snapshotFlow { NativeMedia.watching }.collect { try { setPictureInPictureParams(pipParams()) } catch (e: Exception) { } }
        }
        if (vm.auth == NAuth.Checking || vm.auth == NAuth.LoggedOut) vm.check()
        handle(intent)
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handle(intent) }

    // ── v7.71: janelinha flutuante (picture-in-picture) com a transmissão ou a câmera que você está assistindo ──
    private fun pipParams(): android.app.PictureInPictureParams {
        val b = android.app.PictureInPictureParams.Builder().setAspectRatio(android.util.Rational(16, 9))
        if (Build.VERSION.SDK_INT >= 31) b.setAutoEnterEnabled(NativeMedia.watching != null).setSeamlessResizeEnabled(false)
        return b.build()
    }
    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        if (Build.VERSION.SDK_INT in 26..30 && NativeMedia.watching != null && !isInPictureInPictureMode) try { enterPictureInPictureMode(pipParams()) } catch (e: Exception) { }
    }
    override fun onPictureInPictureModeChanged(inPip: Boolean, newConfig: android.content.res.Configuration) {
        super.onPictureInPictureModeChanged(inPip, newConfig)
        NativeMedia.inPip = inPip
    }

    private fun handle(i: Intent?) {
        val sid = i?.getIntExtra(EXTRA_SERVER, 0) ?: 0; val cid = i?.getIntExtra(EXTRA_CHANNEL, 0) ?: 0; val dm = i?.getLongExtra(EXTRA_DM, 0L) ?: 0L
        if (dm > 0) {   // v7.60: aviso de mensagem direta
            NatPrefs.setLastDm(this, dm); NatPrefs.setHome(this, true)
            if (vm.auth is NAuth.In) vm.openDm(dm)
        } else if (sid > 0) {
            NatPrefs.setLast(this, sid, cid)
            if (vm.auth is NAuth.In) vm.openServer(sid, cid)
        }
    }

    override fun onStart() { super.onStart(); lock?.onStart(); NatPrefs.inNative = true }
    override fun onResume() { super.onResume(); lock?.onResume(); vm.resume(); NatPrefs.visibleKey = when (vm.view) { "channel" -> "ch-${vm.channelId}"; "dm" -> "dm-${vm.dmId}"; else -> "" } }
    override fun onPause() { vm.pause(); NatPrefs.visibleKey = ""; super.onPause() }
    override fun onStop() { lock?.onStop(); NatPrefs.inNative = false; vm.stop(); super.onStop() }

    /** Abre uma tela da página (rota #/…). A página continua por baixo: Voltar nela traz de volta para cá. */
    fun openWeb(hash: String) {
        val room = hash.startsWith(ROOM)   // v7.63: entrar na sala/ligar — a página conecta na frente e volta para cá
        startActivity(Intent(this, MainActivity::class.java).setAction(MainActivity.ACTION_NAVIGATE).putExtra("hash", hash.removePrefix(ROOM)).putExtra("room", room)
            .addFlags(Intent.FLAG_ACTIVITY_NO_ANIMATION))
    }

    /** "Usar as telas da página": desliga as telas nativas neste celular. */
    fun leaveNative() { NatPrefs.set(this, false); openWeb("#/inicio") }
}

private val Accent: Color get() = NTheme.p.accent   // v7.67: tema
private val Bg: Color get() = NTheme.p.bg   // v7.67: tema
private val Panel: Color get() = NTheme.p.panel   // v7.67: tema
private val Rail: Color get() = NTheme.p.rail   // v7.67: tema
private val InputBg: Color get() = NTheme.p.input   // v7.67: tema
private val Muted = Color(0xFF8FA6C4)
private val TextNormal = Color(0xFFC9D6E8)
private val Red = Color(0xFFFF5A5F)

@Composable
fun VyTheme(content: @Composable () -> Unit) {
    val ctx = LocalContext.current
    remember { NTheme.load(ctx) }   // v7.67: tema, tamanho do texto e modo compacto escolhidos nas configurações
    val d = androidx.compose.ui.platform.LocalDensity.current
    androidx.compose.runtime.CompositionLocalProvider(androidx.compose.ui.platform.LocalDensity provides androidx.compose.ui.unit.Density(d.density, d.fontScale * NTheme.fontScale)) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = Accent, onPrimary = NTheme.p.onAccent, secondary = NTheme.p.accent2, background = Bg, onBackground = Color(0xFFE6F1FF),
            surface = Panel, onSurface = Color(0xFFE6F1FF), surfaceVariant = InputBg, onSurfaceVariant = Color(0xFFA9BBD3),
            surfaceContainer = Panel, surfaceContainerHigh = InputBg, surfaceContainerLow = Panel, outline = Color(0xFF1B3358), error = Red
        ),
        content = content
    )
    }
}

@Composable
private fun HomeRoot(vm: NativeVm, openWeb: (String) -> Unit, leave: () -> Unit) {
    val snack = remember { SnackbarHostState() }
    LaunchedEffect(Unit) { vm.toasts.collect { snack.showSnackbar(it) } }
    LaunchedEffect(Unit) { vm.openWeb.collect { openWeb(it) } }
    // v7.71: janelinha flutuante (saiu do app assistindo uma transmissão/câmera): só o vídeo, nada de botões
    if (NativeMedia.inPip) { Box(Modifier.fillMaxSize().background(Color.Black)) { NativeMedia.watching?.let { PipVideo(it.first, it.second) } }; return }
    Box(Modifier.fillMaxSize().background(Bg)) {
        when (val a = vm.auth) {
            NAuth.Checking -> Splash()
            NAuth.LoggedOut -> LoginScreen(vm, openWeb)
            is NAuth.Offline -> OfflineScreen(a.error, { vm.check() }, { openWeb("#/inicio") })
            is NAuth.In -> MainScreen(vm, a.me, openWeb, leave)
        }
        // v7.62: configurações e cartão de perfil
        if (vm.auth is NAuth.In && vm.settingsOpen) SettingsScreen(vm, openWeb) { vm.settingsOpen = false }
        if (vm.auth is NAuth.In && vm.manageOpen && vm.server != null) ManageServerScreen(vm, openWeb) { vm.manageOpen = false }   // v7.70
        if (vm.auth is NAuth.In && vm.addServerOpen) AddServerDialog(vm) { vm.addServerOpen = false }   // v7.73
        if (vm.auth is NAuth.In) when (vm.extra) {   // v7.73: o resto das telas, nativas
            "arsenal", "inventario" -> ArsenalScreen(vm, if (vm.extra == "inventario") "inventario" else "loja") { vm.extra = "" }
            "compras" -> PurchasesScreen(vm) { vm.extra = "" }
            "jogos" -> GamesScreen(vm) { vm.extra = "" }
            "steam" -> SteamScreen { vm.extra = "" }
            "ajuda" -> HelpScreen { vm.extra = "" }
        }
        if (vm.auth is NAuth.In && vm.profileUid > 0) ProfileSheet(vm, vm.profileUid) { vm.profileUid = 0 }
        // v7.61: tela da sala de voz / chamada por cima de tudo (Voltar ou ⌄ minimiza; continua na sala)
        val media by NativeMedia.state.collectAsState()
        if (vm.auth is NAuth.In && vm.roomOpen) {
            BackHandler { vm.roomOpen = false }
            RoomScreen(media, vm.roomPending, close = { vm.roomOpen = false }, openWeb = openWeb, watchUid = vm.watchUid, watched = { vm.watchUid = 0 })
        }
        SnackbarHost(snack, Modifier.align(Alignment.BottomCenter).navigationBarsPadding().imePadding().padding(bottom = 72.dp))
    }
}

@Composable
private fun Logo(size: Int = 72) {
    Box(Modifier.size(size.dp).clip(RoundedCornerShape((size / 4).dp)).background(Accent), contentAlignment = Alignment.Center) {
        Text("V", color = Color(0xFF04201E), fontSize = (size / 2).sp, fontWeight = FontWeight.Black)
    }
}

@Composable
private fun Splash() {
    Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
        Logo(); Spacer(Modifier.height(20.dp)); CircularProgressIndicator(color = Accent, strokeWidth = 3.dp)
    }
}

@Composable
private fun OfflineScreen(error: String, retry: () -> Unit, web: () -> Unit) {
    Column(Modifier.fillMaxSize().padding(32.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
        Logo(56); Spacer(Modifier.height(16.dp))
        Text("Sem conexão com o VYRON", style = MaterialTheme.typography.titleMedium)
        Spacer(Modifier.height(6.dp)); Text(error, color = Muted, fontSize = 14.sp)
        Spacer(Modifier.height(20.dp)); Button(onClick = retry) { Text("Tentar de novo") }
        TextButton(onClick = web) { Text("Abrir a versão completa") }
    }
}

@Composable
private fun LoginScreen(vm: NativeVm, openWeb: (String) -> Unit) {
    var mode by rememberSaveable { mutableStateOf("login") }   // v7.73: criar conta e esqueci a senha aqui mesmo
    if (mode == "register") { RegisterScreen(vm) { mode = "login" }; return }
    if (mode == "forgot") { ForgotScreen { mode = "login" }; return }
    var user by rememberSaveable { mutableStateOf("") }
    var pass by rememberSaveable { mutableStateOf("") }
    var show by remember { mutableStateOf(false) }
    var err by remember { mutableStateOf("") }
    val go = { err = ""; if (user.isBlank() || pass.isEmpty()) err = "Preencha o usuário (ou e-mail) e a senha." else vm.login(user, pass) { err = it } }
    Column(
        Modifier.fillMaxSize().systemBarsPadding().imePadding().padding(horizontal = 28.dp).testTag("login"),
        verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Logo(); Spacer(Modifier.height(14.dp))
        Text("VYRON", fontSize = 26.sp, fontWeight = FontWeight.Black, letterSpacing = 3.sp)
        Text("Que bom te ver de novo!", color = Muted, fontSize = 14.sp)
        Spacer(Modifier.height(28.dp))
        OutlinedTextField(user, { user = it }, label = { Text("Usuário ou e-mail") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email, imeAction = ImeAction.Next))
        Spacer(Modifier.height(10.dp))
        OutlinedTextField(pass, { pass = it }, label = { Text("Senha") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            visualTransformation = if (show) VisualTransformation.None else PasswordVisualTransformation(),
            trailingIcon = { TextButton(onClick = { show = !show }) { Text(if (show) "Ocultar" else "Mostrar", fontSize = 12.sp) } },
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, imeAction = ImeAction.Go),
            keyboardActions = androidx.compose.foundation.text.KeyboardActions(onGo = { go() }))
        if (err.isNotEmpty()) { Spacer(Modifier.height(8.dp)); Text(err, color = Red, fontSize = 13.sp) }
        Spacer(Modifier.height(18.dp))
        Button(onClick = { go() }, enabled = !vm.busy, modifier = Modifier.fillMaxWidth().height(50.dp), shape = RoundedCornerShape(12.dp)) {
            if (vm.busy) CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp, color = Color(0xFF04201E)) else Text("Entrar", fontWeight = FontWeight.Bold)
        }
        Spacer(Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.SpaceBetween, modifier = Modifier.fillMaxWidth()) {
            TextButton(onClick = { mode = "forgot" }) { Text("Esqueci a senha") }
            TextButton(onClick = { mode = "register" }) { Text("Criar conta") }
        }
    }
}

// ── tela principal: gaveta (servidores + canais) e o chat ──
@Composable
private fun MainScreen(vm: NativeVm, me: NMe, openWeb: (String) -> Unit, leave: () -> Unit) {
    val drawer = rememberDrawerState(if (vm.channelId == 0 && vm.dmId == 0L && vm.view != "friends") DrawerValue.Open else DrawerValue.Closed)
    val scope = rememberCoroutineScope()
    val act = LocalContext.current as? android.app.Activity
    // v7.60: como no Discord — Voltar na conversa mostra a lista (gaveta); Voltar na lista sai do app
    BackHandler(drawer.isOpen) { act?.moveTaskToBack(true) }
    BackHandler(!drawer.isOpen && vm.replyTo == null && vm.editing == null) { scope.launch { drawer.open() } }
    ModalNavigationDrawer(
        drawerState = drawer,
        drawerContent = {
            ModalDrawerSheet(Modifier.fillMaxWidth(0.88f), drawerContainerColor = Panel, windowInsets = WindowInsets(0)) {
                DrawerContent(vm, me, openWeb, close = { scope.launch { drawer.close() } })
            }
        }
    ) {
        Scaffold(
            containerColor = Bg,
            contentWindowInsets = WindowInsets(0, 0, 0, 0),   // a barra de cima cuida do topo; o campo cuida do teclado e da barra de baixo
            topBar = { ChatTopBar(vm, openWeb, leave, onMenu = { scope.launch { drawer.open() } }) }
        ) { pad ->
            Column(Modifier.padding(pad).fillMaxSize()) {
                val media by NativeMedia.state.collectAsState()
                media?.let { st -> if (!vm.roomOpen) RoomBar(st) { vm.backToRoom(st) } }   // v7.74: sala de voz → volta para a página
                Box(Modifier.weight(1f).fillMaxWidth()) {
                when {
                    vm.view == "friends" -> FriendsScreen(vm)
                    vm.view == "dm" && vm.dmId > 0 -> ChatScreen(vm, me, openWeb)
                    vm.view == "channel" && vm.channelId > 0 -> ChatScreen(vm, me, openWeb)
                    else -> Column(Modifier.fillMaxSize().padding(32.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(if (vm.servers.isEmpty()) "Você ainda não está em nenhum servidor." else "Escolha um canal ou uma conversa na lista.", color = Muted)
                        Spacer(Modifier.height(12.dp))
                        if (vm.servers.isEmpty()) Button(onClick = { vm.addServerOpen = true }) { Text("Entrar ou criar um servidor") }
                        else Button(onClick = { scope.launch { drawer.open() } }) { Text("Abrir a lista") }
                    }
                }
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ChatTopBar(vm: NativeVm, openWeb: (String) -> Unit, leave: () -> Unit, onMenu: () -> Unit) {
    var menu by remember { mutableStateOf(false) }
    var confirmOut by remember { mutableStateOf(false) }
    var panel by remember { mutableStateOf("") }   // v7.65: "search" | "pins" | "members"
    val ch = if (vm.view == "channel") vm.channel else null
    val dm = if (vm.view == "dm") vm.dm else null
    val anyUnread = vm.unread.keys.any { it != vm.channelId } || vm.dms.any { it.unread > 0 && it.id != vm.dmId } || vm.pendingIn > 0
    TopAppBar(
        colors = TopAppBarDefaults.topAppBarColors(containerColor = Bg),
        navigationIcon = {
            IconButton(onClick = onMenu, modifier = Modifier.semantics { contentDescription = "Servidores e canais" }) {
                BadgedBox(badge = { if (anyUnread) Badge(containerColor = Red) }) { Icon(Icons.Default.Menu, null) }
            }
        },
        title = {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (dm != null) { Presence(dm.otherUserId, dm.name, dm.avatar, dm.status, 32); Spacer(Modifier.width(10.dp)) }
                Column {
                    Text(when { ch != null -> "# " + ch.name; dm != null -> dm.name; vm.view == "friends" -> "Amigos"; else -> "VYRON" },
                        maxLines = 1, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.Bold, fontSize = 18.sp)
                    if (vm.rtState == "connecting" && (ch != null || dm != null)) Text("reconectando…", fontSize = 11.sp, color = Muted)
                    else if (dm != null) Text(statusText(dm.status), fontSize = 11.sp, color = Muted)
                    else if (ch != null) vm.server?.let { Text(it.name, fontSize = 11.sp, color = Muted, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
        },
        actions = {
            if (dm != null) {   // v7.60: ligar e chamada de vídeo (a chamada é a da página, com a voz nativa por baixo)
                IconButton(onClick = { vm.call(dm.id, false) }) { Icon(Icons.Default.Call, "Ligar") }   // v7.61: tela da chamada nativa
                IconButton(onClick = { vm.call(dm.id, true) }) { Text("🎥", fontSize = 20.sp) }
            }
            if (ch != null || dm != null) IconButton(onClick = { panel = "search" }) { Icon(Icons.Default.Search, "Buscar") }
            IconButton(onClick = { menu = true }) { Icon(Icons.Default.MoreVert, "Mais opções") }
            DropdownMenu(menu, { menu = false }) {
                val here = vm.webRoute()
                if (ch != null || dm != null) {   // v7.65: busca, fixadas e membros nativos
                    DropdownMenuItem(text = { Text("🔎  Buscar") }, onClick = { menu = false; panel = "search" })
                    DropdownMenuItem(text = { Text("📌  Mensagens fixadas") }, onClick = { menu = false; panel = "pins" })
                    if (ch != null) DropdownMenuItem(text = { Text("👥  Membros") }, onClick = { menu = false; panel = "members" })
                }
                DropdownMenuItem(text = { Text("Abrir na versão completa") }, onClick = { menu = false; openWeb(here) })
                DropdownMenuItem(text = { Text("Configurações") }, onClick = { menu = false; vm.settingsOpen = true })
                HorizontalDivider()
                DropdownMenuItem(text = { Text("Usar as telas da versão web") }, onClick = { menu = false; leave() })
                DropdownMenuItem(text = { Text("Sair da conta", color = Red) }, onClick = { menu = false; confirmOut = true })
            }
        }
    )
    if (confirmOut) AlertDialog(onDismissRequest = { confirmOut = false }, title = { Text("Sair da conta?") },
        text = { Text("Você sai do VYRON neste celular (as chamadas e os avisos param até entrar de novo).") },
        confirmButton = { TextButton(onClick = { confirmOut = false; vm.logout() }) { Text("Sair", color = Red) } },
        dismissButton = { TextButton(onClick = { confirmOut = false }) { Text("Cancelar") } })
    when (panel) {   // v7.65
        "search" -> SearchScreen(vm) { panel = "" }
        "pins" -> PinsScreen(vm) { panel = "" }
        "members" -> MembersScreen(vm) { panel = "" }
    }
}

@Composable
private fun Avatar(id: Int, name: String, url: String, size: Int = 40, square: Boolean = false) {
    val shape = if (square) RoundedCornerShape((size / 3).dp) else CircleShape
    Box(Modifier.size(size.dp).clip(shape).background(NText.color(id)), contentAlignment = Alignment.Center) {
        val img = netImage(url, size * 3)
        if (img != null) Image(img, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
        else Text(NText.initials(name), color = Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = (size / 2.6).sp)
    }
}

/** Imagem do servidor (só /media/… ou /api/files/…); carrega fora da tela e guarda na memória. */
@Composable
private fun netImage(path: String, maxPx: Int, disk: Boolean = false): ImageBitmap? {
    val ok = path.startsWith("/media/") || path.startsWith("/api/files/")
    if (!ok) return null
    val ctx = LocalContext.current
    val img by produceState(VyImages.cached(path, maxPx), path, maxPx) { if (value == null) value = VyImages.load(ctx, path, maxPx, disk) }
    return img
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun DrawerContent(vm: NativeVm, me: NMe, openWeb: (String) -> Unit, close: () -> Unit) {
    Row(Modifier.fillMaxSize().statusBarsPadding()) {
        // servidores
        LazyColumn(Modifier.width(76.dp).fillMaxHeight().background(Rail).navigationBarsPadding(), horizontalAlignment = Alignment.CenterHorizontally, contentPadding = PaddingValues(vertical = 10.dp)) {
            item {
                Box(Modifier.padding(bottom = 8.dp)) {
                    Box(Modifier.size(50.dp).clip(RoundedCornerShape(if (vm.railHome) 16.dp else 25.dp)).background(if (vm.railHome) Accent else InputBg).clickable { vm.showHome() }
                        .semantics { contentDescription = "Conversas e amigos" }, contentAlignment = Alignment.Center) { Icon(Icons.Default.Home, null, tint = if (vm.railHome) Color(0xFF04201E) else Accent) }
                    if (vm.dmUnread > 0) Badge(Modifier.align(Alignment.BottomEnd), containerColor = Red) { Text(if (vm.dmUnread > 99) "99+" else vm.dmUnread.toString()) }
                }
                HorizontalDivider(Modifier.width(36.dp).padding(vertical = 6.dp), color = Color(0xFF1B3358))
            }
            items(vm.servers, key = { it.id }) { s ->
                val (any, men) = vm.serverUnread(s.id)
                val sel = !vm.railHome && s.id == vm.serverId
                Box(Modifier.padding(vertical = 5.dp).fillMaxWidth(), contentAlignment = Alignment.Center) {
                    if (sel || any) Box(Modifier.align(Alignment.CenterStart).width(4.dp).height(if (sel) 36.dp else 10.dp).clip(RoundedCornerShape(topEnd = 4.dp, bottomEnd = 4.dp)).background(Color.White))
                    Box(Modifier.size(50.dp).clip(RoundedCornerShape(if (sel) 16.dp else 25.dp)).background(if (sel) Accent else InputBg)
                        .clickable { vm.openServer(s.id) }.semantics { contentDescription = s.name }, contentAlignment = Alignment.Center) {
                        val img = netImage(s.icon, 150)
                        if (img != null) Image(img, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
                        else Text(NText.initials(s.name), color = if (sel) Color(0xFF04201E) else Color.White, fontWeight = FontWeight.Bold)
                    }
                    // v7.74: o número de mensagens não lidas no ícone (vermelho quando tem menção a você)
                    val cnt = vm.serverUnreadCount(s.id)
                    if (men > 0) Badge(Modifier.align(Alignment.BottomEnd).padding(end = 8.dp), containerColor = Red) { Text(if (men > 99) "99+" else men.toString()) }
                    else if (any && !sel) Badge(Modifier.align(Alignment.BottomEnd).padding(end = 8.dp), containerColor = Color(0xFF5B6B85), contentColor = Color.White) { Text(if (cnt > 99) "99+" else maxOf(1, cnt).toString()) }
                }
            }
            item {   // v7.73: Arsenal (como na versão completa)
                Box(Modifier.padding(top = 6.dp).size(50.dp).clip(CircleShape).background(InputBg).clickable { close(); vm.extra = "arsenal" }
                    .semantics { contentDescription = "Arsenal Abissal" }, contentAlignment = Alignment.Center) { Text("🔱", fontSize = 22.sp) }
            }
            item {
                Box(Modifier.padding(top = 6.dp).size(50.dp).clip(CircleShape).background(InputBg).clickable { close(); vm.addServerOpen = true }
                    .semantics { contentDescription = "Entrar ou criar um servidor" }, contentAlignment = Alignment.Center) { Icon(Icons.Default.Add, null, tint = Color(0xFF3DFFA2)) }
            }
        }
        // v7.60: Início → conversas diretas e amigos
        if (vm.railHome) { DmPanel(vm, me, openWeb, close); return@Row }
        // canais
        Column(Modifier.weight(1f).fillMaxHeight()) {
            val srv = vm.server
            Row(Modifier.fillMaxWidth().clickable(enabled = srv != null) { close(); vm.manageOpen = true }.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {   // v7.70: gerenciar servidor nativo
                Text(srv?.name ?: "VYRON", fontWeight = FontWeight.Bold, fontSize = 17.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                if (srv != null) Text("⋯", color = Muted, fontSize = 20.sp)
            }
            HorizontalDivider(color = Color(0xFF030812))
            val groups = remember(vm.channels.toList(), vm.categories.toList()) {
                val loose = vm.channels.filter { it.cat == null || vm.categories.none { c -> c.id == it.cat } }.sortedBy { it.pos }
                listOf<Pair<NCat?, List<NChan>>>(null to loose) + vm.categories.sortedBy { it.pos }.map { c -> c to vm.channels.filter { it.cat == c.id }.sortedBy { it.pos } }
            }
            LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(vertical = 8.dp)) {
                for ((cat, list) in groups) {
                    if (cat != null && list.isNotEmpty()) item(key = "cat${cat.id}") {
                        Text(cat.name.uppercase(), color = Muted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 16.dp, top = 14.dp, bottom = 4.dp))
                    }
                    items(list, key = { "ch${it.id}" }) { c ->
                        val sel = c.id == vm.channelId
                        val un = vm.unread.containsKey(c.id) && !sel
                        val men = vm.unread[c.id] ?: 0
                        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 1.dp).clip(RoundedCornerShape(8.dp))
                            .background(if (sel) Color(0xFF183459) else Color.Transparent)
                            .clickable { vm.openChannel(c.id); close() }.padding(horizontal = 10.dp, vertical = 9.dp), verticalAlignment = Alignment.CenterVertically) {
                            Text(if (c.type == "Voice") "🔊" else "#", color = Muted, fontSize = 17.sp, modifier = Modifier.width(24.dp))
                            Text(c.name, color = if (sel || un) Color.White else Muted, fontWeight = if (un) FontWeight.Bold else FontWeight.Medium, fontSize = 15.sp,
                                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                            if (c.private) Text("🔒", fontSize = 11.sp)
                            if (men > 0) Badge(containerColor = Red) { Text(men.toString()) }
                        }
                        if (c.type == "Voice") for (v in vm.voice.filter { it.channelId == c.id }) {
                            Row(Modifier.fillMaxWidth().clickable(enabled = v.streaming) { close(); vm.watchStream(c, v.userId) }.padding(start = 50.dp, top = 2.dp, bottom = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                                Avatar(v.userId, v.name, v.avatar, 22); Spacer(Modifier.width(8.dp)); Text(v.name, color = TextNormal, fontSize = 13.sp, maxLines = 1, modifier = Modifier.weight(1f, fill = false))
                                if (v.streaming) Text(" AO VIVO ", color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 6.dp).clip(RoundedCornerShape(4.dp)).background(Red).padding(horizontal = 3.dp))   // v7.71: tocar = assistir
                            }
                        }
                    }
                }
            }
            // quem está usando
            Row(Modifier.fillMaxWidth().background(Color(0xFF061226)).navigationBarsPadding().padding(horizontal = 12.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                Avatar(me.id, me.name, me.avatar, 36)
                Column(Modifier.weight(1f).padding(start = 10.dp)) {
                    Text(me.name, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("@" + me.username, color = Muted, fontSize = 12.sp, maxLines = 1)
                }
                IconButton(onClick = { close(); vm.settingsOpen = true }) { Icon(Icons.Default.Settings, "Configurações", tint = Muted) }
            }
        }
    }
}

// ── chat ──
private val PT = Locale("pt", "BR")
private fun dayKey(at: Long): Int { val c = Calendar.getInstance(); c.timeInMillis = at; return c.get(Calendar.YEAR) * 1000 + c.get(Calendar.DAY_OF_YEAR) }
private fun whenText(at: Long): String {
    val today = dayKey(System.currentTimeMillis()); val d = dayKey(at)
    val y = Calendar.getInstance().apply { add(Calendar.DAY_OF_YEAR, -1) }.let { dayKey(it.timeInMillis) }
    val hm = SimpleDateFormat("HH:mm", PT).format(Date(at))
    return when (d) { today -> "Hoje às $hm"; y -> "Ontem às $hm"; else -> SimpleDateFormat("dd/MM/yyyy HH:mm", PT).format(Date(at)) }
}
private fun sameDay(a: Long, b: Long) = dayKey(a) == dayKey(b)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ChatScreen(vm: NativeVm, me: NMe, openWeb: (String) -> Unit) {
    var reportMsg by remember { mutableStateOf<NMsg?>(null) }   // v7.73
    val list = rememberLazyListState()
    val msgs = vm.messages
    var sheet by remember { mutableStateOf<NMsg?>(null) }
    var viewer by remember { mutableStateOf<NAtt?>(null) }
    var reactFor by remember { mutableStateOf<NMsg?>(null) }   // v7.65: escolher qualquer emoji para reagir
    var flash by remember { mutableStateOf<Long?>(null) }
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    // v7.65: ir até a mensagem (busca, fixadas) e destacar por um instante
    val jt = vm.jumpTarget
    LaunchedEffect(jt, msgs.size) {
        if (jt == null) return@LaunchedEffect
        val i = msgs.indexOfFirst { it.id == jt }; if (i < 0) return@LaunchedEffect
        list.scrollToItem(msgs.size - 1 - i)
        vm.jumpTarget = null; flash = jt; delay(2200); if (flash == jt) flash = null
    }
    // nova mensagem com a lista no fim: continua no fim
    val count = msgs.size
    LaunchedEffect(count) { if (list.firstVisibleItemIndex <= 2) list.animateScrollToItem(0) }
    // perto do topo: carrega as mais antigas
    val nearTop by remember { derivedStateOf { val l = list.layoutInfo; l.totalItemsCount > 0 && (l.visibleItemsInfo.lastOrNull()?.index ?: 0) >= l.totalItemsCount - 5 } }
    LaunchedEffect(nearTop) { if (nearTop) vm.loadOlder() }
    // baixar no Android 7–9 precisa da permissão de gravação
    var pendingDl by remember { mutableStateOf<NAtt?>(null) }
    val perm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> val a = pendingDl; pendingDl = null; if (ok && a != null) startDownload(ctx, vm, a) else if (!ok) vm.toast("Sem permissão para salvar em Downloads.") }
    val download: (NAtt) -> Unit = dl@{ a ->
        if (a.temp) { vm.toast("Arquivo de mensagem temporária: dá para ver aqui, mas não salvar no celular."); return@dl }   // v7.70
        if (Build.VERSION.SDK_INT < 29 && ContextCompat.checkSelfPermission(ctx, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) { pendingDl = a; perm.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE) }
        else startDownload(ctx, vm, a)
    }

    Column(Modifier.fillMaxSize().imePadding()) {
        Box(Modifier.weight(1f)) {
            when {
                vm.loadingMsgs && msgs.isEmpty() -> CircularProgressIndicator(Modifier.align(Alignment.Center), color = Accent)
                vm.msgError.isNotEmpty() && msgs.isEmpty() -> Column(Modifier.align(Alignment.Center).padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(vm.msgError, color = Muted); TextButton(onClick = { vm.retryMessages() }) { Text("Tentar de novo") }
                }
                msgs.isEmpty() -> Text("Ainda não há mensagens aqui. Diga oi! 👋", color = Muted, modifier = Modifier.align(Alignment.Center))
            }
            LazyColumn(Modifier.fillMaxSize().testTag("mensagens"), state = list, reverseLayout = true, contentPadding = PaddingValues(bottom = 8.dp, top = 8.dp)) {
                val n = msgs.size
                items(n, key = { msgs[n - 1 - it].id }) { ri ->
                    val i = n - 1 - ri
                    val m = msgs[i]; val prev = msgs.getOrNull(i - 1)
                    val newDay = prev == null || !sameDay(prev.at, m.at)
                    val compact = !newDay && prev != null && prev.userId == m.userId && m.reply == null && m.at - prev.at < 7 * 60_000 && prev.type == m.type
                    Column {
                        if (newDay) DaySep(m.at)
                        MessageRow(vm, me, m, compact, onLong = { sheet = m }, onImage = { viewer = it }, onFile = download, openWeb = openWeb, highlight = flash == m.id, onReact = { reactFor = m })
                    }
                }
                if (vm.loadingOlder) item { Box(Modifier.fillMaxWidth().padding(12.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp) } }
            }
            if (vm.detached) Box(Modifier.align(Alignment.BottomCenter).padding(10.dp).clip(RoundedCornerShape(18.dp)).background(Accent).clickable { vm.backToLatest() }.padding(horizontal = 14.dp, vertical = 8.dp)) {
                Text("↓ Ir para as mensagens recentes", color = Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = 13.sp)
            }
        }
        val typers = vm.typing.values.map { it.first }
        if (typers.isNotEmpty()) Text((if (typers.size == 1) typers[0] + " está digitando…" else typers.take(3).joinToString(", ") + " estão digitando…"),
            color = Muted, fontSize = 12.sp, modifier = Modifier.padding(start = 16.dp, bottom = 2.dp))
        val here = vm.uploads.filter { it.path == vm.filesPath }
        for (u in here) UploadRow(u, { vm.retryUpload(u) }, { vm.cancelUpload(u) })
        Composer(vm)
    }

    sheet?.let { m ->
        ModalBottomSheet(onDismissRequest = { sheet = null }, containerColor = Panel) {
            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp), horizontalArrangement = Arrangement.SpaceEvenly) {
                for (e in listOf("👍", "❤️", "😂", "😮", "😢", "🔥")) Box(Modifier.size(44.dp).clip(CircleShape).background(InputBg).clickable { vm.react(m, e); sheet = null }, contentAlignment = Alignment.Center) { Text(e, fontSize = 21.sp) }
                Box(Modifier.size(44.dp).clip(CircleShape).background(InputBg).clickable { sheet = null; reactFor = m }, contentAlignment = Alignment.Center) { Text("＋", fontSize = 21.sp, color = Accent) }   // v7.65: qualquer emoji
            }
            Spacer(Modifier.height(8.dp))
            SheetItem("↩️  Responder") { vm.editing = null; vm.replyTo = m; sheet = null }
            if (m.content.isNotEmpty() && m.att == null) SheetItem("📋  Copiar texto") {
                (ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("VYRON", m.content)); sheet = null
            }
            if (m.userId == me.id && m.att == null && m.type == "Text") SheetItem("✏️  Editar") { vm.replyTo = null; vm.editing = m; sheet = null }
            if (vm.view == "channel" && m.threadId == 0L && !m.pending) SheetItem(if (m.threadCount > 0) "💬  Ver o tópico (${m.threadCount})" else "💬  Criar tópico") { sheet = null; vm.openThread(m) }   // v7.65
            if (m.threadId == 0L && !m.pending) SheetItem(if (m.pinned) "📌  Desafixar" else "📌  Fixar") { sheet = null; vm.setPinned(m, !m.pinned) }
            SheetItem("🌐  Abrir na versão completa") { sheet = null; openWeb(vm.webRoute()) }
            if (m.userId == me.id) SheetItem("🗑️  Excluir", Red) { sheet = null; vm.delete(m) }
            if (m.userId != me.id && !m.bot && m.userId > 0 && !m.pending) SheetItem("⚑  Denunciar mensagem", Red) { sheet = null; reportMsg = m }   // v7.73
            Spacer(Modifier.navigationBarsPadding().height(12.dp))
        }
    }
    viewer?.let { a -> ImageViewer(a, onClose = { viewer = null }, onDownload = { download(a) }) }
    reportMsg?.let { m -> ReportDialog(if (vm.view == "dm") "dm" else "message", m.author, null, m.id) { reportMsg = null } }
    reactFor?.let { m -> EmojiPicker(ctx, { reactFor = null }) { e -> reactFor = null; vm.react(m, e) } }
    vm.threadRoot?.let { ThreadScreen(vm, me, it, openWeb, onFile = download) }
}

private fun startDownload(ctx: Context, vm: NativeVm, a: NAtt) {
    vm.toast("Baixando ${a.name}…")
    (ctx as? FragmentActivity)?.let { act ->
        kotlinx.coroutines.CoroutineScope(kotlinx.coroutines.Dispatchers.Main).launch {
            try { VyDownloads.download(act.applicationContext, a.id, a.name, a.type); vm.toast("${a.name} salvo em Downloads.") }
            catch (e: Exception) { vm.toast("Não deu para baixar: " + (e.message ?: "")) }
        }
    }
}

@Composable
private fun SheetItem(text: String, color: Color = Color.Unspecified, onClick: () -> Unit) {
    Text(text, color = color, fontSize = 16.sp, modifier = Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 24.dp, vertical = 14.dp))
}

@Composable
private fun DaySep(at: Long) {
    Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        HorizontalDivider(Modifier.weight(1f), color = Color(0xFF1B3358))
        Text(SimpleDateFormat("d 'de' MMMM 'de' yyyy", PT).format(Date(at)), color = Muted, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(horizontal = 10.dp))
        HorizontalDivider(Modifier.weight(1f), color = Color(0xFF1B3358))
    }
}

@OptIn(ExperimentalFoundationApi::class, ExperimentalLayoutApi::class)
@Composable
internal fun MessageRow(vm: NativeVm, me: NMe, m: NMsg, compact: Boolean, onLong: () -> Unit, onImage: (NAtt) -> Unit, onFile: (NAtt) -> Unit, openWeb: (String) -> Unit,
                        highlight: Boolean = false, inThread: Boolean = false, onReact: (() -> Unit)? = null) {
    Row(Modifier.fillMaxWidth().background(if (highlight) Color(0x3322E4D6) else Color.Transparent).combinedClickable(onClick = {}, onLongClick = onLong).padding(start = 12.dp, end = 12.dp, top = if (compact) 1.dp else if (NTheme.compact) 4.dp else 10.dp)   /* v7.67: modo compacto */) {
        Box(Modifier.width(if (NTheme.compact) 40.dp else 48.dp).clickable(enabled = !compact && m.userId > 0) { vm.profileUid = m.userId }) { if (!compact) Avatar(m.userId, m.author, m.avatar, if (NTheme.compact) 32 else 40) }
        Column(Modifier.weight(1f)) {
            m.reply?.let { r ->
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(bottom = 2.dp)) {
                    Text("↪ ", color = Muted, fontSize = 12.sp)
                    Text(r.author + ": " + r.content.replace('\n', ' '), color = Muted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            if (!compact) Row(verticalAlignment = Alignment.CenterVertically) {
                Text(m.author, color = NText.color(m.userId), fontWeight = FontWeight.SemiBold, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false).clickable(enabled = m.userId > 0) { vm.profileUid = m.userId })
                if (m.bot) Text(" BOT", color = Accent, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                Text("  " + whenText(m.at), color = Muted, fontSize = 11.sp)
                if (m.pinned) Text("  📌", fontSize = 11.sp)
            }
            val att = m.att
            when {
                m.sticker != null -> StickerMsg(m.sticker) { vm.toast(it) }   // v7.64: figurinha (anima; tocar toca o som)
                m.card && m.cardJson.isNotEmpty() -> ShopCard(vm, m)   // v7.73: cartão da loja com os botões funcionando aqui
                m.card -> CardStub(m) { openWeb(vm.webRoute()) }
                att != null && m.type.equals("Voice", true) -> VoiceMsg(vm, att, temp = m.expiresAt > 0)
                att != null && att.once && (att.type.startsWith("image/") || att.type.startsWith("video/")) -> OnceCard(vm, me, m, att)   // v7.73: visualização única
                att != null && att.deleteMode.isEmpty() && att.type.startsWith("image/") && !m.type.equals("File", true) -> AttImage(att) { onImage(att) }
                att != null && att.deleteMode.isEmpty() && !att.gone && att.type.startsWith("video/") -> VideoCard(att) { onFile(att) }   // v7.64: toca enquanto baixa + menu ⌄
                att != null -> FileCard(att) { onFile(att) }
                m.type != "Text" && m.type != "Image" && m.type != "File" && m.type != "Video" ->
                    Text(m.content, color = Muted, fontStyle = FontStyle.Italic, fontSize = 14.sp)
                else -> Row(verticalAlignment = Alignment.Bottom) {
                    Text(NText.format(m.content, me.username), color = TextNormal, fontSize = 15.sp, lineHeight = 21.sp)
                    if (m.edited) Text(" (editado)", color = Muted, fontSize = 10.sp)
                }
            }
            if (m.reactions.isNotEmpty()) FlowRow(Modifier.padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(4.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                for (r in m.reactions) Row(Modifier.clip(RoundedCornerShape(8.dp)).background(if (r.mine) Color(0x3322E4D6) else InputBg)
                    .border(1.dp, if (r.mine) Accent else Color.Transparent, RoundedCornerShape(8.dp)).clickable { vm.react(m, r.emoji) }.padding(horizontal = 8.dp, vertical = 3.dp)) {
                    Text(r.emoji, fontSize = 14.sp); Spacer(Modifier.width(4.dp)); Text(r.count.toString(), fontSize = 13.sp, color = if (r.mine) Accent else TextNormal)
                }
                if (onReact != null) Box(Modifier.clip(RoundedCornerShape(8.dp)).background(InputBg).clickable(onClick = onReact).padding(horizontal = 9.dp, vertical = 3.dp)) { Text("☺＋", fontSize = 13.sp, color = Muted) }   // v7.65: reagir com qualquer emoji
            }
            if (m.threadCount > 0 && !inThread) Text("💬 ${m.threadCount} " + (if (m.threadCount == 1) "resposta" else "respostas"), color = Accent, fontSize = 13.sp, fontWeight = FontWeight.SemiBold,
                modifier = Modifier.padding(top = 4.dp).clickable { vm.openThread(m) })   // v7.65: tópico nativo
        }
    }
}

@Composable
private fun CardStub(m: NMsg, open: () -> Unit) {
    Column(Modifier.padding(top = 4.dp).clip(RoundedCornerShape(10.dp)).background(InputBg).clickable(onClick = open).padding(12.dp)) {
        Text("🛒 " + m.content.take(300), color = TextNormal, fontSize = 14.sp)
        Text("Abrir na versão completa", color = Accent, fontSize = 12.sp, modifier = Modifier.padding(top = 6.dp))
    }
}

@Composable
private fun AttImage(a: NAtt, onClick: () -> Unit) {
    val img = netImage("/api/files/${a.id}/thumb", 720, disk = !a.temp)   // v7.71: miniatura guardada (cifrada), menos a temporária
    Box(Modifier.padding(top = 4.dp).widthIn(max = 300.dp).heightIn(min = 80.dp, max = 360.dp).clip(RoundedCornerShape(10.dp)).background(InputBg).clickable(onClick = onClick)) {
        if (img != null) Image(img, a.name, Modifier.widthIn(max = 300.dp).aspectRatio(img.width.toFloat() / maxOf(1, img.height), matchHeightConstraintsFirst = false), contentScale = ContentScale.Fit)
        else Box(Modifier.size(220.dp, 140.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp) }
    }
}

@Composable
private fun FileCard(a: NAtt, onDownload: () -> Unit) {
    val ico = when { a.type.startsWith("video/") -> "🎬"; a.type.startsWith("image/") -> "🖼️"; a.type.startsWith("audio/") -> "🎵"; a.type.contains("pdf") -> "📕"; else -> "📎" }
    Row(Modifier.padding(top = 4.dp).widthIn(max = 320.dp).clip(RoundedCornerShape(10.dp)).background(InputBg).clickable(enabled = !a.gone, onClick = onDownload).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(ico, fontSize = 26.sp)
        Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
            Text(a.name, color = Color(0xFF5EEAD4), fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
            Text(if (a.gone) "não está mais disponível" else NText.size(a.size) + if (a.deleteMode.isNotEmpty()) " • some depois de baixado" else "", color = Muted, fontSize = 12.sp)
        }
        if (!a.gone) Text("⬇", color = Accent, fontSize = 20.sp)
    }
}

/** v7.65: velocidade dos áudios (1×, 1,5×, 2×) — vale para todos e fica guardada no celular */
object VoiceRate {
    var value by mutableFloatStateOf(0f)
    fun get(c: Context): Float { if (value == 0f) value = c.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE).getFloat("voiceRate", 1f).takeIf { it in listOf(1f, 1.5f, 2f) } ?: 1f; return value }
    fun next(c: Context): Float { val n = when (get(c)) { 1f -> 1.5f; 1.5f -> 2f; else -> 1f }; value = n; c.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE).edit().putFloat("voiceRate", n).apply(); return n }
    fun label(r: Float) = if (r == 1.5f) "1,5×" else r.toInt().toString() + "×"
    fun apply(p: MediaPlayer?, r: Float) { try { if (p != null && p.isPlaying) p.playbackParams = p.playbackParams.setSpeed(r) } catch (e: Exception) { } }
}

@Composable
private fun VoiceMsg(vm: NativeVm, a: NAtt, temp: Boolean = false) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var playing by remember { mutableStateOf(false) }
    var loading by remember { mutableStateOf(false) }
    var pos by remember { mutableIntStateOf(0) }
    val player = remember { arrayOfNulls<MediaPlayer>(1) }
    val rate = VoiceRate.value.takeIf { it > 0f } ?: VoiceRate.get(ctx)
    DisposableEffect(a.id) { onDispose { player[0]?.release(); player[0] = null } }
    LaunchedEffect(playing) { while (playing) { pos = try { player[0]?.currentPosition ?: 0 } catch (e: Exception) { 0 }; delay(250) } }
    LaunchedEffect(rate) { VoiceRate.apply(player[0], rate) }
    val total = a.durMs
    val shown = if (playing || pos > 0) pos else total
    Row(Modifier.padding(top = 4.dp).clip(RoundedCornerShape(20.dp)).background(InputBg).padding(horizontal = 6.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        IconButton(enabled = !a.gone && !loading, onClick = {
            val p = player[0]
            if (playing && p != null) { p.pause(); playing = false; return@IconButton }
            if (p != null) { p.start(); VoiceRate.apply(p, VoiceRate.get(ctx)); playing = true; return@IconButton }
            loading = true
            scope.launch {
                try {
                    // v7.70: toca da memória; só fica guardado (criptografado) o áudio que não é temporário nem some sozinho • v7.71: o guardado toca em pedaços
                    val b = if (a.once) VyDownloads.audio(ctx, "/api/files/${a.id}/listen", "POST", keep = false) else VyDownloads.audio(ctx, "/api/files/${a.id}", keep = !temp)
                    val mp = MediaPlayer().apply { setDataSource(b); prepare(); setOnCompletionListener { playing = false; pos = 0; if (a.once) { release(); player[0] = null } } }
                    player[0] = mp; mp.start(); VoiceRate.apply(mp, VoiceRate.get(ctx)); playing = true
                } catch (e: Exception) { vm.toast(e.message ?: "Não deu para tocar o áudio.") }
                finally { loading = false }
            }
        }) {
            if (loading) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
            else if (playing) Text("❚❚", color = Accent, fontWeight = FontWeight.Bold) else Icon(Icons.Default.PlayArrow, "Ouvir", tint = Accent)
        }
        if (!a.gone && total > 0) LinearProgressIndicator(progress = { if (total > 0) (pos.toFloat() / total).coerceIn(0f, 1f) else 0f },
            modifier = Modifier.width(70.dp).padding(end = 8.dp), color = Accent, trackColor = Color(0xFF1B3358))
        val secs = shown / 1000
        Text("🎤 " + (if (a.gone) "áudio já ouvido" else "%d:%02d".format(secs / 60, secs % 60)) + (if (a.once && !a.gone) " • ouvir uma vez" else ""), color = TextNormal, fontSize = 14.sp, modifier = Modifier.padding(end = 6.dp))
        if (!a.gone) Box(Modifier.padding(end = 6.dp).clip(RoundedCornerShape(10.dp)).background(if (rate != 1f) Accent else Color(0xFF1B3358)).clickable { VoiceRate.next(ctx) }
            .padding(horizontal = 8.dp, vertical = 3.dp)) { Text(VoiceRate.label(rate), color = if (rate != 1f) Color(0xFF04201E) else TextNormal, fontSize = 12.sp, fontWeight = FontWeight.Bold) }
    }
}

@Composable
private fun ImageViewer(a: NAtt, onClose: () -> Unit, onDownload: () -> Unit) {
    // v7.70: foto de mensagem temporária: sem "Baixar" e sem print/gravação da tela enquanto aberta
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false, securePolicy = if (a.temp) androidx.compose.ui.window.SecureFlagPolicy.SecureOn else androidx.compose.ui.window.SecureFlagPolicy.Inherit)) {
        var scale by remember { mutableFloatStateOf(1f) }
        var off by remember { mutableStateOf(androidx.compose.ui.geometry.Offset.Zero) }
        val full = netImage("/api/files/${a.id}", 2048) ?: netImage("/api/files/${a.id}/thumb", 720)
        Box(Modifier.fillMaxSize().background(Color(0xF0000000))) {
            if (full != null) Image(full, a.name, Modifier.fillMaxSize().pointerInput(Unit) {
                detectTransformGestures { _, pan, zoom, _ -> scale = (scale * zoom).coerceIn(1f, 6f); off = if (scale == 1f) androidx.compose.ui.geometry.Offset.Zero else off + pan }
            }.graphicsLayer(scaleX = scale, scaleY = scale, translationX = off.x, translationY = off.y), contentScale = ContentScale.Fit)
            else CircularProgressIndicator(Modifier.align(Alignment.Center), color = Accent)
            Row(Modifier.align(Alignment.TopEnd).statusBarsPadding().padding(8.dp)) {
                if (a.temp) Text("⌛ temporária", color = Color.White, fontSize = 13.sp, modifier = Modifier.align(Alignment.CenterVertically).padding(end = 8.dp))
                else TextButton(onClick = onDownload) { Text("Baixar", color = Color.White) }
                IconButton(onClick = onClose) { Icon(Icons.Default.Close, "Fechar", tint = Color.White) }
            }
        }
    }
}

@Composable
private fun UploadRow(u: NUp, retry: () -> Unit, cancel: () -> Unit) {
    val bad = u.state == "failed"
    Row(Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 2.dp).clip(RoundedCornerShape(10.dp)).background(if (bad) Color(0x1FE0242F) else InputBg)
        .clickable(enabled = bad, onClick = retry).padding(horizontal = 10.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (u.name.matches(Regex("(?i).*\\.(jpe?g|png|webp|heic|heif)$"))) "🖼️" else "📎", fontSize = 18.sp)
        Column(Modifier.weight(1f).padding(horizontal = 8.dp)) {
            Text(u.name, maxLines = 1, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
            if (bad) Text((u.error.ifEmpty { "Não enviada" }) + " — tocar para tentar de novo", color = Red, fontSize = 12.sp)
            else {
                LinearProgressIndicator(progress = { u.pct / 100f }, modifier = Modifier.fillMaxWidth().padding(vertical = 3.dp), color = Accent)
                Text(when (u.state) { "preparing" -> "preparando a foto"; "queued" -> "na fila"; "waiting" -> "a conexão caiu — tentando de novo"; else -> "enviando ${u.pct}%" }, color = Muted, fontSize = 11.sp)
            }
        }
        IconButton(onClick = cancel, modifier = Modifier.size(28.dp)) { Icon(Icons.Default.Close, "Cancelar", tint = Muted, modifier = Modifier.size(16.dp)) }
    }
}

@Composable
private fun Composer(vm: NativeVm) {
    var text by rememberSaveable(vm.channelId, vm.dmId) { mutableStateOf("") }
    var attach by remember { mutableStateOf(false) }
    var emojis by remember { mutableStateOf(false) }
    var stickers by remember { mutableStateOf(false) }   // v7.64
    val ctx = LocalContext.current
    // v7.63: mensagem de áudio gravada pelo Android (o botão 🎙 aparece com o campo vazio, como no WhatsApp)
    val recorder = remember { VoiceRecorder(ctx.applicationContext) }
    var recording by remember { mutableStateOf(false) }
    var once by remember { mutableStateOf(false) }
    DisposableEffect(Unit) { onDispose { recorder.stop(discard = true) } }
    val startRec = {
        if (recorder.start()) { once = false; recording = true } else vm.toast("Não deu para usar o microfone agora (está numa chamada?).")
    }
    val micPerm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok -> if (ok) startRec() else vm.toast("Sem acesso ao microfone. Libere em Configurações › Apps › VYRON › Permissões.") }
    val ed = vm.editing
    LaunchedEffect(ed?.id) { if (ed != null) text = ed.content }
    val photos = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(10)) { vm.attach(it) }
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { vm.attach(it) }
    val onceLauncher = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { u -> if (u != null) vm.attach(listOf(u), once = true) }   // v7.73
    BackHandler(vm.replyTo != null || ed != null || recording) {
        if (recording) { recorder.stop(discard = true); recording = false; return@BackHandler }
        vm.replyTo = null; if (ed != null) { vm.editing = null; text = "" }
    }
    Column(Modifier.fillMaxWidth().background(Bg).navigationBarsPadding()) {
        val bar = when { ed != null -> "Editando a mensagem"; vm.replyTo != null -> "Respondendo a " + vm.replyTo!!.author; else -> null }
        if (bar != null) Row(Modifier.fillMaxWidth().background(Panel).padding(start = 16.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(bar, color = Muted, fontSize = 13.sp, modifier = Modifier.weight(1f))
            IconButton(onClick = { vm.replyTo = null; if (ed != null) { vm.editing = null; text = "" } }) { Icon(Icons.Default.Close, "Cancelar", tint = Muted) }
        }
        if (recording) {
            RecordingBar(recorder, once, { once = it }, cancel = { recorder.stop(discard = true); recording = false }, send = {
                val r = recorder.stop(); recording = false
                if (r == null) vm.toast("Áudio curto demais (segure pelo menos 1 segundo).")
                else if (!sendVoice(ctx, vm.filesPath, r.first, r.second, r.third, once)) vm.toast("Não deu para enviar o áudio.")
            })
            return@Column
        }
        Row(Modifier.fillMaxWidth().padding(8.dp), verticalAlignment = Alignment.Bottom) {
            Box {
                IconButton(onClick = { attach = true }, enabled = ed == null) { Icon(Icons.Default.Add, "Enviar foto ou arquivo", tint = Muted) }
                DropdownMenu(attach, { attach = false }) {
                    DropdownMenuItem(text = { Text("🖼️  Fotos e vídeos") }, onClick = { attach = false; photos.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) })
                    DropdownMenuItem(text = { Text("📎  Arquivo") }, onClick = { attach = false; files.launch(arrayOf("*/*")) })
                    DropdownMenuItem(text = { Text("1️⃣  Visualização única (foto ou vídeo)") }, onClick = { attach = false; onceLauncher.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) })   // v7.73
                }
            }
            TextField(
                value = text, onValueChange = { text = it; if (it.isNotBlank()) vm.typingNow() },
                placeholder = { Text(if (vm.view == "dm") "Conversar com " + (vm.dm?.name ?: "") else "Conversar em #" + (vm.channel?.name ?: ""), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                modifier = Modifier.weight(1f).testTag("campo"), maxLines = 6, shape = RoundedCornerShape(22.dp),
                trailingIcon = { Row { if (ed == null) IconButton(onClick = { stickers = true }) { Text("🏷️", fontSize = 19.sp) }; IconButton(onClick = { emojis = true }) { Text("😊", fontSize = 20.sp) } } },
                colors = TextFieldDefaults.colors(focusedContainerColor = InputBg, unfocusedContainerColor = InputBg, focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent),
                keyboardOptions = KeyboardOptions(capitalization = androidx.compose.ui.text.input.KeyboardCapitalization.Sentences)
            )
            if (text.isBlank() && ed == null) IconButton(onClick = {
                if (androidx.core.content.ContextCompat.checkSelfPermission(ctx, android.Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) startRec()
                else micPerm.launch(android.Manifest.permission.RECORD_AUDIO)
            }) { Text("🎙️", fontSize = 22.sp) }
            else IconButton(onClick = { val t = text; if (t.isNotBlank()) { text = ""; vm.send(t) { ok -> if (!ok && text.isEmpty()) text = t } } }, enabled = text.isNotBlank()) {
                Icon(Icons.AutoMirrored.Filled.Send, "Enviar", tint = if (text.isNotBlank()) Accent else Muted)
            }
        }
    }
    if (emojis) EmojiPicker(ctx, { emojis = false }) { e -> text += e }
    if (stickers) StickerPicker({ stickers = false }, { k -> vm.sendSticker(k) }) { vm.toast(it) }
}


// ── v7.60: conversas diretas e amigos ──
private val Green = Color(0xFF3DFFA2)
private fun statusColor(st: String) = when (st.lowercase()) { "online" -> Green; "idle", "ausente", "away" -> Color(0xFFFFC857); "dnd", "ocupado", "busy" -> Red; else -> Color(0xFF6B7F99) }
private fun statusText(st: String) = when (st.lowercase()) { "online" -> "Online"; "idle", "ausente", "away" -> "Ausente"; "dnd", "ocupado", "busy" -> "Não perturbe"; else -> "Offline" }

@Composable
private fun Presence(id: Int, name: String, url: String, status: String, size: Int = 40) {
    Box {
        Avatar(id, name, url, size)
        Box(Modifier.align(Alignment.BottomEnd).size((size / 3.2).dp).clip(CircleShape).background(Panel).padding(2.dp).clip(CircleShape).background(statusColor(status)))
    }
}

@Composable
private fun DmPanel(vm: NativeVm, me: NMe, openWeb: (String) -> Unit, close: () -> Unit) {
    Column(Modifier.fillMaxHeight().fillMaxWidth()) {
        Text("Conversas", fontWeight = FontWeight.Bold, fontSize = 17.sp, modifier = Modifier.padding(16.dp))
        HorizontalDivider(color = Color(0xFF030812))
        LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(vertical = 8.dp)) {
            item(key = "amigos") {
                Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 1.dp).clip(RoundedCornerShape(8.dp))
                    .background(if (vm.view == "friends") Color(0xFF183459) else Color.Transparent)
                    .clickable { vm.showFriends(); close() }.padding(horizontal = 10.dp, vertical = 11.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text("👥", fontSize = 18.sp, modifier = Modifier.width(34.dp))
                    Text("Amigos", fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                    if (vm.pendingIn > 0) Badge(containerColor = Red) { Text(vm.pendingIn.toString()) }
                }
                Text("MENSAGENS DIRETAS", color = Muted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 16.dp, top = 14.dp, bottom = 4.dp))
                if (vm.dms.isEmpty()) Text("Nenhuma conversa ainda. Abra pela lista de amigos.", color = Muted, fontSize = 13.sp, modifier = Modifier.padding(16.dp))
            }
            items(vm.dms, key = { "dm${it.id}" }) { d ->
                val sel = vm.view == "dm" && d.id == vm.dmId
                Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 1.dp).clip(RoundedCornerShape(8.dp))
                    .background(if (sel) Color(0xFF183459) else Color.Transparent)
                    .clickable { vm.openDm(d.id); close() }.padding(horizontal = 8.dp, vertical = 7.dp), verticalAlignment = Alignment.CenterVertically) {
                    Presence(d.otherUserId, d.name, d.avatar, d.status, 38)
                    Column(Modifier.weight(1f).padding(start = 10.dp)) {
                        Text(d.name, color = if (sel || d.unread > 0) Color.White else TextNormal, fontWeight = if (d.unread > 0) FontWeight.Bold else FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        if (d.last.isNotEmpty()) Text(d.last.replace('\n', ' '), color = Muted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                    if (d.unread > 0) Badge(containerColor = Red) { Text(if (d.unread > 99) "99+" else d.unread.toString()) }
                }
            }
        }
        Row(Modifier.fillMaxWidth().background(Color(0xFF061226)).navigationBarsPadding().padding(horizontal = 12.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            Avatar(me.id, me.name, me.avatar, 36)
            Column(Modifier.weight(1f).padding(start = 10.dp)) {
                Text(me.name, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text("@" + me.username, color = Muted, fontSize = 12.sp, maxLines = 1)
            }
            IconButton(onClick = { close(); vm.settingsOpen = true }) { Icon(Icons.Default.Settings, "Configurações", tint = Muted) }
        }
    }
}

@Composable
private fun FriendsScreen(vm: NativeVm) {
    var tab by rememberSaveable { mutableIntStateOf(0) }
    var q by rememberSaveable { mutableStateOf("") }
    var remove by remember { mutableStateOf<NFriend?>(null) }
    LaunchedEffect(tab) { if (tab == 3) vm.search(q) }
    Column(Modifier.fillMaxSize()) {
        val tabs = listOf("Online", "Todos", "Pendentes" + if (vm.pending.isNotEmpty()) " (${vm.pending.size})" else "", "Adicionar")
        ScrollableTabRow(selectedTabIndex = tab, containerColor = Bg, edgePadding = 8.dp) {
            tabs.forEachIndexed { i, t -> Tab(selected = tab == i, onClick = { tab = i }, text = { Text(t, maxLines = 1) }) }
        }
        when (tab) {
            0, 1 -> {
                val list = if (tab == 0) vm.friends.filter { it.status != "Offline" } else vm.friends.toList()
                LazyColumn(Modifier.fillMaxSize().navigationBarsPadding(), contentPadding = PaddingValues(vertical = 8.dp)) {
                    item { Text((if (tab == 0) "ONLINE" else "TODOS OS AMIGOS") + " — " + list.size, color = Muted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(16.dp, 8.dp)) }
                    if (list.isEmpty()) item { Text(if (tab == 0) "Nenhum amigo online agora." else "Você ainda não adicionou amigos. Toque em \"Adicionar\".", color = Muted, modifier = Modifier.padding(16.dp)) }
                    items(list, key = { "f${it.id}" }) { f ->
                        PersonRow(f.id, f.name, "@" + f.username + " • " + statusText(f.status), f.avatar, f.status) {
                            IconButton(onClick = { vm.dmWith(f.id) }) { Text("💬", fontSize = 18.sp) }
                            IconButton(onClick = { remove = f }) { Icon(Icons.Default.Close, "Desfazer amizade", tint = Muted) }
                        }
                    }
                }
            }
            2 -> LazyColumn(Modifier.fillMaxSize().navigationBarsPadding(), contentPadding = PaddingValues(vertical = 8.dp)) {
                if (vm.pending.isEmpty()) item { Text("Nenhum pedido de amizade.", color = Muted, modifier = Modifier.padding(16.dp)) }
                items(vm.pending, key = { "p${it.id}" }) { p ->
                    PersonRow(p.userId, p.name, "@" + p.username + if (p.incoming) " • quer ser seu amigo" else " • pedido enviado", "", "") {
                        if (p.incoming) {
                            IconButton(onClick = { vm.answerRequest(p, true) }) { Icon(Icons.Default.Check, "Aceitar", tint = Green) }
                            IconButton(onClick = { vm.answerRequest(p, false) }) { Icon(Icons.Default.Close, "Recusar", tint = Red) }
                        } else TextButton(onClick = { vm.removeFriend(p.userId) }) { Text("Cancelar", color = Muted) }
                    }
                }
            }
            else -> Column(Modifier.fillMaxSize()) {
                OutlinedTextField(q, { q = it; vm.search(it) }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(12.dp),
                    placeholder = { Text("Nome de usuário (ex.: @maria_23)") }, leadingIcon = { Icon(Icons.Default.Search, null) },
                    trailingIcon = { if (vm.finding) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp) })
                Text(if (q.isBlank()) "PESSOAS QUE VOCÊ TALVEZ CONHEÇA" else "RESULTADOS", color = Muted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 16.dp))
                LazyColumn(Modifier.fillMaxSize().imePadding().navigationBarsPadding(), contentPadding = PaddingValues(vertical = 8.dp)) {
                    if (vm.found.isEmpty() && !vm.finding) item {
                        Text(if (q.trim().length == 1) "Digite pelo menos 2 letras." else if (q.isBlank()) "Entre em servidores e faça amigos: quem estiver com você por lá aparece aqui." else "Ninguém encontrado. Confira o nome de usuário.", color = Muted, modifier = Modifier.padding(16.dp))
                    }
                    items(vm.found, key = { "u${it.id}" }) { u ->
                        PersonRow(u.id, u.name, "@" + u.username, u.avatar, if (u.relationship == "Friend") u.status else "") {
                            when (u.relationship) {
                                "Friend" -> IconButton(onClick = { vm.dmWith(u.id) }) { Text("💬", fontSize = 18.sp) }
                                "Outgoing", "Pending" -> Text("Pedido enviado", color = Muted, fontSize = 12.sp, modifier = Modifier.padding(end = 8.dp))
                                "Blocked" -> Text("Bloqueado", color = Muted, fontSize = 12.sp, modifier = Modifier.padding(end = 8.dp))
                                "Incoming" -> Button(onClick = { vm.friendRequest(u.id) }, contentPadding = PaddingValues(horizontal = 12.dp)) { Text("Aceitar") }
                                else -> Button(onClick = { vm.friendRequest(u.id) }, contentPadding = PaddingValues(horizontal = 12.dp)) { Text("Adicionar") }
                            }
                        }
                    }
                }
            }
        }
    }
    remove?.let { f ->
        AlertDialog(onDismissRequest = { remove = null }, title = { Text("Desfazer amizade?") }, text = { Text("${f.name} sai da sua lista de amigos. A conversa continua.") },
            confirmButton = { TextButton(onClick = { remove = null; vm.removeFriend(f.id) }) { Text("Desfazer", color = Red) } },
            dismissButton = { TextButton(onClick = { remove = null }) { Text("Cancelar") } })
    }
}

@Composable
private fun PersonRow(id: Int, name: String, sub: String, avatar: String, status: String, actions: @Composable RowScope.() -> Unit) {
    val vm = NativeVm.get(LocalContext.current.applicationContext as android.app.Application)
    Row(Modifier.fillMaxWidth().clickable { vm.profileUid = id }.padding(horizontal = 12.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        if (status.isNotEmpty()) Presence(id, name, avatar, status, 42) else Avatar(id, name, avatar, 42)
        Column(Modifier.weight(1f).padding(horizontal = 12.dp)) {
            Text(name, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(sub, color = Muted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        actions()
    }
}
