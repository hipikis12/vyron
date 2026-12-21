//! Tratamento do SEU microfone no motor nativo (v7.92), a mesma cadeia da página num lugar só:
//!   WebRTC (eco + ganho; o ruído do WebRTC só quando a IA está desligada) → anti-vazamento do som do PC → IA de ruído
//!   (RNNoise) → corte de fundo → volume
//!
//! Anti-vazamento: o eco do WebRTC só conhece o som da sala (o que o motor toca). O som do PC (jogo, música, vídeo —
//! tudo menos o VYRON) chega do app (vy_push_pc) e serve de referência para um segundo cancelador de eco do WebRTC
//! (AEC3, que acha sozinho o atraso entre o alto-falante e o microfone). Só trabalha com som do PC tocando; se em ~60 s
//! de som tocando nada vazou no microfone (fone de ouvido), pede para o app parar a captura por 10 min (igual à página).
//!
//! Roda dentro do processamento de áudio do WebRTC (remendo no webrtc-sys: um processador no fim da captura), na thread
//! de áudio, em trechos de 10 ms. Sem sobreposição:
//! • A supressão de ruído do WebRTC e a IA faziam o mesmo trabalho (mais processador e voz mais abafada) — com a IA
//!   ligada, a do WebRTC fica desligada (igual à página desde a v7.90).
//! • O corte de fundo usa a medida de voz que a própria IA já calcula: só abre com som acima do limite E com cara de voz
//!   (teclado e cliques que a IA deixa passar não abrem o microfone). Sem a IA, só o limite, como na página.

use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU32, AtomicU64, Ordering::Relaxed};
use std::time::{Duration, Instant};

use livekit::webrtc::native::apm::AudioProcessingModule;
use nnnoiseless::DenoiseState;
use parking_lot::Mutex;

unsafe extern "C" {
    fn vyron_set_capture_hook(hook: Option<unsafe extern "C" fn(*mut f32, usize, i32)>);
    fn vyron_set_device_audio_options(aec: i32, agc: i32, ns: i32);
    fn vyron_set_mic_hold(hold: i32);
}

/// Mudo: trava a captura no módulo de áudio (o WebRTC não consegue religar o microfone sozinho ao publicar/renegociar).
pub fn mic_hold(on: bool) {
    unsafe { vyron_set_mic_hold(on as i32) }
}

static AI: AtomicBool = AtomicBool::new(true);
/// v7.92: IA forte (DeepFilterNet 3) no lugar do RNNoise. Carrega numa thread à parte (~centenas de ms); até ficar pronta,
/// vale o RNNoise. Se um quadro demorar ou der erro, aquele quadro segue com o RNNoise.
static STRONG: AtomicBool = AtomicBool::new(false);
/// O DfTract usa Rc por dentro (não é Send), mas todos os Rc são dele: é criado na thread de carga e passado INTEIRO
/// para cá, e depois só a captura usa (atrás do Mutex). Nenhum Rc sai do objeto, então mudar de thread é seguro.
struct SendDf(df::tract::DfTract);
unsafe impl Send for SendDf {}
static DF_STATE: Mutex<Option<SendDf>> = Mutex::new(None);
static DF_LOADING: AtomicBool = AtomicBool::new(false);
static DF_FRAMES: AtomicU64 = AtomicU64::new(0);
static DF_ERR: Mutex<Option<String>> = Mutex::new(None);

fn df_load() {
    if DF_STATE.lock().is_some() || DF_LOADING.swap(true, Relaxed) {
        return;
    }
    std::thread::Builder::new()
        .name("vyron-df-load".into())
        .spawn(|| {
            let r = std::panic::catch_unwind(|| {
                let rp = df::tract::RuntimeParams::default_with_ch(1).with_atten_lim(100.0);
                df::tract::DfTract::new(df::tract::DfParams::default(), &rp)
            });
            match r {
                Ok(Ok(m)) => *DF_STATE.lock() = Some(SendDf(m)),
                Ok(Err(e)) => *DF_ERR.lock() = Some(e.to_string()),
                Err(_) => *DF_ERR.lock() = Some("falha ao carregar".into()),
            }
            DF_LOADING.store(false, Relaxed);
        })
        .ok();
}

/// IA forte num quadro de 10 ms (escala de 16 bits). false = não rodou (ainda carregando, ocupada ou erro).
fn df_frame(s: &mut [f32]) -> bool {
    let Some(mut g) = DF_STATE.try_lock() else { return false };
    let Some(SendDf(m)) = g.as_mut() else { return false };
    if s.len() != m.hop_size {
        return false;
    }
    let inp = ndarray::Array2::from_shape_fn((1, s.len()), |(_, i)| s[i] / 32768.0);
    let mut out = ndarray::Array2::<f32>::zeros((1, s.len()));
    if m.process(inp.view(), out.view_mut()).is_err() {
        return false;
    }
    for (d, v) in s.iter_mut().zip(out.iter()) {
        *d = v * 32768.0;
    }
    DF_FRAMES.fetch_add(1, Relaxed);
    true
}
static GATE: AtomicBool = AtomicBool::new(true);
static GATE_AUTO: AtomicBool = AtomicBool::new(true);
static GATE_DB: AtomicI32 = AtomicI32::new(-50);
static IN_GAIN: AtomicU32 = AtomicU32::new(0x3f80_0000); // 1.0f32

// números para o registro/suporte (e para conferir que o tratamento está rodando)
static FRAMES: AtomicU64 = AtomicU64::new(0);
static AI_FRAMES: AtomicU64 = AtomicU64::new(0);
static CLOSED: AtomicU64 = AtomicU64::new(0);
static RATE: AtomicI32 = AtomicI32::new(0);

struct Proc {
    dn: Option<Box<DenoiseState<'static>>>,
    floor: f32,
    open: bool,
    hold: u32,
    g: f32,
}

static PROC: Mutex<Proc> = Mutex::new(Proc { dn: None, floor: -60.0, open: true, hold: 0, g: 1.0 });

// ── anti-vazamento do som do PC ──
static PC_ON: AtomicBool = AtomicBool::new(false);
static PC_FRAMES: AtomicU64 = AtomicU64::new(0);
/// quanto saiu do microfone na última janela com som do PC tocando (dB × 10)
static PC_ERLE: AtomicI32 = AtomicI32::new(0);
/// ~60 s de som do PC tocando sem nada vazar: o app pode parar a captura por um tempo
pub static PC_NAP: AtomicBool = AtomicBool::new(false);
/// v7.92: última vez (crate::now_ms) que o seu som saiu acima do limite de fala — o seu anel, sem pedir estatísticas
pub static MY_LOUD: AtomicU64 = AtomicU64::new(0);

struct PcAec {
    apm: AudioProcessingModule,
    rate: i32,
    pend: Vec<i16>,
    last_ref: Option<Instant>,
    // janela de ~1,5 s para medir o vazamento
    win: u32,
    e_in: f64,
    e_out: f64,
    idle: u32,
}
// o módulo do WebRTC aceita a referência e o microfone de threads diferentes; aqui ainda fica atrás de um Mutex
unsafe impl Send for PcAec {}

static PC: Mutex<Option<PcAec>> = Mutex::new(None);

/// Liga/desliga o anti-vazamento (Configurações › Voz e o microfone aberto). Desligado, o cancelador é descartado.
pub fn set_pc_echo(on: bool) {
    PC_ON.store(on, Relaxed);
    if !on {
        *PC.lock() = None;
    }
}

/// Som do PC (PCM 16 bits intercalado) como referência do anti-vazamento.
pub fn push_pc(data: &[i16], rate: i32, channels: usize) {
    if !PC_ON.load(Relaxed) || channels == 0 || !(8000..=192_000).contains(&rate) {
        return;
    }
    let mut g = PC.lock();
    let pc = g.get_or_insert_with(|| PcAec {
        apm: AudioProcessingModule::new(true, false, false, false),
        rate,
        pend: Vec::with_capacity(4800),
        last_ref: None,
        win: 0,
        e_in: 0.0,
        e_out: 0.0,
        idle: 0,
    });
    if pc.rate != rate {
        pc.rate = rate;
        pc.pend.clear();
    }
    let mut loud = false;
    for fr in data.chunks_exact(channels) {
        let m = fr.iter().map(|&x| x as i32).sum::<i32>() / channels as i32;
        loud |= m.unsigned_abs() > 30;
        pc.pend.push(m as i16);
    }
    if loud {
        pc.last_ref = Some(Instant::now());
    }
    let n = (rate / 100) as usize;
    let mut off = 0;
    while pc.pend.len() - off >= n {
        let mut chunk: Vec<i16> = pc.pend[off..off + n].to_vec();
        let _ = pc.apm.process_reverse_stream(&mut chunk, rate, 1);
        off += n;
    }
    pc.pend.drain(..off);
}

/// Tira do microfone o som do PC que vazou. Só com som do PC tocando há pouco (sem nada tocando, nada a tirar).
fn pc_echo(s: &mut [f32], rate: i32) {
    if !PC_ON.load(Relaxed) {
        return;
    }
    let mut g = PC.lock();
    let Some(pc) = g.as_mut() else { return };
    if !pc.last_ref.is_some_and(|t| t.elapsed() < Duration::from_secs(2)) {
        return;
    }
    let n = s.len();
    if n == 0 || n > 960 || n != (rate / 100) as usize {
        return;
    }
    let mut buf = [0i16; 960];
    let mut e_in = 0.0f64;
    for (b, &x) in buf.iter_mut().zip(s.iter()) {
        *b = x.clamp(-32768.0, 32767.0) as i16;
        e_in += (x as f64) * (x as f64);
    }
    if pc.apm.process_stream(&mut buf[..n], rate, 1).is_err() {
        return;
    }
    let mut e_out = 0.0f64;
    for (x, &b) in s.iter_mut().zip(buf.iter()) {
        *x = b as f32;
        e_out += (b as f64) * (b as f64);
    }
    PC_FRAMES.fetch_add(1, Relaxed);
    // vazamento: quanto o cancelador tirou, em janelas de ~1,5 s com som do PC tocando
    pc.e_in += e_in;
    pc.e_out += e_out;
    pc.win += 1;
    if pc.win >= 150 {
        let erle = 10.0 * ((pc.e_in + 1.0) / (pc.e_out + 1.0)).log10();
        PC_ERLE.store((erle * 10.0).round() as i32, Relaxed);
        if pc.e_in > 150.0 * 480.0 * 100.0 && erle < 3.0 {
            pc.idle += 1;   // tinha som no microfone e nada saiu: não está vazando
        } else if erle >= 3.0 {
            pc.idle = 0;
        }
        if pc.idle >= 40 {
            pc.idle = 0;
            PC_NAP.store(true, Relaxed);
        }
        pc.win = 0;
        pc.e_in = 0.0;
        pc.e_out = 0.0;
    }
}

/// Configurações de voz do app (as mesmas que a página recebe). Eco/ganho/ruído do WebRTC valem a partir da próxima
/// entrada; IA, corte e volume valem na hora.
#[allow(clippy::too_many_arguments)]
pub fn configure(aec: bool, agc: bool, ns: bool, ai: bool, strong: bool, gate: bool, gate_auto: bool, gate_db: i32, in_vol: f32) {
    AI.store(ai, Relaxed);
    STRONG.store(ai && strong, Relaxed);
    if ai && strong {
        df_load();
    }
    GATE.store(gate, Relaxed);
    GATE_AUTO.store(gate_auto, Relaxed);
    GATE_DB.store(gate_db.clamp(-100, 0), Relaxed);
    IN_GAIN.store(in_vol.clamp(0.0, 4.0).to_bits(), Relaxed);
    unsafe {
        vyron_set_device_audio_options(aec as i32, agc as i32, (ns && !ai) as i32);
        vyron_set_capture_hook(Some(hook));
    }
}

pub fn stats() -> serde_json::Value {
    let f = FRAMES.load(Relaxed);
    serde_json::json!({
        "frames": f,
        "ai": AI_FRAMES.load(Relaxed),
        "df": DF_FRAMES.load(Relaxed),
        "dfReady": DF_STATE.lock().is_some(),
        "dfErr": DF_ERR.lock().clone(),
        "closed": CLOSED.load(Relaxed),
        "rate": RATE.load(Relaxed),
        "pc": PC_FRAMES.load(Relaxed),
        "pcDb": PC_ERLE.load(Relaxed) as f64 / 10.0,
    })
}

unsafe extern "C" fn hook(data: *mut f32, n: usize, rate: i32) {
    if data.is_null() || n == 0 {
        return;
    }
    let s = unsafe { std::slice::from_raw_parts_mut(data, n) };
    // nunca deixa um erro voltar para o C++ (a voz segue sem tratamento neste trecho)
    let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| process(s, rate)));
}

fn process(s: &mut [f32], rate: i32) {
    FRAMES.fetch_add(1, Relaxed);
    RATE.store(rate, Relaxed);
    // 0) som do PC que vazou sai antes de tudo (a IA e o corte recebem o microfone já limpo, como na página)
    pc_echo(s, rate);
    let mut p = PROC.lock();

    // 1) IA de ruído (RNNoise trabalha em 10 ms a 48 kHz — o normal do WebRTC no PC)
    let mut vad = -1.0f32;
    let strong_done = STRONG.load(Relaxed) && rate == 48000 && df_frame(s);   // forte: o corte de fundo decide sem o VAD
    if !strong_done && AI.load(Relaxed) && rate == 48000 && s.len() == DenoiseState::FRAME_SIZE {
        let dn = p.dn.get_or_insert_with(DenoiseState::new);
        let mut out = [0f32; DenoiseState::FRAME_SIZE];
        vad = dn.process_frame(&mut out, s);
        s.copy_from_slice(&out);
        AI_FRAMES.fetch_add(1, Relaxed);
    }

    // 2) corte de fundo (mesmos números da página: limite = ruído do ambiente + 10 dB entre -65 e -40, segura 450 ms,
    //    abre em ~2 ms e fecha suave em ~60 ms)
    let frames = s.len() as f32;
    let sr = rate.max(8000) as f32;
    if GATE.load(Relaxed) {
        let e: f32 = s.iter().map(|x| (x / 32768.0) * (x / 32768.0)).sum::<f32>() / frames;
        let db = 10.0 * (e + 1e-12).log10();
        let step = frames / 128.0; // a página mede a cada 128 amostras
        if db < p.floor {
            p.floor += (db - p.floor) * (1.0 - (1.0f32 - 0.02).powf(step));
        } else if !p.open {
            p.floor = (p.floor + 0.0027 * step).min(-30.0);
        }
        let limit = if GATE_AUTO.load(Relaxed) { (p.floor + 10.0).clamp(-65.0, -40.0) } else { GATE_DB.load(Relaxed) as f32 };
        let voice = vad < 0.0 || vad >= 0.3;
        if db > limit && voice {
            p.open = true;
            p.hold = (0.45 * sr / frames).round() as u32;
        } else if p.hold > 0 {
            p.hold -= 1;
        } else {
            p.open = false;
        }
    } else {
        p.open = true;
    }
    if !p.open {
        CLOSED.fetch_add(1, Relaxed);
    }

    // 3) volume do microfone (Configurações › Voz) junto com a rampa do corte
    let target = if p.open { 1.0 } else { 0.0 };
    let k = if target > p.g { 1.0 - (-1.0 / (0.002 * sr)).exp() } else { 1.0 - (-1.0 / (0.06 * sr)).exp() };
    let vol = f32::from_bits(IN_GAIN.load(Relaxed));
    let mut g = p.g;
    let mut e_out = 0.0f64;   // v7.92: o nível do que sai, na mesma passada (o seu anel de fala)
    for x in s.iter_mut() {
        g += (target - g) * k;
        *x = (*x * g * vol).clamp(-32768.0, 32767.0);
        e_out += (*x as f64) * (*x as f64);
    }
    p.g = g;
    if e_out > crate::TALK_MS2 * s.len() as f64 {
        MY_LOUD.store(crate::now_ms(), Relaxed);
    }
}
