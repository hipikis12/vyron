//! Tratamento do SEU microfone no motor nativo (v7.92), a mesma cadeia da página num lugar só:
//!   WebRTC (eco + ganho; o ruído do WebRTC só quando a IA está desligada) → IA de ruído (RNNoise) → corte de fundo → volume
//!
//! Roda dentro do processamento de áudio do WebRTC (remendo no webrtc-sys: um processador no fim da captura), na thread
//! de áudio, em trechos de 10 ms. Sem sobreposição:
//! • A supressão de ruído do WebRTC e a IA faziam o mesmo trabalho (mais processador e voz mais abafada) — com a IA
//!   ligada, a do WebRTC fica desligada (igual à página desde a v7.90).
//! • O corte de fundo usa a medida de voz que a própria IA já calcula: só abre com som acima do limite E com cara de voz
//!   (teclado e cliques que a IA deixa passar não abrem o microfone). Sem a IA, só o limite, como na página.

use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU32, AtomicU64, Ordering::Relaxed};

use nnnoiseless::DenoiseState;
use parking_lot::Mutex;

unsafe extern "C" {
    fn vyron_set_capture_hook(hook: Option<unsafe extern "C" fn(*mut f32, usize, i32)>);
    fn vyron_set_device_audio_options(aec: i32, agc: i32, ns: i32);
}

static AI: AtomicBool = AtomicBool::new(true);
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

/// Configurações de voz do app (as mesmas que a página recebe). Eco/ganho/ruído do WebRTC valem a partir da próxima
/// entrada; IA, corte e volume valem na hora.
#[allow(clippy::too_many_arguments)]
pub fn configure(aec: bool, agc: bool, ns: bool, ai: bool, gate: bool, gate_auto: bool, gate_db: i32, in_vol: f32) {
    AI.store(ai, Relaxed);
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
        "closed": CLOSED.load(Relaxed),
        "rate": RATE.load(Relaxed),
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
    let mut p = PROC.lock();

    // 1) IA de ruído (RNNoise trabalha em 10 ms a 48 kHz — o normal do WebRTC no PC)
    let mut vad = -1.0f32;
    if AI.load(Relaxed) && rate == 48000 && s.len() == DenoiseState::FRAME_SIZE {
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
    for x in s.iter_mut() {
        g += (target - g) * k;
        *x = (*x * g * vol).clamp(-32768.0, 32767.0);
    }
    p.g = g;
}
