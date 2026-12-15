namespace Vyron;

/// <summary>v7.68: figurinha nova escolhida na página (bytes já lidos lá; o som com a duração medida pelo navegador).</summary>
internal sealed record StickerDraft(byte[] Image, string ImageName, string ImageType, byte[]? Sound, string SoundName, string SoundType, int SoundMs, bool SendNow);

/// <summary>
/// v7.68 — figurinhas no app do Windows: o botão 🏷 do campo de mensagem abre o painel da página do chat com a coleção
/// (GET /api/stickers); clicar envia (canal ou conversa direta — quem chama decide pelo <c>send</c>), botão direito tira da
/// coleção, "＋ Nova" cria (imagem + som opcional) e o ＋ no canto de uma figurinha recebida salva na coleção.
/// O servidor confere tudo (só envia quem tem a figurinha; tipo pelos primeiros bytes; limites de tamanho e duração).
/// </summary>
internal sealed class StickerBridge
{
    readonly Control _owner;
    readonly ApiClient _api;
    readonly MessageView _view;
    readonly Func<string, Task> _send;
    readonly Func<bool> _canOpen;
    List<StickerItem>? _mine;
    bool _busy;

    StickerBridge(Control owner, ApiClient api, MessageView view, Composer composer, Func<string, Task> send, Func<bool>? canOpen)
    {
        _owner = owner; _api = api; _view = view; _send = send; _canOpen = canOpen ?? (() => true);
        composer.StickerRequested += anchor => { if (_canOpen()) _ = Open(); };
        view.StickerPicked += key => _ = Send(key);
        view.StickerSaveRequested += key => _ = Save(key);
        view.StickerRemoveRequested += key => _ = Remove(key);
        view.StickerCreateRequested += d => _ = Create(d);
        _ = Load(false);   // a página precisa da coleção para mostrar o ＋ nas figurinhas que você ainda não tem
    }

    public static StickerBridge Attach(Control owner, ApiClient api, MessageView view, Composer composer, Func<string, Task> send, Func<bool>? canOpen = null) =>
        new(owner, api, view, composer, send, canOpen);

    async Task Load(bool open, bool refresh = false)
    {
        try { _mine = await _api.Stickers(); }
        catch { if (!open && _mine == null) return; _mine ??= new(); }   // sem a coleção ainda: não marca nada com ＋
        UI(() => _view.SetStickers(_mine, open: open, refresh: refresh));
    }

    async Task Open()
    {
        if (_mine == null) { await Load(true); return; }
        _view.SetStickers(_mine, open: true);
        _ = Load(false);   // atualiza por trás (figurinhas salvas pelo celular)
    }

    async Task Send(string key)
    {
        try { await _send(key); }
        catch (Exception ex) { UI(() => ModernDialog.ShowError(_owner.FindForm(), "Figurinha não enviada", ex.Message)); }
    }

    async Task Save(string key)
    {
        try { await _api.SaveSticker(key); await Load(false, refresh: true); }
        catch (Exception ex) { UI(() => ModernDialog.ShowError(_owner.FindForm(), "Figurinhas", ex.Message)); await Load(false, refresh: true); }
    }

    async Task Remove(string key)
    {
        try { await _api.RemoveSticker(key); }
        catch (Exception ex) { UI(() => ModernDialog.ShowError(_owner.FindForm(), "Figurinhas", ex.Message)); }
        await Load(false, refresh: true);
    }

    async Task Create(StickerDraft d)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var s = await _api.CreateSticker(d.Image, d.ImageName, d.ImageType, d.Sound, d.SoundName, d.SoundType, d.SoundMs);
            try { _mine = await _api.Stickers(); } catch { }
            UI(() => _view.SetStickers(_mine, created: true, refresh: true));
            if (d.SendNow && s != null && !string.IsNullOrEmpty(s.Key)) await Send(s.Key);
        }
        catch (Exception ex) { UI(() => _view.SetStickers(null, error: ex.Message)); }
        finally { _busy = false; }
    }

    void UI(Action a)
    {
        if (_owner.IsDisposed) return;
        if (_owner.InvokeRequired) { try { _owner.BeginInvoke(a); } catch { } }
        else a();
    }
}
