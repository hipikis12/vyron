// v6.72 — testes do complemento do Estúdio: uso: packcheck <pasta de trabalho> [studio-pack.zip do app] [sha256 gravado no app]
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using Vyron;

int fails = 0;
void Check(bool ok, string msg) { Console.WriteLine((ok ? "OK   " : "FAIL ") + msg); if (!ok) { fails++; if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != null) Console.WriteLine("::error title=Complemento do Estúdio::" + msg); } }

var work = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "packcheck"));
if (Directory.Exists(work)) Directory.Delete(work, true);
Directory.CreateDirectory(work);
var root = Path.Combine(work, "studio");

string MakeZip(string name, params (string Path, string Text)[] files)
{
    var p = Path.Combine(work, name);
    using var z = ZipFile.Open(p, ZipArchiveMode.Create);
    foreach (var (fp, t) in files) { var e = z.CreateEntry(fp); using var w = new StreamWriter(e.Open(), Encoding.UTF8); w.Write(t); }
    return p;
}

// 1. instala certo
var good = MakeZip("bom.zip", ("studio.html", "<html>estudio</html>"), ("vendor3d.js", "x"), ("city/cars/a.glb", "glb"));
var hGood = StudioPackCore.FileHash(good);
var err = StudioPackCore.InstallFromZip(good, hGood, root);
Check(err == null, "instala o .zip certo (" + (err ?? "ok") + ")");
Check(StudioPackCore.IsInstalled(root, hGood) && File.Exists(Path.Combine(root, StudioPackCore.Id(hGood), "city", "cars", "a.glb")), "fica instalado, com as subpastas");
Check(StudioPackCore.IsInstalled(root, hGood.ToUpperInvariant()), "o SHA-256 em maiúsculas também vale");

// 2. SHA-256 diferente: nada muda
var other = MakeZip("outro.zip", ("studio.html", "<html>outro</html>"));
var hOther = StudioPackCore.FileHash(other);
err = StudioPackCore.InstallFromZip(other, hGood.Replace(hGood[0], hGood[0] == 'a' ? 'b' : 'a'), root);
Check(err != null && err.Contains("SHA-256"), "recusa .zip com SHA-256 diferente (" + err + ")");
Check(StudioPackCore.IsInstalled(root, hGood), "o Estúdio que estava continua instalado");

// 3. caminho estranho (zip slip)
var slip = Path.Combine(work, "slip.zip");
using (var z = ZipFile.Open(slip, ZipArchiveMode.Create))
{
    using (var w = new StreamWriter(z.CreateEntry("studio.html").Open())) w.Write("x");
    using (var w = new StreamWriter(z.CreateEntry("../fora.txt").Open())) w.Write("x");
}
err = StudioPackCore.InstallFromZip(slip, StudioPackCore.FileHash(slip), root);
Check(err != null && !File.Exists(Path.Combine(work, "fora.txt")) && !File.Exists(Path.Combine(root, "fora.txt")), "recusa caminho '../' (nada sai da pasta) (" + err + ")");
Check(!Directory.Exists(Path.Combine(root, StudioPackCore.Id(StudioPackCore.FileHash(slip)))) && !Directory.EnumerateDirectories(root, "*.tmp").Any(), "não deixa pasta pela metade");

// 4. sem studio.html
var noHtml = MakeZip("semhtml.zip", ("vendor3d.js", "x"));
err = StudioPackCore.InstallFromZip(noHtml, StudioPackCore.FileHash(noHtml), root);
Check(err != null && err.Contains("incompleto"), "recusa .zip sem studio.html (" + err + ")");

// 5. versão nova tira a antiga
err = StudioPackCore.InstallFromZip(other, hOther, root);
Check(err == null && StudioPackCore.IsInstalled(root, hOther) && !Directory.Exists(Path.Combine(root, StudioPackCore.Id(hGood))), "a versão nova entra e a antiga sai");

// 6. download (servidor local de teste)
var port = 18000 + Random.Shared.Next(1000);
var listener = new HttpListener(); listener.Prefixes.Add($"http://127.0.0.1:{port}/"); listener.Start();
var bytes = File.ReadAllBytes(good);
_ = Task.Run(async () =>
{
    while (listener.IsListening)
    {
        HttpListenerContext c; try { c = await listener.GetContextAsync(); } catch { break; }
        if (c.Request.Url!.AbsolutePath == "/studio/ok.zip") { c.Response.ContentLength64 = bytes.Length; await c.Response.OutputStream.WriteAsync(bytes); }
        else c.Response.StatusCode = 404;
        c.Response.Close();
    }
});
using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
{
    var dest = Path.Combine(work, "baixado.part"); int last = -1;
    err = await StudioPackCore.Download(http, $"http://127.0.0.1:{port}/studio/ok.zip", dest, new SyncProgress(p => last = p), CancellationToken.None);
    Check(err == null && File.Exists(dest) && StudioPackCore.FileHash(dest) == hGood && last == 100, $"baixa o .zip inteiro (progresso {last}%) ({err ?? "ok"})");
    err = await StudioPackCore.Download(http, $"http://127.0.0.1:{port}/studio/nao.zip", Path.Combine(work, "x.part"), null, CancellationToken.None);
    Check(err != null && err.Contains("ainda não está no servidor"), "avisa quando o servidor não tem o Estúdio (" + err + ")");
    using var cts = new CancellationTokenSource(); cts.Cancel();
    err = await StudioPackCore.Download(http, $"http://127.0.0.1:{port}/studio/ok.zip", Path.Combine(work, "y.part"), null, cts.Token);
    Check(err == "", "cancelar não mostra erro");
}
listener.Stop();

// 7. o complemento de verdade, gerado na compilação do app
if (args.Length >= 3)
{
    var real = args[1]; var hash = args[2].Trim().ToLowerInvariant();
    Check(StudioPackCore.FileHash(real) == hash, "o studio-pack.zip do app tem o SHA-256 gravado no VYRON.dll");
    var r2 = Path.Combine(work, "real");
    err = StudioPackCore.InstallFromZip(real, hash, r2);
    var d = Path.Combine(r2, StudioPackCore.Id(hash));
    Check(err == null, "instala o complemento de verdade (" + (err ?? "ok") + ")");
    foreach (var f in new[] { "studio.html", "tiktokchat.js", "vendor3d.js", Path.Combine("city", "cars", "vehicle-motorcycle.glb"), Path.Combine("city", "Textures", "colormap.png"),
                              Path.Combine("boom", "tiktok.html"), Path.Combine("boom", "app.bundle.js"), Path.Combine("boom", "tiktok-mode.js"), Path.Combine("boom", "assets", "sprites-hd", "fox-mint.png") })
        Check(File.Exists(Path.Combine(d, f)), "complemento tem " + f.Replace('\\', '/'));
    var n = Directory.Exists(Path.Combine(d, "city")) ? Directory.GetFiles(Path.Combine(d, "city"), "*", SearchOption.AllDirectories).Length : 0;
    Check(n >= 15, $"complemento tem as peças da cidade ({n})");
    Console.WriteLine($"::notice::Complemento do Estúdio: {new FileInfo(real).Length / 1024} KB, {n} peças da cidade, id {StudioPackCore.Id(hash)}");
}

Console.WriteLine(fails == 0 ? "TUDO OK" : fails + " FALHA(S)");
return fails == 0 ? 0 : 1;

sealed class SyncProgress(Action<int> a) : IProgress<int> { public void Report(int v) => a(v); }
