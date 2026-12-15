using System.Text.Json.Nodes;
using QRCoder;

namespace Vyron;

/// <summary>
/// v6.30 — Câmera do celular (Estúdio; v6.31: também nas salas e chamadas). Cria o pareamento no servidor, faz o QR Code (https://…/cam/#id.chave) e
/// repassa a oferta do celular para a página e a resposta da página para o servidor. A imagem vai direto do celular
/// para a página do Estúdio pelo WebRTC (ou pelo TURN do VYRON); aqui só passam esses dois textos.
/// </summary>
internal sealed class PhoneCamLink : IDisposable
{
    readonly Action<object> _post;
    readonly ApiClient _api = new();
    CancellationTokenSource? _cts;
    string? _id;
    volatile bool _connected;

    public PhoneCamLink(Action<object> post) => _post = post;

    public async Task StartAsync()
    {
        Stop();
        var cts = _cts = new CancellationTokenSource();
        try
        {
            var (id, key) = await _api.CamCreate();
            if (cts.IsCancellationRequested) { _ = _api.CamDelete(id); return; }
            _id = id;
            JsonNode? ice = null;
            try { ice = JsonNode.Parse(await _api.IceServers())?["iceServers"]; } catch { }
            var baseUrl = ClientSession.ServerUrl.TrimEnd('/');
            var url = $"{baseUrl}/cam/#{id}.{key}";
            _post(new
            {
                type = "phoneQr",
                qr = "data:image/png;base64," + Convert.ToBase64String(Qr(url)),
                host = new Uri(baseUrl).Host,
                https = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase),
                ice = ice ?? new JsonArray(),
            });
            _ = PollAsync(id, cts.Token);
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested) _post(new { type = "phoneError", text = "Não deu para gerar o QR Code: " + ex.Message });
        }
    }

    static byte[] Qr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(8);
    }

    async Task PollAsync(string id, CancellationToken ct)
    {
        int last = 0, errors = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var o = await _api.CamOffer(id, last, ct);
                errors = 0;
                if (o is { } offer)
                {
                    last = offer.Seq;
                    _post(new { type = "phoneOffer", seq = offer.Seq, sdp = offer.Sdp, device = offer.Device });
                }
            }
            catch (KeyNotFoundException) { if (!ct.IsCancellationRequested) _post(new { type = "phoneExpired" }); return; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { if (++errors == 5) ErrorReporter.Crumb("estudio", "celular: " + ex.Message); }
            try { await Task.Delay(_connected ? 3000 : errors > 0 ? 3000 : 1000, ct); } catch { return; }
        }
    }

    public async Task AnswerAsync(int seq, string sdp)
    {
        if (_id == null) return;
        try { await _api.CamAnswer(_id, seq, sdp); }
        catch (Exception ex) { _post(new { type = "phoneError", text = "Não deu para responder ao celular: " + ex.Message }); }
    }

    public void SetConnected(bool on) => _connected = on;

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose(); _cts = null; _connected = false;
        if (_id is string id) { _id = null; _ = SafeDelete(id); }
    }

    async Task SafeDelete(string id) { try { await _api.CamDelete(id); } catch { } }

    public void Dispose() => Stop();
}
