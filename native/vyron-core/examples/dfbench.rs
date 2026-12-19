// Teste à parte (não vai no app): compara RNNoise e DeepFilterNet numa fala com ruído. Uso: dfbench <fala.wav> <pasta saída>
use std::time::Instant;
fn read_wav(p: &str) -> Vec<f32> {
    let b = std::fs::read(p).unwrap();
    let mut i = 12; let mut data = vec![];
    while i + 8 <= b.len() { let id = &b[i..i+4]; let n = u32::from_le_bytes(b[i+4..i+8].try_into().unwrap()) as usize;
        if id == b"data" { data = b[i+8..(i+8+n).min(b.len())].to_vec(); break; } i += 8 + n + (n & 1); }
    data.chunks_exact(2).map(|c| i16::from_le_bytes([c[0], c[1]]) as f32).collect()
}
fn write_wav(p: &str, s: &[f32]) {
    let mut o = vec![]; let n = (s.len() * 2) as u32;
    o.extend(b"RIFF"); o.extend((36 + n).to_le_bytes()); o.extend(b"WAVEfmt "); o.extend(16u32.to_le_bytes()); o.extend(1u16.to_le_bytes()); o.extend(1u16.to_le_bytes());
    o.extend(48000u32.to_le_bytes()); o.extend(96000u32.to_le_bytes()); o.extend(2u16.to_le_bytes()); o.extend(16u16.to_le_bytes()); o.extend(b"data"); o.extend(n.to_le_bytes());
    for x in s { o.extend((x.clamp(-32768.0, 32767.0) as i16).to_le_bytes()); } std::fs::write(p, o).unwrap();
}
fn snr(clean: &[f32], test: &[f32]) -> (f64, usize) {
    // melhor atraso entre 0 e 60 ms, depois SNR com ganho ótimo
    let mut best = (f64::MIN, 0);
    for lag in (0..2880).step_by(48) {
        let n = clean.len().min(test.len().saturating_sub(lag));
        let (mut cc, mut tt, mut ct) = (0f64, 0f64, 0f64);
        for i in 0..n { let c = clean[i] as f64; let t = test[i + lag] as f64; cc += c*c; tt += t*t; ct += c*t; }
        let g = ct / tt.max(1e-9); let mut e = 0f64; for i in 0..n { let d = clean[i] as f64 - g * test[i + lag] as f64; e += d*d; }
        let v = 10.0 * (cc / e.max(1e-9)).log10(); if v > best.0 { best = (v, lag); }
    }
    best
}
fn main() {
    let a: Vec<String> = std::env::args().collect(); let out = &a[2];
    let clean = read_wav(&a[1]); let n = clean.len() / 480 * 480; let clean = &clean[..n];
    let mut seed = 1u64; let mut rnd = || { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; (seed as f64 / u64::MAX as f64) as f32 * 2.0 - 1.0 };
    let rms = (clean.iter().map(|x| x*x).sum::<f32>() / n as f32).sqrt();
    for (nome, kind) in [("chiado", 0), ("musica", 1)] {
        let mut noise: Vec<f32> = (0..n).map(|i| if kind == 0 { rnd() } else { let t = i as f32 / 48000.0;
            [220.0, 277.2, 329.6, 440.0].iter().map(|f| (t * f * std::f32::consts::TAU).sin()).sum::<f32>() * (1.0 + 0.5 * (t * 2.0).sin()) + 0.3 * rnd() }).collect();
        let nr = (noise.iter().map(|x| x*x).sum::<f32>() / n as f32).sqrt(); for x in noise.iter_mut() { *x *= rms / nr; } // 0 dB
        let noisy: Vec<f32> = clean.iter().zip(&noise).map(|(c, z)| c + z).collect();
        let mut rn = nnnoiseless::DenoiseState::new(); let mut o_rn = vec![0f32; n]; let t0 = Instant::now();
        for (i, o) in noisy.chunks(480).zip(o_rn.chunks_mut(480)) { rn.process_frame(o, i); }
        let t_rn = t0.elapsed().as_secs_f64() / (n / 480) as f64 * 1000.0;
        let t1 = Instant::now();
        let mut m = df::tract::DfTract::new(df::tract::DfParams::default(), &df::tract::RuntimeParams::default_with_ch(1).with_atten_lim(100.0)).unwrap();
        let t_load = t1.elapsed().as_millis();
        let mut o_df = vec![0f32; n]; let t2 = Instant::now();
        for (i, o) in noisy.chunks(480).zip(o_df.chunks_mut(480)) {
            let inp = ndarray::Array2::from_shape_fn((1, 480), |(_, k)| i[k] / 32768.0); let mut e = ndarray::Array2::<f32>::zeros((1, 480));
            m.process(inp.view(), e.view_mut()).unwrap(); for (d, v) in o.iter_mut().zip(e.iter()) { *d = v * 32768.0; } }
        let t_df = t2.elapsed().as_secs_f64() / (n / 480) as f64 * 1000.0;
        let (s0, _) = snr(clean, &noisy); let (s1, l1) = snr(clean, &o_rn); let (s2, l2) = snr(clean, &o_df);
        println!("{nome}: SNR com ruido {s0:.1} dB | RNNoise {s1:.1} dB (atraso {} ms, {t_rn:.2} ms/quadro) | DeepFilterNet {s2:.1} dB (atraso {} ms, {t_df:.2} ms/quadro, carga {t_load} ms)", l1/48, l2/48);
        write_wav(&format!("{out}/{nome}-ruido.wav"), &noisy); write_wav(&format!("{out}/{nome}-rnnoise.wav"), &o_rn); write_wav(&format!("{out}/{nome}-deepfilter.wav"), &o_df);
    }
}
