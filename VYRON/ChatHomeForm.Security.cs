using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.5 — Segurança da conta no app: sessão expirada/derrubada volta para o login, sair, sair de todos os
/// dispositivos, trocar senha e desativar conta.
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _signingOut;
    DateTime _ignoreRevokeUntil = DateTime.MinValue;

    void InitSecurity()
    {
        Action expired = () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => SignOut("Sua sessão expirou ou foi encerrada. Entre de novo para continuar."))); };
        ApiClient.SessionExpired += expired;
        FormClosed += (_, _) => ApiClient.SessionExpired -= expired;
    }

    void RegisterSecurityHandlers(HubConnection hub)
    {
        hub.On("SessionRevoked", () => BeginInvoke(new Action(() =>
        {
            if (DateTime.UtcNow < _ignoreRevokeUntil) return;   // fui eu que troquei a senha neste app
            SignOut("Sua conta foi desconectada (senha trocada ou \"Sair de todos os dispositivos\"). Entre de novo.");
        })));
        // o servidor fecha a conexão quando a sessão é revogada; uma chamada à API confirma (401 → volta ao login)
        hub.Closed += async _ => { try { await _api.MyProfile(); } catch { } };
    }

    /// <summary>Fecha tudo e volta para a tela de login (reinicia o app).</summary>
    void SignOut(string? message)
    {
        if (_signingOut) return;
        _signingOut = true;
        _exiting = true;                     // não esconder na bandeja
        try { LeaveVoice(); } catch { }
        if (message != null) ModernDialog.ShowInfo(this, "Sessão encerrada", message);
        else { try { Task.Run(() => _api.LogoutAsync()).Wait(1500); } catch { } }   // v6.2: "Sair" encerra a sessão no servidor também
        ClientSession.Token = "";
        SavedSession.Clear();                // v4.0: "manter conectado" deixa de valer ao sair / sessão encerrada
        _tray.Visible = false;
        SingleInstance.Release();   // v7.38: a cópia nova precisa poder abrir
        Application.Restart();
    }

    async Task LogoutEverywhere()
    {
        if (!ModernDialog.Confirm(this, "Sair de todos os dispositivos", "Encerrar a sua conta em todos os computadores, inclusive neste?", "Sair de todos", danger: true)) return;
        try { await _api.LogoutAll(); SignOut(null); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Sair de todos", ex.Message); }
    }

    async Task ChangePassword()
    {
        using var d = new ChangePasswordDialog();
        if (d.ShowModal(this) != DialogResult.OK) return;
        try
        {
            _ignoreRevokeUntil = DateTime.UtcNow.AddSeconds(20);
            var auth = await _api.ChangePassword(d.Current, d.New);
            ClientSession.Token = auth.Token;   // este app continua conectado com o token novo
            SavedSession.UpdateIfSaved();
            ModernDialog.ShowInfo(this, "Senha alterada", "Pronto! A senha foi trocada e os outros computadores foram desconectados.");
            if (_hub != null) { try { await _hub.StopAsync(); await _hub.StartAsync(); await RejoinAfterReconnect(); } catch { } }
        }
        catch (Exception ex) { _ignoreRevokeUntil = DateTime.MinValue; ModernDialog.ShowError(this, "Alterar senha", ex.Message); }
    }

    /// <summary>Depois de reconectar o tempo real com o token novo, volta para o canal/DM/sala abertos.</summary>
    async Task RejoinAfterReconnect()
    {
        if (_hub == null) return;
        await CallsHello();   // v7.39: voltou → o que está tocando e a chamada em que você está
        if (_channelId != 0) await _hub.InvokeAsync("JoinChannel", _channelId);
        if (_dmId != 0) await _hub.InvokeAsync("JoinDirect", _dmId);
        if (_voiceChannel != null && _voiceChannel.Id > 0) { await _hub.InvokeAsync("VoiceJoin", _voiceChannel.Id); await PushVoiceState(); await VerifyVoiceMode(); }
        else if (_voice == null) _ = TryResumeVoice("tempo real voltou");   // v6.14: a sala fechou enquanto a internet estava fora
        await SyncActivities();   // v5.1
        await CatchUpMessages();  // v5.6.1: o que chegou enquanto o tempo real estava fora
    }

    async Task DeactivateAccount()
    {
        var pass = PasswordPrompt.Show(this, "Desativar conta", "Digite a sua senha para confirmar. Depois disso ninguém consegue entrar nesta conta.");
        if (pass == null) return;
        if (!ModernDialog.Confirm(this, "Desativar conta", "Tem certeza? Isso não pode ser desfeito pelo app.", "Desativar", danger: true)) return;
        try { await _api.Deactivate(pass); SignOut("Sua conta foi desativada."); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Desativar conta", ex.Message); }
    }
}

/// <summary>v3.5: senha atual + nova + confirmação, com as mesmas regras do servidor.</summary>
internal sealed class ChangePasswordDialog : ModernModal
{
    readonly InputBox _current = new(password: true), _new = new(password: true), _confirm = new(password: true);
    readonly Label _error = new() { ForeColor = ModernTheme.Red, Font = ModernTheme.F(9.5f), BackColor = Color.Transparent, AutoSize = false };
    public string Current => _current.Text;
    public string New => _new.Text;

    public ChangePasswordDialog() : base("Alterar senha", "Digite a senha atual e a nova senha.", 460)
    {
        int y = 0, w = Width - 32;
        void field(string caption, InputBox box)
        {
            var c = ModernTheme.Caption(caption); c.Location = new Point(16, y); Body.Controls.Add(c); y += 24;
            box.SetBounds(16, y, w, 40); Body.Controls.Add(box); y += 52;
        }
        field("Senha atual", _current);
        field("Nova senha", _new);
        field("Confirmar nova senha", _confirm);
        _error.SetBounds(16, y - 6, w, 36); Body.Controls.Add(_error);
        var ok = AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.None);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        AcceptButton = ok;
        ok.Click += (_, _) =>
        {
            var problem = PasswordRules.Problem(_new.Text, ClientSession.Username);
            if (_current.Text.Length == 0) { _error.Text = "Digite a senha atual."; _current.Error = true; return; }
            if (problem != null) { _error.Text = problem; _new.Error = true; return; }
            if (_new.Text != _confirm.Text) { _error.Text = "As senhas novas não são iguais."; _confirm.Error = true; return; }
            DialogResult = DialogResult.OK; Close();
        };
        SetBodyHeight(y + 30);
        Shown += (_, _) => _current.Box.Focus();
    }
}

/// <summary>Pede só a senha (confirmar ações perigosas).</summary>
internal sealed class PasswordPrompt : ModernModal
{
    readonly InputBox _pass = new(password: true);

    PasswordPrompt(string title, string text) : base(title, null, 460)
    {
        var size = TextRenderer.MeasureText(text, ModernTheme.F(10f), new Size(Width - 32, int.MaxValue), TextFormatFlags.WordBreak);
        Body.Controls.Add(new Label { Text = text, Font = ModernTheme.F(10f), ForeColor = ModernTheme.TextNormal, Bounds = new Rectangle(16, 0, Width - 32, size.Height + 4), BackColor = Color.Transparent });
        int y = size.Height + 12;
        var c = ModernTheme.Caption("Senha"); c.Location = new Point(16, y); Body.Controls.Add(c);
        _pass.SetBounds(16, y + 24, Width - 32, 40); Body.Controls.Add(_pass);
        AddFooterButton("Confirmar", ButtonKind.Danger, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        SetBodyHeight(y + 70);
        Shown += (_, _) => _pass.Box.Focus();
    }

    public static string? Show(IWin32Window owner, string title, string text)
    {
        using var d = new PasswordPrompt(title, text);
        return d.ShowModal(owner) == DialogResult.OK && d._pass.Text.Length > 0 ? d._pass.Text : null;
    }
}

/// <summary>v3.5: mesmas regras de usuário/senha do servidor, para avisar antes de enviar.</summary>
internal static class PasswordRules
{
    static readonly System.Text.RegularExpressions.Regex UserRx = new("^[A-Za-z0-9_.]{3,32}$");

    public static string? UsernameProblem(string name)
    {
        if (!UserRx.IsMatch(name)) return "O usuário deve ter de 3 a 32 caracteres: letras sem acento, números, ponto ou sublinhado.";
        if (name.StartsWith('.') || name.EndsWith('.') || name.Contains("..")) return "O usuário não pode começar/terminar com ponto nem ter dois pontos seguidos.";
        return null;
    }

    public static string? Problem(string password, string username)
    {
        if (password.Length < 8) return "A senha precisa ter pelo menos 8 caracteres.";
        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72) return "A senha pode ter no máximo 72 caracteres.";
        if (password.Equals(username, StringComparison.OrdinalIgnoreCase)) return "A senha não pode ser igual ao nome de usuário.";
        if (password.Distinct().Count() < 4) return "Use uma senha com mais variedade de caracteres.";
        return null;
    }
}
