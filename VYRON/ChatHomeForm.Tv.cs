using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.23 — Canal de TV: o chat do canal fica na janela principal e o tocador abre numa janela própria (dá para pôr
/// em outro monitor ou em tela cheia). Uma janela por canal; fechar o VYRON fecha as TVs.
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly Dictionary<int, TvForm> _tvWindows = new();
    bool _tvCloseHooked;

    static bool IsTv(ChannelItem c) => c.Type.Equals("Tv", StringComparison.OrdinalIgnoreCase);

    /// <summary>Abre (ou traz para a frente) a TV do canal. Clicar no canal de novo não puxa a TV por cima do chat.</summary>
    void OpenTv(ChannelItem c, bool activate = true)
    {
        if (_server == null || _server.Id != c.ServerId) return;
        if (!_tvCloseHooked)
        {
            _tvCloseHooked = true;
            FormClosed += (_, _) => { foreach (var f in _tvWindows.Values.ToList()) try { f.Close(); } catch { } };
        }
        if (_tvWindows.TryGetValue(c.Id, out var open) && !open.IsDisposed)
        {
            if (!activate) return;
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            if (!open.Visible) open.Show();
            open.Activate();
            return;
        }
        var tv = new TvForm(_api, _server, c);
        _tvWindows[c.Id] = tv;
        tv.FormClosed += (_, _) => { if (_tvWindows.TryGetValue(c.Id, out var cur) && cur == tv) _tvWindows.Remove(c.Id); };
        tv.Show();
    }

    void RegisterTvHandlers(HubConnection hub)
    {
        // um admin mudou as listas do canal ou o "esconder +18"
        hub.On<int>("TvChanged", channelId => BeginInvoke(new Action(async () =>
        {
            if (_tvWindows.TryGetValue(channelId, out var f) && !f.IsDisposed) await f.ReloadConfig();
        })));
    }
}
