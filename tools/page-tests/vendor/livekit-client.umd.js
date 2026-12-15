// mock mínimo do livekit-client para testar room.html
(function () {
  const M = window.__mock = window.__mock || { mode: "ok", opts: null, rooms: [] };
  class Emitter { constructor() { this.h = {}; } on(e, f) { (this.h[e] = this.h[e] || []).push(f); return this; } emit(e, ...a) { (this.h[e] || []).forEach(f => f(...a)); } }
  const RoomEvent = { ParticipantConnected: "pc", ParticipantDisconnected: "pd", TrackSubscribed: "ts", TrackUnsubscribed: "tu", TrackMuted: "tm", TrackUnmuted: "tun",
    ActiveSpeakersChanged: "as", ConnectionQualityChanged: "cq", Reconnecting: "rc", SignalReconnecting: "src", Reconnected: "rd", MediaDevicesError: "mde",
    ParticipantPermissionsChanged: "ppc", Disconnected: "disc", TrackPublished: "tp", TrackUnpublished: "tup" };
  class Room extends Emitter {
    constructor(o) { super(); this.o = o; this.remoteParticipants = new Map(); this.localParticipant = { identity: "me", permissions: null, publishTrack: async t => ({ track: { isMuted: false, mute: async () => {}, unmute: async () => {} } }) }; M.rooms.push(this); }
    async connect(url, token, opts) {
      M.opts = opts;
      if (M.mode === "fail") { this.emit("disc", 1); throw new Error("could not establish pc connection"); }
      await new Promise(r => setTimeout(r, 50));
    }
    async startAudio() {}
    async switchActiveDevice() {}
    disconnect() { this.emit("disc", 1); return Promise.resolve(); }
  }
  window.LivekitClient = { Room, RoomEvent, Track: { Source: { Microphone: "microphone", Camera: "camera", ScreenShare: "screen_share", ScreenShareAudio: "screen_share_audio" } }, ConnectionQuality: { Poor: "poor", Lost: "lost" },
    DisconnectReason: { PARTICIPANT_REMOVED: 4, CLIENT_INITIATED: 1 } };
})();
