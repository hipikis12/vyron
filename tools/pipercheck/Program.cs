// v6.66 — teste do Piper: baixa (SHA-256 fixo), confere a voz, fala frases com o processo aberto e troca a velocidade.
// Uso: pipercheck <pasta para instalar> <voz.onnx>
using System.Diagnostics;
using Vyron;

int fails = 0;
void Check(bool ok, string msg) { Console.WriteLine((ok ? "OK   " : "FAIL ") + msg); if (!ok) { fails++; Console.WriteLine("::error title=Piper::" + msg); } }

var dir = args[0]; var voice = args[1];
var sw = Stopwatch.StartNew();
var err = await StudioPiper.Download(_ => { }, dir);
var exe = Path.Combine(dir, "piper", "piper.exe");
Check(err == null && File.Exists(exe), $"baixou e conferiu o Piper ({sw.ElapsedMilliseconds} ms) {err}");
Check(StudioPiper.CheckVoice(voice) == null, "a voz (.onnx + .onnx.json) é aceita");
Check(StudioPiper.CheckVoice(voice + ".nao-existe.onnx") != null, "voz que não existe é recusada");
var noJson = Path.Combine(Path.GetTempPath(), "sem-json.onnx"); File.WriteAllBytes(noJson, new byte[10]);
Check(StudioPiper.CheckVoice(noJson)?.Contains(".json") == true, "voz sem o .onnx.json explica o que falta");

using var piper = new StudioPiper();
byte[]? Say(string t, int rate, out long ms) { var s = Stopwatch.StartNew(); var w = piper.Speak(t, voice, rate, exe); ms = s.ElapsedMilliseconds; return w; }
bool Wav(byte[]? w) => w != null && w.Length > 4000 && w[0] == 'R' && w[1] == 'I' && w[2] == 'F' && w[3] == 'F';
var a = Say("Olá! Eu sou o NPC da cidade de Ariquemes.", 0, out var t1);
Check(Wav(a), $"primeira frase vira WAV ({a?.Length} bytes, {t1} ms com a voz carregando) {piper.LastError}");
var b = Say("Ana perguntou: qual a melhor comida daqui? Tacacá na feira!", 0, out var t2);
Check(Wav(b), $"segunda frase com o processo já aberto ({b?.Length} bytes, {t2} ms) {piper.LastError}");
// v6.87: velocidade máxima (10) e margem de 10% — o Piper varia um pouco a cada fala (com 8 e 15% falhava às vezes)
var c = Say("Ana perguntou: qual a melhor comida daqui? Tacacá na feira!", 10, out var t3);
Check(Wav(c) && c!.Length < b!.Length * 0.90, $"mais rápido = áudio mais curto ({c?.Length} < {b?.Length})");
var d = Say("linha um\r\nlinha dois \u0007 com controle", 0, out _);
Check(Wav(d), "quebra de linha e caracteres de controle não atrapalham");
var e = Say("   ", 0, out _);
Check(e == null, "texto vazio não chama o Piper");
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails == 0 ? 0 : 1;
