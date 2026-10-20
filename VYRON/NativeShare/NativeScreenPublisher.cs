using System.Runtime.InteropServices;
using LiveKit.Proto;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Publica numa sala do LiveKit a tela já codificada em H.264 (vídeo pré-codificado: o LiveKit não codifica de
/// novo, só empacota e envia). Uma camada só (sem simulcast). Depois de cada quadro, o app lê o que o LiveKit pede:
/// quadro-chave (alguém entrou ou perdeu pacotes) e a taxa alvo (o que a rede aguenta agora).
/// Fluxo testado com o livekit_ffi v0.12.83: Connect → ReadyForRoomEvent → NewVideoSource(ENCODED) → CreateVideoTrack →
/// PublishTrack(H264, PRE_ENCODED, sem simulcast, fonte = tela) → CaptureEncodedVideoFrame + TakeEncodedVideoSourceFeedback.
/// </summary>
internal sealed class NativeScreenPublisher : IDisposable
{
    readonly LiveKitFfi _ffi;
    ulong _room, _local, _source, _track;
    string _trackSid = "";
    int _width, _height;

    public readonly record struct Feedback(bool KeyframeRequested, ulong? TargetBps, double? TargetFps);

    /// <summary>A sala caiu (motivo).</summary>
    public event Action<string>? Disconnected;

    public NativeScreenPublisher(LiveKitFfi ffi)
    {
        _ffi = ffi;
        _ffi.RoomEvent += OnRoomEvent;
    }

    public bool Published => _track != 0 && _trackSid.Length > 0;

    void OnRoomEvent(RoomEvent ev)
    {
        if (_room == 0 || ev.RoomHandle != _room) return;
        if (ev.MessageCase == RoomEvent.MessageOneofCase.Disconnected) Disconnected?.Invoke(ev.Disconnected.Reason.ToString());
        else if (ev.MessageCase == RoomEvent.MessageOneofCase.Eos) Disconnected?.Invoke("fim da sala");
    }

    public async Task ConnectAsync(string url, string token)
    {
        var (id, done) = _ffi.NewAsync(TimeSpan.FromSeconds(30));
        var req = new FfiRequest { Connect = new ConnectRequest { Url = url, Token = token, RequestAsyncId = id, Options = new RoomOptions { AutoSubscribe = false, Dynacast = false, AdaptiveStream = false } } };
        _ffi.Request(req);
        var ev = (await done).Connect;
        if (ev.MessageCase == ConnectCallback.MessageOneofCase.Error) throw new InvalidOperationException("Não conectou na sala: " + ev.Error);
        _room = ev.Result.Room.Handle.Id;
        _local = ev.Result.LocalParticipant.Handle.Id;
        foreach (var p in ev.Result.Participants)
        {
            _ffi.Drop(p.Participant.Handle.Id);
            foreach (var pub in p.Publications) _ffi.Drop(pub.Handle.Id);
        }
        // obrigatório: sem isto o livekit_ffi fecha a sala depois de alguns segundos
        _ffi.Request(new FfiRequest { ReadyForRoomEvent = new ReadyForRoomEventRequest { RoomHandle = _room } });
    }

    public async Task PublishAsync(int width, int height, ulong maxBitrate, double maxFps)
    {
        if (_room == 0) throw new InvalidOperationException("Conecte antes de publicar.");
        _width = width; _height = height;
        var src = _ffi.Request(new FfiRequest
        {
            NewVideoSource = new NewVideoSourceRequest
            {
                Type = VideoSourceType.VideoSourceEncoded,
                Resolution = new VideoSourceResolution { Width = (uint)width, Height = (uint)height },
                IsScreencast = true,
            }
        });
        _source = src.NewVideoSource.Source.Handle.Id;
        var trk = _ffi.Request(new FfiRequest { CreateVideoTrack = new CreateVideoTrackRequest { Name = "tela", SourceHandle = _source } });
        _track = trk.CreateVideoTrack.Track.Handle.Id;
        var (id, done) = _ffi.NewAsync(TimeSpan.FromSeconds(20));
        _ffi.Request(new FfiRequest
        {
            PublishTrack = new PublishTrackRequest
            {
                LocalParticipantHandle = _local, TrackHandle = _track, RequestAsyncId = id,
                Options = new TrackPublishOptions
                {
                    VideoCodec = VideoCodec.H264, Simulcast = false, Source = TrackSource.SourceScreenshare,
                    VideoEncoder = VideoEncoderBackend.EncoderBackendPreEncoded,
                    VideoEncoding = new VideoEncoding { MaxBitrate = maxBitrate, MaxFramerate = maxFps },
                }
            }
        });
        var ev = (await done).PublishTrack;
        if (ev.MessageCase == PublishTrackCallback.MessageOneofCase.Error) throw new InvalidOperationException("O LiveKit recusou a tela: " + ev.Error);
        _trackSid = ev.Publication.Info.Sid;
        _ffi.Drop(ev.Publication.Handle.Id);
    }

    /// <summary>Manda um quadro inteiro (Annex B). false = o LiveKit descartou (ex.: esperando quadro-chave).</summary>
    public bool Push(byte[] au, bool key, long timestampUs, int width = 0, int height = 0)
    {
        if (width > 0 && height > 0) { _width = width; _height = height; }   // v6.45: a captura reabriu com outra resolução
        if (_source == 0) return false;
        var pin = GCHandle.Alloc(au, GCHandleType.Pinned);
        try
        {
            var r = _ffi.Request(new FfiRequest
            {
                CaptureEncodedVideoFrame = new CaptureEncodedVideoFrameRequest
                {
                    SourceHandle = _source,
                    Buffer = new EncodedVideoBufferInfo { DataPtr = (ulong)pin.AddrOfPinnedObject().ToInt64(), DataLen = (ulong)au.Length },
                    Codec = VideoCodec.H264,
                    FrameType = key ? EncodedFrameType.EncodedFrameKey : EncodedFrameType.EncodedFrameDelta,
                    Width = (uint)_width, Height = (uint)_height, TimestampUs = timestampUs,
                }
            });
            return r.CaptureEncodedVideoFrame.Accepted;
        }
        finally { pin.Free(); }
    }

    /// <summary>O que o LiveKit pediu desde a última leitura.</summary>
    public Feedback TakeFeedback()
    {
        if (_source == 0) return default;
        var r = _ffi.Request(new FfiRequest { TakeEncodedVideoSourceFeedback = new TakeEncodedVideoSourceFeedbackRequest { SourceHandle = _source } }).TakeEncodedVideoSourceFeedback;
        return r.RateControl != null ? new Feedback(r.KeyframeRequested, r.RateControl.TargetBitrateBps, r.RateControl.FramerateFps) : new Feedback(r.KeyframeRequested, null, null);
    }

    public async Task DisconnectAsync()
    {
        if (_room == 0) return;
        try
        {
            if (Published)
            {
                var (uid, udone) = _ffi.NewAsync(TimeSpan.FromSeconds(5));
                _ffi.Request(new FfiRequest { UnpublishTrack = new UnpublishTrackRequest { LocalParticipantHandle = _local, TrackSid = _trackSid, StopOnUnpublish = true, RequestAsyncId = uid } });
                try { await udone; } catch { }
            }
            var (id, done) = _ffi.NewAsync(TimeSpan.FromSeconds(5));
            _ffi.Request(new FfiRequest { Disconnect = new DisconnectRequest { RoomHandle = _room, RequestAsyncId = id } });
            try { await done; } catch { }
        }
        catch { }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        _ffi.RoomEvent -= OnRoomEvent;
        _ffi.Drop(_track); _ffi.Drop(_source); _ffi.Drop(_local); _ffi.Drop(_room);
        _track = _source = _local = _room = 0; _trackSid = "";
    }
}
