// Teste à parte (não vai no app): quanto custa cada etapa do tratamento do microfone, por trecho de 10 ms a 48 kHz.
// Uso: micbench [segundos]. 0,1 ms por trecho = 1% de um núcleo (são 100 trechos por segundo).
use std::time::Instant;

use livekit::webrtc::native::apm::AudioProcessingModule;

fn main() {
    let secs: usize = std::env::args().nth(1).and_then(|s| s.parse().ok()).unwrap_or(30);
    let frames = secs * 100;
    let mut seed = 7u64;
    let mut rnd = move || { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; (seed as f64 / u64::MAX as f64) as f32 * 2.0 - 1.0 };
    // "voz" (tons que mudam, em rajadas) + chiado de fundo; e o som do PC (música)
    let mic: Vec<f32> = (0..frames * 480).map(|i| {
        let t = i as f32 / 48000.0;
        let on = ((t * 1.7).sin() > 0.0) as i32 as f32;
        on * 6000.0 * ((t * 180.0 * std::f32::consts::TAU).sin() + 0.5 * (t * 410.0 * std::f32::consts::TAU).sin()) + 300.0 * rnd()
    }).collect();
    let pc: Vec<i16> = (0..frames * 480).map(|i| {
        let t = i as f32 / 48000.0;
        ([220.0f32, 277.2, 329.6].iter().map(|f| (t * f * std::f32::consts::TAU).sin()).sum::<f32>() * 4000.0) as i16
    }).collect();
    let per = |d: std::time::Duration| d.as_secs_f64() * 1000.0 / frames as f64;
    let show = |nome: &str, ms: f64| println!("{nome:<48} {ms:.3} ms/trecho = {:.1}% de um núcleo", ms * 100.0);

    // 1) RNNoise (a IA de ruído padrão)
    let mut dn = nnnoiseless::DenoiseState::new();
    let mut out = [0f32; 480];
    let t = Instant::now();
    for f in mic.chunks_exact(480) { dn.process_frame(&mut out, f); }
    show("RNNoise", per(t.elapsed()));

    // 2) corte de fundo + volume (a conta do capture.rs)
    let t = Instant::now();
    let mut g = 1.0f32;
    let mut acc = 0f64;
    for f in mic.chunks_exact(480) {
        let e: f32 = f.iter().map(|x| (x / 32768.0) * (x / 32768.0)).sum::<f32>() / 480.0;
        let db = 10.0 * (e + 1e-12).log10();
        let target = if db > -50.0 { 1.0 } else { 0.0 };
        for &x in f { g += (target - g) * 0.01; acc += (x * g) as f64 * (x * g) as f64; }
    }
    show("corte de fundo + volume", per(t.elapsed()));
    std::hint::black_box(acc);

    // 3) WebRTC do microfone: eco + ganho (o que o dispositivo roda com IA ligada: ruído do WebRTC desligado)
    for (nome, aec, agc, ns) in [
        ("WebRTC eco + ganho (padrão com IA)", true, true, false),
        ("WebRTC eco + ganho + ruído (IA desligada)", true, true, true),
        ("WebRTC só ganho", false, true, false),
    ] {
        let mut apm = AudioProcessingModule::new(aec, agc, true, ns);
        let mut buf = vec![0i16; 480];
        let mut rev = vec![0i16; 480];
        let t = Instant::now();
        for (i, f) in mic.chunks_exact(480).enumerate() {
            rev.copy_from_slice(&pc[i * 480..i * 480 + 480]);
            let _ = apm.process_reverse_stream(&mut rev, 48000, 1);
            for (b, &x) in buf.iter_mut().zip(f) { *b = x as i16; }
            let _ = apm.process_stream(&mut buf, 48000, 1);
        }
        show(nome, per(t.elapsed()));
    }

    // 3b) eco + ganho com a sala em silêncio (ninguém falando: nada tocando no alto-falante)
    {
        let mut apm = AudioProcessingModule::new(true, true, true, false);
        let mut buf = vec![0i16; 480];
        let mut rev = vec![0i16; 480];
        let t = Instant::now();
        for f in mic.chunks_exact(480) {
            rev.iter_mut().for_each(|x| *x = 0);
            let _ = apm.process_reverse_stream(&mut rev, 48000, 1);
            for (b, &x) in buf.iter_mut().zip(f) { *b = x as i16; }
            let _ = apm.process_stream(&mut buf, 48000, 1);
        }
        show("WebRTC eco + ganho, sala em silêncio", per(t.elapsed()));
    }

    // 4) anti-vazamento do som do PC: referência (sempre que o PC toca) e o cancelador (só com som do PC há pouco)
    let mut apm = AudioProcessingModule::new(true, false, false, false);
    let t = Instant::now();
    for i in 0..frames {
        let mut chunk: Vec<i16> = pc[i * 480..i * 480 + 480].to_vec();
        let _ = apm.process_reverse_stream(&mut chunk, 48000, 1);
    }
    let rev_ms = per(t.elapsed());
    show("anti-vazamento: referência do som do PC", rev_ms);
    let mut buf = [0i16; 480];
    let mut rev = vec![0i16; 480];
    let t = Instant::now();
    for (i, f) in mic.chunks_exact(480).enumerate() {
        rev.copy_from_slice(&pc[i * 480..i * 480 + 480]);
        let _ = apm.process_reverse_stream(&mut rev, 48000, 1);
        for (b, &x) in buf.iter_mut().zip(f) { *b = x as i16; }
        let _ = apm.process_stream(&mut buf, 48000, 1);
    }
    show("anti-vazamento: referência + cancelador", per(t.elapsed()));
}
