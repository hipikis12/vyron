//! Etapa 2 — som da tela transmitida pelo motor nativo (v7.92).
//!
//! Na voz nativa a página entra só para assistir (passe escondido) e não pode publicar: o som do PC de quem transmite a
//! tela sai pelo motor, com a MESMA identidade da voz — quem assiste aquela tela recebe o som como antes (fonte "som da
//! tela", estéreo, até 96 kbit/s, sem DTX/RED, igual à página).
//!
//! O app captura o som (só os programas da janela/monitor transmitido, como sempre) e manda com vy_screen_audio_push;
//! uma tarefa recebe os blocos, cria a fonte na taxa de amostragem que chegar (48 kHz, ou 44,1 kHz em alguns PCs),
//! publica na primeira vez e entrega o som ao WebRTC. Parar (ou sair da sala) despublica.

use std::sync::Arc;

use livekit::options::{AudioEncoding, TrackPublishOptions};
use livekit::prelude::*;
use livekit::webrtc::audio_frame::AudioFrame;
use livekit::webrtc::audio_source::native::NativeAudioSource;
use livekit::webrtc::audio_source::{AudioSourceOptions, RtcAudioSource};
use parking_lot::Mutex;
use serde_json::json;
use tokio::sync::mpsc::{UnboundedSender, unbounded_channel};

static TX: Mutex<Option<UnboundedSender<(Vec<i16>, u32)>>> = Mutex::new(None);
/// Pico do som recebido do app desde o início (para o log: 0 = só chegou silêncio).
static PEAK: std::sync::atomic::AtomicI32 = std::sync::atomic::AtomicI32::new(0);

/// Começa (ou continua) a transmitir o som da tela nesta sala. O som só sai quando os blocos chegarem.
pub fn start(room: Arc<Room>) -> tokio::task::JoinHandle<()> {
    let (tx, rx) = unbounded_channel();
    *TX.lock() = Some(tx);
    PEAK.store(0, std::sync::atomic::Ordering::Relaxed);
    tokio::spawn(run(room, rx))
}

/// Para: a tarefa termina e despublica.
pub fn stop() {
    *TX.lock() = None;
}

/// Um bloco de som (PCM 16 bits estéreo intercalado). Sem transmissão ativa, é descartado.
pub fn push(pcm: &[i16], rate: u32) {
    if pcm.len() < 2 || !(8000..=192_000).contains(&rate) {
        return;
    }
    let pk = pcm.iter().map(|&v| (v as i32).abs()).max().unwrap_or(0);
    PEAK.fetch_max(pk, std::sync::atomic::Ordering::Relaxed);
    if let Some(tx) = TX.lock().as_ref() {
        let _ = tx.send((pcm[..pcm.len() & !1].to_vec(), rate));
    }
}

async fn run(room: Arc<Room>, mut rx: tokio::sync::mpsc::UnboundedReceiver<(Vec<i16>, u32)>) {
    let mut cur: Option<(NativeAudioSource, LocalAudioTrack, u32)> = None;
    let mut sent: u64 = 0;
    while let Some((pcm, rate)) = rx.recv().await {
        if cur.as_ref().map(|c| c.2) != Some(rate) {
            if let Some((_, old, _)) = cur.take() {
                let _ = room.local_participant().unpublish_track(&old.sid()).await;
            }
            let src = NativeAudioSource::new(
                AudioSourceOptions { echo_cancellation: false, noise_suppression: false, auto_gain_control: false },
                rate,
                2,
                200, // até 200 ms guardados: os blocos do app chegam a cada ~40 ms, de tamanhos variados
            );
            let track = LocalAudioTrack::create_audio_track("screen-audio", RtcAudioSource::Native(src.clone()));
            let opts = TrackPublishOptions {
                source: TrackSource::ScreenshareAudio,
                dtx: false,
                red: false,
                audio_encoding: Some(AudioEncoding { max_bitrate: 96_000 }),
                ..Default::default()
            };
            match room.local_participant().publish_track(LocalTrack::Audio(track.clone()), opts).await {
                Ok(_) => {
                    crate::emit(json!({"t": "screenaudio", "on": true, "rate": rate}));
                    cur = Some((src, track, rate));
                }
                Err(e) => {
                    crate::emit(json!({"t": "screenaudio", "on": false, "error": format!("{e}")}));
                    return;
                }
            }
        }
        if let Some((src, _, r)) = cur.as_ref() {
            let n = pcm.len() / 2;
            let frame = AudioFrame { data: pcm.into(), sample_rate: *r, num_channels: 2, samples_per_channel: n as u32 };
            if src.capture_frame(&frame).await.is_ok() {
                sent += n as u64;
            }
        }
    }
    // Nível do que o WebRTC recebeu da fonte (média em dB; para o log, sem depender de quem assiste).
    let mut src_db: Option<f64> = None;
    if let Some((_, t, _)) = cur {
        if let Ok(stats) = t.get_stats().await {
            for st in stats {
                if let livekit::webrtc::stats::RtcStats::MediaSource(m) = st {
                    if m.source.kind == "audio" && m.audio.total_samples_duration > 0.0 {
                        let ms = m.audio.total_audio_energy / m.audio.total_samples_duration;
                        src_db = Some(((10.0 * ms.max(1e-12).log10()) * 10.0).round() / 10.0);
                    }
                }
            }
        }
        let _ = room.local_participant().unpublish_track(&t.sid()).await;
    }
    crate::emit(json!({"t": "screenaudio", "on": false, "secs": sent / 48_000,
        "peak": PEAK.load(std::sync::atomic::Ordering::Relaxed), "srcDb": src_db}));
}
