//! vyron-core — motor nativo de voz do VYRON (etapa 1, teste curto).
//!
//! Entra numa sala LiveKit com o passe que o servidor do VYRON já entrega, publica o microfone pelo dispositivo de
//! áudio do próprio WebRTC (cancelamento de eco, supressão de ruído e controle de ganho do WebRTC, iguais aos do
//! navegador) e toca o som de quem está na sala. Não desenha nada: o app continua desenhando a sala.
//!
//! Interface C (chamada pelo C# com P/Invoke). Tudo que volta para o app é JSON numa função de retorno:
//!   {"t":"connected","ms":513,"me":"..."}         entrou na sala (tempo da conexão)
//!   {"t":"error","msg":"..."}                     falhou ao entrar
//!   {"t":"join","id":"...","name":"..."}          alguém entrou   •  {"t":"leave","id":"..."} alguém saiu
//!   {"t":"speakers","ids":["...",...]}            quem está falando agora
//!   {"t":"talk","ids":["...",...]}                quem está falando AGORA (medido no som que chega, como a página:
//!                                                 ~-38 dB, segura 300 ms; só quando a lista muda)
//!   {"t":"screenaudio","on":true|false}         som da tela no ar / parou (Etapa 2; "error" se não publicou)
//!   {"t":"pcnap"}                                 ~60 s de som do PC tocando sem vazar no microfone (fone de ouvido):
//!                                                 o app pode parar a captura do som do PC por um tempo
//!   {"t":"reconnecting"} / {"t":"reconnected"}    a rede piscou e o motor está voltando sozinho / voltou
//!   {"t":"disconnected","reason":"...","code":2}  saiu ("saiu") ou caiu de vez (code = motivo do LiveKit: 2 = a mesma
//!                                                 conta entrou em outro aparelho, 4 = removido pelo servidor)
//! A função de retorno é chamada de outra thread: o app passa para a thread da interface.
//!
//! Volume por pessoa: vy_set_volumes (usa um remendo pequeno no webrtc-sys/libwebrtc, ver native/vendor/VYRON-PATCH.txt).
//! Servidores STUN/TURN do VYRON: vy_set_ice antes de vy_connect (os mesmos da página; sem lista = os do LiveKit).
//! Seu microfone: vy_set_audio com as configurações de voz do app (eco/ganho/ruído do WebRTC, IA de ruído RNNoise,
//! corte de fundo e volume — ver capture.rs); anti-vazamento do som do PC com vy_set_pc_echo + vy_push_pc.
//! Ainda não tem: a IA "forte" (DeepFilterNet).

mod camera;
mod capture;
mod screen;

use std::collections::HashMap;
use std::ffi::{c_char, CStr, CString};
use std::sync::{Arc, OnceLock};
use std::time::{Duration, Instant};

use livekit::options::TrackPublishOptions;
use livekit::prelude::*;
use livekit::{AudioProcessingOptions, PlatformAudio};
use parking_lot::Mutex;
use serde_json::json;
use tokio::runtime::Runtime;
use tokio::sync::mpsc::UnboundedReceiver;

type Callback = extern "C" fn(*const c_char);

static RT: OnceLock<Runtime> = OnceLock::new();
static CALLBACK: Mutex<Option<Callback>> = Mutex::new(None);
static ENGINE: Mutex<Option<Engine>> = Mutex::new(None);
/// Cada entrada e cada saída avançam o número: uma entrada que termina depois de um "sair" (troca rápida de sala) vê que
/// ficou velha e fecha sozinha, sem virar uma conexão órfã tocando som.
static GEN: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
/// Servidores STUN/TURN do VYRON para as próximas entradas (os mesmos da página). Vazio = os que o servidor LiveKit mandar.
static ICE: Mutex<Vec<livekit::webrtc::peer_connection_factory::IceServer>> = Mutex::new(Vec::new());

/// Servidores STUN/TURN (JSON como o do navegador: [{"urls":"turn:..."|["..."],"username":"...","credential":"..."}]).
/// Valem a partir da próxima entrada. Devolve quantos foram aceitos.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_ice(json_text: *const c_char) -> i32 {
    let s = unsafe { text(json_text) };
    guarded("servidores TURN", -1, || {
        let v: serde_json::Value = serde_json::from_str(&s).unwrap_or_default();
        let list: Vec<_> = v
            .as_array()
            .map(|a| {
                a.iter()
                    .filter_map(|x| {
                        let urls: Vec<String> = match &x["urls"] {
                            serde_json::Value::String(u) => vec![u.clone()],
                            serde_json::Value::Array(us) => us.iter().filter_map(|u| u.as_str().map(str::to_string)).collect(),
                            _ => Vec::new(),
                        };
                        (!urls.is_empty()).then(|| livekit::webrtc::peer_connection_factory::IceServer {
                            urls,
                            username: x["username"].as_str().unwrap_or_default().to_string(),
                            password: x["credential"].as_str().unwrap_or_default().to_string(),
                        })
                    })
                    .collect()
            })
            .unwrap_or_default();
        let n = list.len() as i32;
        *ICE.lock() = list;
        n
    })
}

struct Engine {
    room: Arc<Room>,
    audio: PlatformAudio,
    mic: LocalAudioTrack,
    tasks: Vec<tokio::task::JoinHandle<()>>,
    mic_muted: bool,
    deaf: bool,
    /// o microfone está sendo capturado agora (mudo = captura parada: sem processamento de áudio e sem o ícone do Windows)
    capturing: bool,
    /// v7.92: o microfone foi publicado. false = sala onde ninguém fala (a "Ausente": o servidor não deixa publicar) — o motor
    /// fica só ouvindo, com o microfone sempre parado (antes a entrada falhava e o app voltava para o modo antigo)
    published: bool,
    /// último estado do microfone avisado ao app (mudo, capturando): o app manda "ensurdecer" e "mudo" juntos, e cada um
    /// reaplicava o estado — o log mostrava "microfone ligado" logo depois de "parado" sem nada ter mudado
    last_mic: Option<(bool, bool)>,
    /// pessoas com o som desligado por mim (continua desligado se ela sair e voltar)
    off: Vec<String>,
    /// volume da voz de cada pessoa (1 = normal, 0 = mudo, até 10) e o de quem não está na lista
    gains: HashMap<String, f64>,
    def_gain: f64,
    /// medidor de fala de cada um (uma tarefa por voz recebida, e a sua)
    meters: HashMap<String, tokio::task::JoinHandle<()>>,
}

/// Última vez que cada um passou do limite de fala.
static LOUD: Mutex<Option<HashMap<String, Instant>>> = Mutex::new(None);

/// Mede o som de uma voz recebida (cópia do áudio; quem toca continua sendo o áudio do WebRTC). Mesma regra da
/// página: RMS acima de 0,012 (~ -38 dB) = falando.
async fn meter(id: String, track: livekit::webrtc::audio_track::RtcAudioTrack) {
    use futures_util::StreamExt;
    let mut s = livekit::webrtc::audio_stream::native::NativeAudioStream::new(track, 16000, 1);
    while let Some(f) = s.next().await {
        let d = &f.data;
        if d.is_empty() {
            continue;
        }
        let sum: f64 = d.iter().map(|&x| { let v = x as f64 / 32768.0; v * v }).sum();
        if (sum / d.len() as f64).sqrt() > 0.012 {
            LOUD.lock().get_or_insert_with(HashMap::new).insert(id.clone(), Instant::now());
        }
    }
}

fn start_meter(e: &mut Engine, id: &str, track: livekit::webrtc::audio_track::RtcAudioTrack) {
    if let Some(old) = e.meters.remove(id) {
        old.abort();
    }
    e.meters.insert(id.to_string(), rt().spawn(meter(id.to_string(), track)));
}

/// O SEU nível: o som do microfone do dispositivo não passa por um medidor de faixa, então vem das estatísticas de envio
/// do WebRTC — a energia do som que sai (já com eco/ruído tratados e o mudo), entre duas leituras. A conta do WebRTC usa o
/// pico de cada trecho de 10 ms (não a média): 0,035 de pico ≈ os 0,012 de média da página. Só lê com o microfone aberto.
struct MyLevel {
    prev: Option<(f64, f64)>,
}

impl MyLevel {
    async fn loud(&mut self, mic: &LocalAudioTrack) -> bool {
        let open = ENGINE.lock().as_ref().map(|e| !e.mic_muted && !e.deaf).unwrap_or(false);
        if !open {
            self.prev = None;
            return false;
        }
        let Ok(stats) = mic.get_stats().await else { return false };
        for s in stats {
            if let livekit::webrtc::stats::RtcStats::MediaSource(m) = s {
                if m.source.kind != "audio" {
                    continue;
                }
                let now = (m.audio.total_audio_energy, m.audio.total_samples_duration);
                let prev = self.prev.replace(now);
                if let Some((e0, d0)) = prev {
                    let dd = now.1 - d0;
                    if dd > 0.0 {
                        return ((now.0 - e0) / dd).max(0.0).sqrt() > 0.035;
                    }
                }
            }
        }
        false
    }
}

pub(crate) fn rt() -> &'static Runtime {
    RT.get_or_init(|| {
        tokio::runtime::Builder::new_multi_thread()
            .worker_threads(2)
            .thread_name("vyron-core")
            .enable_all()
            .build()
            .expect("tokio")
    })
}

pub(crate) fn emit(v: serde_json::Value) {
    let cb = *CALLBACK.lock();
    if let Some(cb) = cb {
        if let Ok(s) = CString::new(v.to_string()) {
            cb(s.as_ptr());
        }
    }
}

unsafe fn text(p: *const c_char) -> String {
    if p.is_null() {
        return String::new();
    }
    unsafe { CStr::from_ptr(p) }.to_string_lossy().into_owned()
}

fn owned(s: String) -> *mut c_char {
    CString::new(s).map(|c| c.into_raw()).unwrap_or(std::ptr::null_mut())
}

/// Versão do motor (texto estático, não liberar).
#[unsafe(no_mangle)]
pub extern "C" fn vy_version() -> *const c_char {
    concat!(env!("CARGO_PKG_VERSION"), "\0").as_ptr() as *const c_char
}

/// Registra a função que recebe os eventos (JSON em UTF-8).
#[unsafe(no_mangle)]
pub extern "C" fn vy_set_callback(cb: Option<Callback>) {
    *CALLBACK.lock() = cb;
}

/// Libera um texto devolvido por vy_devices.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_free(p: *mut c_char) {
    if !p.is_null() {
        drop(unsafe { CString::from_raw(p) });
    }
}

/// Configurações de voz do seu microfone (JSON como o da página: {"aec","agc","ns","ai","gate","gateAuto","gateDb","inVol"}).
/// Eco/ganho/ruído do WebRTC valem na próxima entrada; IA, corte de fundo e volume na hora.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_audio(json_text: *const c_char) {
    let s = unsafe { text(json_text) };
    guarded("configurações de voz", (), || {
        let v: serde_json::Value = serde_json::from_str(&s).unwrap_or_default();
        let b = |k: &str| v[k].as_bool().unwrap_or(true);
        capture::configure(
            b("aec"),
            b("agc"),
            b("ns"),
            b("ai"),
            v["strong"].as_bool().unwrap_or(false),
            b("gate"),
            b("gateAuto"),
            v["gateDb"].as_i64().unwrap_or(-50) as i32,
            v["inVol"].as_f64().unwrap_or(100.0) as f32 / 100.0,
        );
    })
}

/// Anti-vazamento do som do PC ligado (1) ou desligado (0). Com ele ligado, o app manda o som do PC com vy_push_pc.
#[unsafe(no_mangle)]
pub extern "C" fn vy_set_pc_echo(on: i32) {
    guarded("anti-vazamento", (), || capture::set_pc_echo(on != 0))
}

/// Som do PC (tudo menos o VYRON): PCM 16 bits intercalado, `samples` = total de amostras (todos os canais).
/// Chamado na thread de captura do app.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_push_pc(data: *const i16, samples: usize, rate: i32, channels: i32) {
    if data.is_null() || samples == 0 || channels <= 0 {
        return;
    }
    let s = unsafe { std::slice::from_raw_parts(data, samples) };
    let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| capture::push_pc(s, rate, channels as usize)));
}

/// Etapa 2: começa a transmitir o som da tela pelo motor (publica quando o primeiro bloco chegar).
/// 0 = começou; -1 = o motor não está numa sala.
#[unsafe(no_mangle)]
pub extern "C" fn vy_screen_audio_start() -> i32 {
    guarded("som da tela", -1, || {
        let mut g = ENGINE.lock();
        let Some(e) = g.as_mut() else { return -1 };
        let h = screen::start(e.room.clone());
        e.tasks.push(h);
        0
    })
}

/// Para de transmitir o som da tela (despublica).
#[unsafe(no_mangle)]
pub extern "C" fn vy_screen_audio_stop() {
    guarded("som da tela", (), screen::stop)
}

/// Um bloco do som da tela: PCM 16 bits estéreo intercalado, `samples` = total de amostras (os dois canais).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_screen_audio_push(data: *const i16, samples: usize, rate: i32) {
    if data.is_null() || samples == 0 || rate <= 0 {
        return;
    }
    let s = unsafe { std::slice::from_raw_parts(data, samples) };
    let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| screen::push(s, rate as u32)));
}

/// Etapa 5: liga a câmera pelo motor (publica a faixa; os quadros chegam com vy_camera_push).
/// 0 = começou; -1 = o motor não está numa sala. O resultado chega como evento "camera".
#[unsafe(no_mangle)]
pub extern "C" fn vy_camera_start(width: i32, height: i32, fps: i32) -> i32 {
    guarded("câmera", -1, || {
        let mut g = ENGINE.lock();
        let Some(e) = g.as_mut() else { return -1 };
        if width < 16 || height < 16 || width > 4096 || height > 4096 {
            return -2;
        }
        camera::stop(Some(e.room.clone()));
        let h = camera::start(e.room.clone(), width as u32, height as u32, fps.clamp(1, 60) as u32);
        e.tasks.push(h);
        0
    })
}

/// Desliga a câmera (despublica).
#[unsafe(no_mangle)]
pub extern "C" fn vy_camera_stop() {
    guarded("câmera", (), || camera::stop(ENGINE.lock().as_ref().map(|e| e.room.clone())))
}

/// Um quadro NV12 da câmera. 1 = entregue; 0 = descartado (câmera desligada ou tamanho diferente do combinado).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_camera_push(y: *const u8, uv: *const u8, width: i32, height: i32, stride_y: i32, stride_uv: i32, ts_us: i64) -> i32 {
    if y.is_null() || uv.is_null() || width <= 0 || height <= 0 || stride_y < width || stride_uv < width {
        return 0;
    }
    let (h, sy, suv) = (height as usize, stride_y as usize, stride_uv as usize);
    let ys = unsafe { std::slice::from_raw_parts(y, sy * h) };
    let uvs = unsafe { std::slice::from_raw_parts(uv, suv * h.div_ceil(2)) };
    std::panic::catch_unwind(|| camera::push(ys, uvs, width as u32, height as u32, stride_y as u32, stride_uv as u32, ts_us))
        .unwrap_or(false) as i32
}

/// Números do tratamento do microfone (trechos tratados, pela IA, fechados pelo corte; liberar com vy_free).
#[unsafe(no_mangle)]
pub extern "C" fn vy_audio_stats() -> *mut c_char {
    owned(capture::stats().to_string())
}

/// Microfones e saídas de som: {"mics":[{"id","name"}],"speakers":[...]} (liberar com vy_free).
#[unsafe(no_mangle)]
pub extern "C" fn vy_devices() -> *mut c_char {
    let v = match PlatformAudio::new() {
        Ok(a) => json!({
            "mics": a.recording_devices().map(|d| json!({"id": d.id.as_str(), "name": d.name})).collect::<Vec<_>>(),
            "speakers": a.playout_devices().map(|d| json!({"id": d.id.as_str(), "name": d.name})).collect::<Vec<_>>(),
        }),
        Err(e) => json!({"error": e.to_string()}),
    };
    owned(v.to_string())
}

/// Entra na sala. Volta na hora (0 = começou; -1 = já está numa sala); o resultado chega como evento.
/// mic_muted: começa com o microfone mudo (1) ou aberto (0).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_connect(url: *const c_char, token: *const c_char, mic_muted: i32) -> i32 {
    if ENGINE.lock().is_some() {
        return -1;
    }
    let (url, token) = unsafe { (text(url), text(token)) };
    let my = GEN.fetch_add(1, std::sync::atomic::Ordering::SeqCst) + 1;
    rt().spawn(async move {
        let started = Instant::now();
        match connect(&url, &token, mic_muted != 0).await {
            Ok((mut engine, events, me)) => {
                let room = engine.room.clone();
                // a trava não pode atravessar o "await" abaixo: decide aqui dentro e fecha (se for o caso) depois
                let stale = {
                    let mut g = ENGINE.lock();
                    if GEN.load(std::sync::atomic::Ordering::SeqCst) != my || g.is_some() {
                        Some(engine)   // saiu (ou entrou de novo) enquanto conectava: esta entrada ficou velha
                    } else {
                        engine.tasks.push(tokio::spawn(pump(events)));
                        engine.tasks.push(tokio::spawn(talk(room.clone(), engine.mic.clone())));
                        *g = Some(engine);
                        None
                    }
                };
                if let Some(old) = stale {
                    let _ = tokio::time::timeout(Duration::from_secs(3), room.close()).await;
                    drop(old);
                    return;
                }
                emit(json!({"t": "connected", "ms": started.elapsed().as_millis() as u64, "me": me}));
                for p in room.remote_participants().values() {
                    emit(json!({"t": "join", "id": p.identity().as_str(), "name": p.name()}));
                }
            }
            Err(msg) => {
                if GEN.load(std::sync::atomic::Ordering::SeqCst) == my { emit(json!({"t": "error", "msg": msg})) }
            }
        }
    });
    0
}

async fn connect(url: &str, token: &str, mic_muted: bool) -> Result<(Engine, UnboundedReceiver<RoomEvent>, String), String> {
    let audio = PlatformAudio::new().map_err(|e| format!("áudio do PC: {e}"))?;
    // eco, ruído e ganho pelo WebRTC em software (o do hardware fica desligado); quais deles, o app escolhe (vy_set_audio)
    let _ = audio.configure_audio_processing(AudioProcessingOptions {
        echo_cancellation: true,
        noise_suppression: true,
        auto_gain_control: true,
        prefer_hardware_processing: false,
    });
    let mut opts = RoomOptions::default();
    opts.auto_subscribe = true;
    opts.adaptive_stream = false;
    let ice = ICE.lock().clone();
    if !ice.is_empty() {
        opts.rtc_config.ice_servers = ice;   // como a página: quem tem UDP bloqueado passa pelo TURN do VYRON
    }
    // só para teste: VYRON_ICE_RELAY=1 obriga a passar pelo TURN (prova que a retransmissão funciona; o app nunca define)
    if std::env::var("VYRON_ICE_RELAY").is_ok_and(|v| v == "1") {
        opts.rtc_config.ice_transport_type = livekit::webrtc::peer_connection_factory::IceTransportsType::Relay;
    }
    let (room, events) = Room::connect(url, token, opts).await.map_err(|e| format!("sala: {e}"))?;
    let mic = LocalAudioTrack::create_audio_track("microphone", audio.rtc_source());
    let publish = TrackPublishOptions { source: TrackSource::Microphone, dtx: true, red: true, ..Default::default() };
    capture::mic_hold(mic_muted);   // entrando mudo, publicar não liga o microfone
    if mic_muted {
        mic.mute();   // muda antes de publicar: nem um instante de microfone aberto
    }
    // como a página (permissions.canPublish === false): sem permissão de falar, entra só ouvindo (fonte 2 = microfone)
    let allowed = room.local_participant().permission().is_none_or(|p| {
        p.can_publish && (p.can_publish_sources.is_empty() || p.can_publish_sources.contains(&2))
    });
    let published = if !allowed {
        false
    } else {
        match room.local_participant().publish_track(LocalTrack::Audio(mic.clone()), publish).await {
            Ok(_) => true,
            // o servidor recusou mesmo com permissão aparente (mudou entre o token e agora): segue só ouvindo
            Err(e) if format!("{e}").contains("NOT_ALLOWED") => false,
            Err(e) => return Err(format!("microfone: {e}")),
        }
    };
    if !published {
        emit(json!({"t": "warn", "msg": "sala sem permissão de falar: entrando só para ouvir"}));
    }
    let me = room.local_participant().identity().as_str().to_string();
    // publicar liga a captura sozinho; entrando mudo, ela para já (nada de microfone ligado à toa)
    let mut e = Engine { room: Arc::new(room), audio, mic, tasks: Vec::new(), mic_muted, deaf: false, capturing: true, published, last_mic: None, off: Vec::new(), gains: HashMap::new(), def_gain: 1.0, meters: HashMap::new() };
    *LOUD.lock() = Some(HashMap::new());
    apply_mic(&mut e);
    Ok((e, events, me))
}

async fn pump(mut events: UnboundedReceiver<RoomEvent>) {
    while let Some(ev) = events.recv().await {
        match ev {
            RoomEvent::ParticipantConnected(p) => {
                emit(json!({"t": "join", "id": p.identity().as_str(), "name": p.name()}));
            }
            RoomEvent::ParticipantDisconnected(p) => {
                let id = p.identity().as_str().to_string();
                if let Some(e) = ENGINE.lock().as_mut() {
                    if let Some(m) = e.meters.remove(&id) {
                        m.abort();
                    }
                }
                if let Some(l) = LOUD.lock().as_mut() {
                    l.remove(&id);
                }
                emit(json!({"t": "leave", "id": id}));
            }
            RoomEvent::TrackSubscribed { track, publication, participant } => {
                // som desligado por mim, ensurdecido ou com volume próprio: vale também quando a faixa chega (de novo)
                let mut g = ENGINE.lock();
                if let Some(e) = g.as_mut() {
                    if publication.kind() == TrackKind::Audio {
                        let id = participant.identity().as_str().to_string();
                        apply_publication(e, &id, &publication);
                        if publication.source() == TrackSource::Microphone {
                            if let RemoteTrack::Audio(a) = track {
                                start_meter(e, &id, a.rtc_track());   // o anel de fala, medido na hora
                            }
                        }
                    } else {
                        publication.set_subscribed(false);   // vídeo (câmera/tela) é da página; o motor só cuida do som
                    }
                }
            }
            RoomEvent::Reconnecting => emit(json!({"t": "reconnecting"})),
            RoomEvent::Reconnected => emit(json!({"t": "reconnected"})),
            RoomEvent::ActiveSpeakersChanged { speakers } => {
                let ids: Vec<String> = speakers.iter().map(|p| p.identity().as_str().to_string()).collect();
                emit(json!({"t": "speakers", "ids": ids}));
            }
            RoomEvent::Disconnected { reason } => {
                emit(json!({"t": "disconnected", "reason": format!("{reason:?}"), "code": reason as i32}));
                break;
            }
            _ => {}
        }
    }
}

/// Quem está falando, 12× por segundo, igual à página: passou do limite nos últimos 300 ms. Só avisa quando muda.
/// O seu: pelas estatísticas de envio (MyLevel).
async fn talk(room: Arc<Room>, mic: LocalAudioTrack) {
    let mut tick = tokio::time::interval(Duration::from_millis(80));
    let mut last: Vec<String> = Vec::new();
    let mut mine = MyLevel { prev: None };
    let me = room.local_participant().identity().as_str().to_string();
    loop {
        tick.tick().await;
        if capture::PC_NAP.swap(false, std::sync::atomic::Ordering::Relaxed) {
            emit(json!({"t": "pcnap"}));   // o som do PC não vaza no microfone (fone?): o app pode parar a captura
        }
        if mine.loud(&mic).await {
            LOUD.lock().get_or_insert_with(HashMap::new).insert(me.clone(), Instant::now());
        }
        let now = Instant::now();
        let mut ids: Vec<String> = LOUD
            .lock()
            .as_ref()
            .map(|l| l.iter().filter(|(_, t)| now.duration_since(**t) < Duration::from_millis(300)).map(|(k, _)| k.clone()).collect())
            .unwrap_or_default();
        ids.sort();
        ids.dedup();
        if ids != last {
            emit(json!({"t": "talk", "ids": ids}));
            last = ids;
        }
    }
}

/// Mudo (ou ensurdecido): a faixa continua publicada e marcada como muda (os outros veem o ícone de mudo como hoje), mas a
/// captura do microfone PARA — sem ela o WebRTC não roda eco/ruído/ganho no som do microfone 100× por segundo à toa, e o
/// Windows apaga o ícone de "microfone em uso". Ao abrir: liga a captura ANTES de desmutar, para não cortar o começo da fala.
fn apply_mic(e: &mut Engine) {
    if e.mic_muted || e.deaf || !e.published {
        e.mic.mute();
        // a trava primeiro: o WebRTC religava a captura sozinho depois de parada (ao terminar de conectar/renegociar), e o
        // microfone ficava aberto, tratado e codificado com o app mudo (~8% de um núcleo e o ícone do microfone em uso)
        capture::mic_hold(true);
        if e.audio.stop_recording().is_ok() {
            e.capturing = false;
        }
    } else {
        capture::mic_hold(false);
        if !e.capturing {
            match e.audio.start_recording() {
                Ok(()) => e.capturing = true,
                Err(err) => emit(json!({"t": "warn", "msg": format!("microfone não ligou: {err}")})),
            }
        }
        e.mic.unmute();
    }
    let state = (e.mic_muted || e.deaf || !e.published, e.capturing);
    if e.last_mic != Some(state) {
        e.last_mic = Some(state);
        emit(json!({"t": "mic", "muted": state.0, "capturing": state.1}));
    }
}

fn apply_audio_of(e: &Engine, p: &RemoteParticipant) {
    let id = p.identity().as_str().to_string();
    for publ in p.track_publications().values() {
        if publ.kind() == TrackKind::Audio {
            apply_publication(e, &id, publ);
        }
    }
}

/// Liga/desliga e ajusta o volume de uma faixa de áudio recebida. O motor toca SÓ a voz (microfone) de cada um: o som de
/// uma tela compartilhada é da página, que toca só para quem assiste aquela tela e com o volume da tela (antes o motor
/// assinava tudo e o som das telas vazava alto para quem nem estava assistindo — v7.92 teste).
fn apply_publication(e: &Engine, id: &str, publ: &RemoteTrackPublication) {
    if publ.source() != TrackSource::Microphone {
        publ.set_subscribed(false);   // nem recebe (menos rede e nada tocando)
        return;
    }
    let gain = e.gains.get(id).copied().unwrap_or(e.def_gain);
    let on = !e.deaf && gain > 0.0 && !e.off.iter().any(|x| x == id);
    publ.set_enabled(on);
    if on {
        if let Some(RemoteTrack::Audio(a)) = publ.track() {
            a.rtc_track().set_volume(gain);
        }
    }
}

/// Toda chamada do app passa por aqui:
/// - roda DENTRO do ambiente do motor (tokio): mutar/desmutar avisa o servidor por uma tarefa assíncrona, e chamada da
///   thread da interface do app sem isso fazia o Rust parar ("must be called from the context of a Tokio runtime") — e
///   derrubava o VYRON inteiro (queda 0xc0000409 ao abrir o microfone, v7.92 teste);
/// - um erro interno (panic) nunca atravessa para o app: vira o evento {"t":"fault"} e a função devolve `fallback`.
fn guarded<R>(what: &str, fallback: R, f: impl FnOnce() -> R) -> R {
    let _ctx = rt().enter();
    match std::panic::catch_unwind(std::panic::AssertUnwindSafe(f)) {
        Ok(r) => r,
        Err(p) => {
            let msg = p.downcast_ref::<&str>().map(|s| s.to_string()).or_else(|| p.downcast_ref::<String>().cloned()).unwrap_or_default();
            emit(json!({"t": "fault", "msg": format!("erro interno em {what}: {msg}")}));
            fallback
        }
    }
}

/// Microfone mudo (1) ou aberto (0).
#[unsafe(no_mangle)]
pub extern "C" fn vy_set_mic_muted(muted: i32) {
    guarded("microfone", (), || {
        let mut g = ENGINE.lock();
        if let Some(e) = g.as_mut() {
            e.mic_muted = muted != 0;
            apply_mic(e);
        }
    })
}

/// Ensurdecer (1): não toca ninguém e fecha o microfone (como no app hoje).
#[unsafe(no_mangle)]
pub extern "C" fn vy_set_deaf(deaf: i32) {
    guarded("ensurdecer", (), || {
        let mut g = ENGINE.lock();
        if let Some(e) = g.as_mut() {
            e.deaf = deaf != 0;
            for p in e.room.remote_participants().values() {
                apply_audio_of(e, p);
            }
            apply_mic(e);   // ensurdecer também fecha o microfone (e para a captura)
        }
    })
}

/// Som de uma pessoa ligado (1) ou desligado (0).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_user_enabled(identity: *const c_char, enabled: i32) {
    let id = unsafe { text(identity) };
    guarded("som da pessoa", (), || {
        let mut g = ENGINE.lock();
        if let Some(e) = g.as_mut() {
            e.off.retain(|x| x != &id);
            if enabled == 0 {
                e.off.push(id.clone());
            }
            if let Some(p) = e.room.remote_participants().values().find(|p| p.identity().as_str() == id) {
                apply_audio_of(e, p);
            }
        }
    })
}

/// Volume de cada pessoa: {"def":1.0,"g":{"identidade":0.5,...}} (1 = normal, 0 = mudo, até 10). Substitui a lista inteira.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_volumes(json_text: *const c_char) {
    let s = unsafe { text(json_text) };
    guarded("volume das pessoas", (), || {
        let v: serde_json::Value = serde_json::from_str(&s).unwrap_or_default();
        let mut g = ENGINE.lock();
        if let Some(e) = g.as_mut() {
            e.def_gain = v["def"].as_f64().unwrap_or(1.0).clamp(0.0, 10.0);
            e.gains = v["g"]
                .as_object()
                .map(|m| m.iter().filter_map(|(k, x)| x.as_f64().map(|f| (k.clone(), f.clamp(0.0, 10.0)))).collect())
                .unwrap_or_default();
            for p in e.room.remote_participants().values() {
                apply_audio_of(e, p);
            }
        }
    })
}

/// Só para teste da reconexão: fecha a conexão como se tivesse caído (o app recebe "disconnected" sem ser "saiu").
#[unsafe(no_mangle)]
pub extern "C" fn vy_debug_drop() {
    guarded("simular queda", (), || {
        if let Some(e) = ENGINE.lock().as_ref() {
            let room = e.room.clone();
            rt().spawn(async move {
                let _ = room.close().await;
            });
        }
    })
}

/// Escolhe o microfone (id de vy_devices; vazio = padrão do Windows). 0 = ok.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_mic_device(id: *const c_char) -> i32 {
    let id = unsafe { text(id) };
    guarded("escolher microfone", -3, || {
        let g = ENGINE.lock();
        let Some(e) = g.as_ref() else { return -1 };
        let r = if id.is_empty() {
            e.audio.switch_recording_device_by_index(0)
        } else {
            e.audio.switch_recording_device(&livekit::RecordingDeviceId::from_unchecked_guid(&id))
        };
        if r.is_ok() { 0 } else { -2 }
    })
}

/// Escolhe a saída de som (id de vy_devices; vazio = padrão do Windows). 0 = ok.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn vy_set_speaker_device(id: *const c_char) -> i32 {
    let id = unsafe { text(id) };
    guarded("escolher saída de som", -3, || {
        let g = ENGINE.lock();
        let Some(e) = g.as_ref() else { return -1 };
        let r = if id.is_empty() {
            e.audio.switch_playout_device_by_index(0)
        } else {
            e.audio.switch_playout_device(&livekit::PlayoutDeviceId::from_unchecked_guid(&id))
        };
        if r.is_ok() { 0 } else { -2 }
    })
}

/// Sai da sala e solta o microfone e o som. Espera no máximo 3 s. Chame fora da thread do motor (o app usa Task.Run).
#[unsafe(no_mangle)]
pub extern "C" fn vy_disconnect() {
    // sem guarded(): block_on não pode rodar "dentro" do ambiente do motor; só protege contra erro interno
    GEN.fetch_add(1, std::sync::atomic::Ordering::SeqCst);   // uma entrada ainda em andamento fecha sozinha ao terminar
    let r = std::panic::catch_unwind(|| {
        screen::stop();   // som da tela: a tarefa termina (a sala fecha logo abaixo)
        camera::stop(None);   // câmera: some junto com a sala
        let Some(e) = ENGINE.lock().take() else { return };
        for t in &e.tasks {
            t.abort();
        }
        for m in e.meters.values() {
            m.abort();
        }
        *LOUD.lock() = None;
        let room = e.room.clone();
        let _ = rt().block_on(async { tokio::time::timeout(Duration::from_secs(3), room.close()).await });
        drop(e);
    });
    emit(json!({"t": "disconnected", "reason": if r.is_ok() { "saiu" } else { "saiu (com erro interno)" }}));
}
