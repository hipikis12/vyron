//! Etapa 5 — câmera pelo motor nativo (v7.92).
//!
//! Com a voz nativa a página entra só para assistir e não pode publicar; antes, ligar a câmera fazia o app reabrir a sala
//! com a voz pela página. Agora o app capta a câmera (Media Foundation, NV12) e manda os quadros com vy_camera_push; o
//! motor publica a faixa "câmera" com a MESMA identidade da voz (VP8 com simulcast, como a página). A página, que assiste
//! escondida, recebe essa faixa como de outra pessoa e mostra no seu bloco — é a prévia de como os outros veem.

use std::sync::Arc;

use livekit::options::{TrackPublishOptions, VideoCodec, VideoEncoding};
use livekit::prelude::*;
use livekit::webrtc::video_frame::{NV12Buffer, VideoFrame, VideoRotation};
use livekit::webrtc::video_source::native::NativeVideoSource;
use livekit::webrtc::video_source::{RtcVideoSource, VideoResolution};
use parking_lot::Mutex;
use serde_json::json;
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};

struct Cam {
    src: NativeVideoSource,
    w: u32,
    h: u32,
}
static CAM: Mutex<Option<Cam>> = Mutex::new(None);
static TRACK: Mutex<Option<LocalVideoTrack>> = Mutex::new(None);
static FRAMES: AtomicU64 = AtomicU64::new(0);
static GEN: AtomicU64 = AtomicU64::new(0);

/// Publica a câmera nesta sala (o resultado chega como evento "camera"). Os quadros podem começar a chegar já.
pub fn start(room: Arc<Room>, w: u32, h: u32, fps: u32) -> tokio::task::JoinHandle<()> {
    let my = GEN.fetch_add(1, Relaxed) + 1;
    let src = NativeVideoSource::new(VideoResolution { width: w, height: h }, false);
    *CAM.lock() = Some(Cam { src: src.clone(), w, h });
    FRAMES.store(0, Relaxed);
    tokio::spawn(async move {
        let track = LocalVideoTrack::create_video_track("camera", RtcVideoSource::Native(src));
        // ~1,7 Mbit/s em 720p30 (o mesmo teto da câmera na página); camadas menores do simulcast para quem vê pequeno
        let rate = ((w as u64 * h as u64 * fps.max(1) as u64) as f64 * 0.06) as u64;
        let opts = TrackPublishOptions {
            source: TrackSource::Camera,
            video_codec: VideoCodec::VP8,
            simulcast: true,
            video_encoding: Some(VideoEncoding { max_bitrate: rate.clamp(300_000, 2_500_000), max_framerate: fps.max(1) as f64 }),
            ..Default::default()
        };
        match room.local_participant().publish_track(LocalTrack::Video(track.clone()), opts).await {
            Ok(_) if GEN.load(Relaxed) == my => {
                *TRACK.lock() = Some(track);
                crate::emit(json!({"t": "camera", "on": true, "w": w, "h": h, "fps": fps}));
            }
            Ok(_) => {
                // parou enquanto publicava
                let _ = room.local_participant().unpublish_track(&track.sid()).await;
            }
            Err(e) => {
                *CAM.lock() = None;
                crate::emit(json!({"t": "camera", "on": false, "error": format!("{e}")}));
            }
        }
    })
}

/// Para a câmera (despublica). Seguro chamar sem câmera ligada.
pub fn stop(room: Option<Arc<Room>>) {
    GEN.fetch_add(1, Relaxed);
    let had = CAM.lock().take().is_some();
    let track = TRACK.lock().take();
    if let (Some(room), Some(t)) = (room, track) {
        crate::rt().spawn(async move {
            let _ = room.local_participant().unpublish_track(&t.sid()).await;
        });
    }
    if had {
        crate::emit(json!({"t": "camera", "on": false, "frames": FRAMES.load(Relaxed)}));
    }
}

/// Um quadro NV12 (plano Y + plano UV intercalado) do tamanho combinado no start. false = câmera desligada ou tamanho errado.
pub fn push(y: &[u8], uv: &[u8], w: u32, h: u32, stride_y: u32, stride_uv: u32, ts_us: i64) -> bool {
    let g = CAM.lock();
    let Some(c) = g.as_ref() else { return false };
    if w != c.w || h != c.h || w == 0 || h == 0 {
        return false;
    }
    let (sy, suv) = (stride_y as usize, stride_uv as usize);
    let (wu, hu) = (w as usize, h as usize);
    if y.len() < sy * (hu - 1) + wu || uv.len() < suv * (hu.div_ceil(2) - 1) + wu.div_ceil(2) * 2 {
        return false;
    }
    let mut buf = NV12Buffer::new(w, h);
    let (by, bs) = buf.strides();
    {
        let (dy, duv) = buf.data_mut();
        for r in 0..hu {
            dy[r * by as usize..r * by as usize + wu].copy_from_slice(&y[r * sy..r * sy + wu]);
        }
        let cw = wu.div_ceil(2) * 2;
        for r in 0..hu.div_ceil(2) {
            duv[r * bs as usize..r * bs as usize + cw].copy_from_slice(&uv[r * suv..r * suv + cw]);
        }
    }
    let frame = VideoFrame { rotation: VideoRotation::VideoRotation0, timestamp_us: ts_us, frame_metadata: None, buffer: buf };
    c.src.capture_frame(&frame);
    FRAMES.fetch_add(1, Relaxed);
    true
}

