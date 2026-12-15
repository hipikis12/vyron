using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>v6.31 — Uma tela de chamada que aceita a câmera do celular (sala no Tencent, sala no servidor próprio, chamada privada).</summary>
internal interface IPhoneCamTarget
{
    /// <summary>Dá para usar agora? null = sim; texto = o motivo (vazio = já avisou a pessoa).</summary>
    string? PhoneCamCheck();
    /// <summary>Entrega uma mensagem à página que recebe a imagem (phoneOffer, phoneCmd, phoneEnd).</summary>
    void PhoneCamPost(object message);
}

/// <summary>
/// v6.31 — Celular como câmera na sala ou chamada: mostra o QR Code e o estado, e liga o pareamento (<see cref="PhoneCamLink"/>)
/// com a página da chamada, que recebe a imagem direto do celular. Uma de cada vez no app.
/// Fechar a janela com o celular conectado só esconde (a câmera continua); "Parar" desliga.
/// </summary>
internal sealed class PhoneCamDialog : ModernModal
{
    static PhoneCamDialog? _cur;

    readonly IPhoneCamTarget _target;
    readonly PhoneCamLink _link;
    readonly PictureBox _qr = new() { Size = new Size(232, 232), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    readonly Label _msg = new() { AutoSize = false, ForeColor = ModernTheme.TextNormal, BackColor = Color.Transparent };
    readonly ModernButton _flip = new("Trocar câmera"), _torch = new("Lanterna"), _again = new("Novo QR Code"), _stop = new("Parar", ButtonKind.Danger);
    JsonNode? _ice;
    bool _connected, _torchOn, _stopped;
    string _device = "";

    /// <summary>Abre (ou traz para a frente) a câmera do celular para esta chamada.</summary>
    public static void Open(IPhoneCamTarget target, IWin32Window? owner)
    {
        if (_cur != null && !_cur.IsDisposed)
        {
            if (ReferenceEquals(_cur._target, target)) { _cur.ShowNear(owner); return; }
            _cur.StopAll();   // outra chamada: começa de novo
        }
        var why = target.PhoneCamCheck();
        if (why != null) { if (why.Length > 0) ModernDialog.ShowInfo(owner, "Câmera do celular", why); return; }
        _cur = new PhoneCamDialog(target);
        _cur.ShowNear(owner);
        _ = _cur._link.StartAsync();
    }

    /// <summary>Mensagens da página da chamada (phoneAnswer / phoneState).</summary>
    public static void FromPage(IPhoneCamTarget target, JsonNode d)
    {
        var c = _cur;
        if (c == null || c.IsDisposed || !ReferenceEquals(c._target, target)) return;
        c.OnPage(d);
    }

    /// <summary>A chamada acabou (ou trocou de modo): desliga o celular e fecha.</summary>
    public static void TargetGone(IPhoneCamTarget target)
    {
        var c = _cur;
        if (c != null && !c.IsDisposed && ReferenceEquals(c._target, target)) c.StopAll(tellPage: false);
    }

    /// <summary>A pessoa desligou a câmera pela chamada: avisa o celular e fecha.</summary>
    public static void StopFor(IPhoneCamTarget target)
    {
        var c = _cur;
        if (c != null && !c.IsDisposed && ReferenceEquals(c._target, target)) c.StopAll();
    }

    public static bool ActiveFor(IPhoneCamTarget target) => _cur != null && !_cur.IsDisposed && ReferenceEquals(_cur._target, target);

    PhoneCamDialog(IPhoneCamTarget target) : base("📱 Celular como câmera", "Aponte a câmera do celular para o código e toque no link.", 420)
    {
        _target = target;
        _link = new PhoneCamLink(m => { if (!IsDisposed && IsHandleCreated) try { BeginInvoke(new Action(() => OnLink(m))); } catch { } });
        HideFooter();
        int w = Width - 32;
        _qr.Location = new Point(16 + (w - 232) / 2, 4);
        _msg.Font = ModernTheme.F(10f); _msg.Location = new Point(16, 248); _msg.Size = new Size(w, 58);
        _msg.Text = "Gerando o QR Code…";
        foreach (var b in new[] { _flip, _torch, _again, _stop }) { b.Height = 34; b.AutoSize = false; }
        _flip.SetBounds(16, 312, 120, 34); _torch.SetBounds(142, 312, 100, 34); _again.SetBounds(16, 312, 130, 34); _stop.SetBounds(16 + w - 90, 312, 90, 34);
        _flip.Click += (_, _) => _target.PhoneCamPost(new { type = "phoneCmd", cmd = new { cmd = "flip" } });
        _torch.Click += (_, _) => _target.PhoneCamPost(new { type = "phoneCmd", cmd = new { cmd = "torch", on = !_torchOn } });
        _again.Click += async (_, _) => { _qr.Image = null; _msg.Text = "Gerando o QR Code…"; await _link.StartAsync(); };
        _stop.Click += (_, _) => StopAll();
        Body.Controls.AddRange(new Control[] { _qr, _msg, _flip, _torch, _again, _stop });
        SetBodyHeight(354);
        UpdateUi();
    }

    void ShowNear(IWin32Window? owner)
    {
        var top = (owner as Control)?.TopLevelControl as Form;
        if (!Visible)
        {
            StartPosition = FormStartPosition.Manual;
            var area = top != null ? new Rectangle(top.Location, top.Size) : Screen.PrimaryScreen!.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            if (top != null) Show(top); else Show();
        }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void UpdateUi()
    {
        _qr.Visible = !_connected;
        _flip.Visible = _connected; _torch.Visible = _connected && _torchVisible; _again.Visible = !_connected;
        _torch.Text = _torchOn ? "Apagar" : "Lanterna";
    }
    bool _torchVisible;

    void OnLink(object m)
    {
        if (_stopped || IsDisposed) return;
        var d = JsonSerializer.SerializeToNode(m);
        switch ((string?)d?["type"])
        {
            case "phoneQr":
                _ice = d!["ice"]?.DeepClone();
                try
                {
                    var b64 = ((string?)d["qr"] ?? "").Split(',').Last();
                    using var ms = new MemoryStream(Convert.FromBase64String(b64));
                    _qr.Image?.Dispose(); _qr.Image = Image.FromStream(ms);
                }
                catch { }
                _msg.Text = (bool?)d["https"] == false
                    ? "Atenção: o celular só libera a câmera em endereço https (" + (string?)d["host"] + " não é)."
                    : "Use o mesmo Wi-Fi do PC. No celular: Safari (iPhone) ou Chrome (Android). O código vale por 15 minutos sem uso.";
                break;
            case "phoneOffer":
                _msg.Text = "Conectando ao " + ((string?)d!["device"] ?? "celular") + "…";
                _target.PhoneCamPost(new { type = "phoneOffer", seq = (int?)d["seq"] ?? 0, sdp = (string?)d["sdp"] ?? "", device = (string?)d["device"] ?? "Celular", ice = _ice ?? new JsonArray() });
                break;
            case "phoneExpired":
                if (!_connected) { _qr.Image = null; _msg.Text = "O código venceu. Clique em \"Novo QR Code\"."; }
                break;
            case "phoneError":
                _msg.Text = (string?)d!["text"] ?? "Erro na câmera do celular.";
                break;
        }
        UpdateUi();
    }

    void OnPage(JsonNode d)
    {
        switch ((string?)d["type"])
        {
            case "phoneAnswer":
                _ = _link.AnswerAsync((int?)d["seq"] ?? 0, (string?)d["sdp"] ?? "");
                break;
            case "phoneState":
                if ((bool?)d["stopped"] == true) { StopAll(tellPage: false); return; }
                bool was = _connected;
                _connected = (bool?)d["connected"] == true;
                _link.SetConnected(_connected);
                if (!string.IsNullOrEmpty((string?)d["device"])) _device = (string?)d["device"] ?? "";
                _torchVisible = (bool?)d["torch"] == true; _torchOn = (bool?)d["torchOn"] == true;
                var facing = (string?)d["facing"];
                _msg.Text = _connected
                    ? "📱 " + (_device.Length > 0 ? _device : "Celular") + " conectado" + (facing == "user" ? " • câmera da frente" : facing == "environment" ? " • câmera de trás" : "") + ". Pode fechar esta janela; a câmera continua."
                    : (bool?)d["lost"] == true ? "O celular desconectou. No celular, toque em \"Ligar de novo\" ou leia o QR Code de novo." : _msg.Text;
                UpdateUi();
                if (_connected && !was) { var t = new System.Windows.Forms.Timer { Interval = 1500 }; t.Tick += (_, _) => { t.Stop(); t.Dispose(); if (!IsDisposed && _connected) Hide(); }; t.Start(); }
                break;
        }
    }

    void StopAll(bool tellPage = true) { if (StopCore(tellPage) && !IsDisposed) Close(); }

    bool StopCore(bool tellPage)
    {
        if (_stopped) return false;
        _stopped = true;
        if (tellPage) try { _target.PhoneCamPost(new { type = "phoneEnd" }); } catch { }
        _link.Dispose();
        if (ReferenceEquals(_cur, this)) _cur = null;
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // fechar com a câmera ligada só esconde; sem conexão ainda, fechar = desistir
        if (!_stopped && _connected && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        StopCore(tellPage: true);
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _qr.Image?.Dispose();
        base.OnFormClosed(e);
    }
}
