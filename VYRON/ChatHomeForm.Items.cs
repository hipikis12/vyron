using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v7.13 — Itens do Arsenal ao vivo no app para Windows e avisos que faltavam:
///  • alguém trocou de moldura/nome/selo/bolha → a lista de membros e as mensagens na tela mudam na hora;
///  • presente recebido, pérolas que chegaram (compra aprovada ou entrega da equipe) e pedido de amizade avisam
///    (aviso do Windows quando o VYRON não está na frente; aviso dentro do app quando está).
/// </summary>
public sealed partial class ChatHomeForm
{
    void RegisterItemHandlers(HubConnection hub)
    {
        hub.On<int, ItemDeco?>("DecoChanged", (uid, deco) => BeginInvoke(() =>
        {
            _members.SetDeco(uid, deco);
            _view.SetDeco(uid, deco);
        }));
        hub.On<JsonElement>("ItemReceived", x => BeginInvoke(() =>
        {
            string S(string k) => x.ValueKind == JsonValueKind.Object && x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var name = S("name"); var from = S("from"); var note = S("note");
            bool premium = S("itemId") == "premium";
            var text = (name.Length > 0 ? name : "Um item") + (from.Length > 0 ? " de " + from : "") + (note.Length > 0 ? ": “" + note + "”" : "");
            Notice("🎁 Você recebeu um presente!", text, () => { if (!premium) OpenArsenal("inventario"); return Task.CompletedTask; }, "notify");
        }));
        hub.On<int>("PearlsChanged", balance => BeginInvoke(() =>
        {
            if (ArsenalForm.Playing) return;   // v7.43: jogando, o jogo cobra/dá pérolas o tempo todo — o saldo aparece no topo do jogo
            Notice("🫧 Pérolas", $"Seu saldo agora: {balance:N0} pérolas.", () => { OpenArsenal(); return Task.CompletedTask; }, "notify");
        }));
    }

    /// <summary>Pedido de amizade chegou (o registro do evento fica em ChatHomeForm.Home, junto com a lista de amigos).</summary>
    async void OnFriendRequest(JsonElement x)
    {
        int uid = x.ValueKind == JsonValueKind.Object && x.TryGetProperty("userId", out var u) && u.TryGetInt32(out var id) ? id : 0;
        string who = "Alguém";
        if (uid > 0) { try { who = (await _api.UserCard(uid)).Name; } catch { } }
        Notice("👋 Pedido de amizade", $"{who} quer ser seu amigo.", () => EnterHome(), "notify");
    }

    /// <summary>Aviso que vale mesmo com o VYRON na frente: dentro do app quando a janela está ativa; senão, o do Windows.</summary>
    void Notice(string title, string text, Func<Task> open, string sound)
    {
        if (DoNotDisturb) return;
        if (WindowFocused)
        {
            if (AppSettings.Current.NotificationSound) NotifySound.Play(sound);
            InAppToast.Show(this, title, text, open);
            return;
        }
        Alert(title, text, false, open, sound);
    }
}

/// <summary>v7.13: aviso pequeno no canto de baixo da janela (some sozinho em 6 s; clique abre).</summary>
internal sealed class InAppToast : Control
{
    static InAppToast? _current;
    readonly string _title, _text;
    string? _key;   // v7.87: conversa do aviso ("ch-5", "dm-12") — some quando ela é lida
    readonly Func<Task> _open;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 6000 };
    bool _hover;

    InAppToast(string title, string text, Func<Task> open)
    {
        _title = title; _text = text; _open = open;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Size = new Size(340, 74); Cursor = Cursors.Hand;
        _timer.Tick += (_, _) => { if (!_hover) Close(); };
        _timer.Start();
    }

    /// <summary>v7.87: leu a conversa (aqui ou em outro aparelho) — o aviso dela some na hora.</summary>
    public static void Dismiss(string key)
    {
        try { if (_current is { } c && c._key == key) c.Close(); } catch { }
    }

    public static void Show(Form owner, string title, string text, Func<Task> open, string? key = null)
    {
        try { _current?.Close(); } catch { }
        var t = new InAppToast(title, text, open) { _key = key };
        owner.Controls.Add(t);
        t.Location = new Point(owner.ClientSize.Width - t.Width - 24, owner.ClientSize.Height - t.Height - 96);
        t.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        t.BringToFront();
        _current = t;
    }

    void Close() { _timer.Stop(); Parent?.Controls.Remove(this); Dispose(); if (ReferenceEquals(_current, this)) _current = null; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override async void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        var go = _open;
        bool closeOnly = e.X > Width - 28 && e.Y < 28;
        Close();
        if (!closeOnly) { try { await go(); } catch { } }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.BackOf(Parent));
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        ModernTheme.FillRound(g, _hover ? ModernTheme.Selected : ModernTheme.MenuBg, r, 12);
        using (var path = ModernTheme.RoundRect(r, 12)) using (var pen = new Pen(ModernTheme.Accent, 1.4f)) g.DrawPath(pen, path);
        ModernTheme.FillRound(g, ModernTheme.Accent, new RectangleF(0, 14, 4, Height - 28), 2);
        ModernTheme.DrawText(g, _title, ModernTheme.Semibold(10.5f), new Rectangle(16, 10, Width - 48, 22), ModernTheme.Text);
        ModernTheme.DrawText(g, _text, ModernTheme.F(9.5f), new Rectangle(16, 32, Width - 28, 34), ModernTheme.TextNormal,
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Close, ModernTheme.Icon(8f), new Rectangle(Width - 28, 6, 22, 22), ModernTheme.Muted);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
