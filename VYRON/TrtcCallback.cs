using trtc;

namespace Vyron;

/// <remarks>v3.6: implementa a interface do SDK do TRTC — excluída da ofuscação.</remarks>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
internal sealed class TrtcCallback : ITRTCCloudCallback
{
    /// <summary>v3.8: um callback só para o app inteiro; os eventos vão para a sala ativa (TrtcEngine).</summary>
    private static MainForm? f => TrtcEngine.Active;
    /// <summary>v3.3: volume do teste de microfone (0–100), vindo de uma thread do SDK.</summary>
    public static event Action<int>? MicTestVolume;
    public void onError(TXLiteAVError errCode, string errMsg, IntPtr arg)
    {
        ErrorReporter.Report("trtc", $"{errCode} ({(int)errCode}): {errMsg}", kind: "TRTC");   // v5.6: vai para os relatórios de erro
        f?.SdkError(errCode.ToString(), errMsg);
    }
    public void onWarning(TXLiteAVWarning warningCode, string warningMsg, IntPtr arg) => f?.Log($"Aviso {warningCode}: {warningMsg}");
    public void onEnterRoom(int result)
    {
        if (result < 0) ErrorReporter.Report("trtc", $"Não entrou na sala do Tencent (código {result})", kind: "TRTC");
        else ErrorReporter.Crumb("trtc", $"entrou na sala em {result} ms");
        TrtcEngine.OnEnterRoom(result); f?.RoomEntered(result);
    }
    public void onExitRoom(int reason) { ErrorReporter.Crumb("trtc", $"saiu da sala (motivo {reason})"); var room = f; if (TrtcEngine.OnExitRoom()) room?.RoomExited(reason); }
    public void onRemoteUserEnterRoom(string userId) => f?.RemoteUserEntered(userId);
    public void onRemoteUserLeaveRoom(string userId, int reason) => f?.RemoteUserLeft(userId, reason);
    public void onUserVideoAvailable(string userId, bool available) => f?.RemoteVideoChanged(userId, available, false);
    public void onUserSubStreamAvailable(string userId, bool available) => f?.RemoteVideoChanged(userId, available, true);
    public void onUserAudioAvailable(string userId, bool available) => f?.RemoteAudioChanged(userId, available);
    public void onConnectionLost() { ErrorReporter.Crumb("trtc", "conexão perdida"); f?.SetConnection("Conexão perdida"); }
    public void onTryToReconnect() { ErrorReporter.Crumb("trtc", "reconectando"); f?.SetConnection("Reconectando..."); }
    public void onConnectionRecovery() { ErrorReporter.Crumb("trtc", "conexão recuperada"); f?.SetConnection("Conectado"); }
    public void onCameraDidReady() => f?.Log("Câmera pronta.");
    public void onMicDidReady() => f?.Log("Microfone pronto.");
    public void onSwitchRole(TXLiteAVError errCode, string errMsg) => f?.Log($"Troca de papel: {errCode} {errMsg}");
    public void onSwitchRoom(TXLiteAVError errCode, string errMsg) { }
    public void onConnectOtherRoom(string userId, TXLiteAVError errCode, string errMsg) { }
    public void onDisconnectOtherRoom(TXLiteAVError errCode, string errMsg) { }
    public void onFirstVideoFrame(string userId, TRTCVideoStreamType streamType, int width, int height) { }
    public void onFirstAudioFrame(string userId) { }
    public void onSendFirstLocalVideoFrame(TRTCVideoStreamType streamType) { }
    public void onSendFirstLocalAudioFrame() { }
    public void onNetworkQuality(TRTCQualityInfo localQuality, TRTCQualityInfo[] remoteQuality, uint remoteQualityCount) { }
    public void onStatistics(TRTCStatistics statis) => f?.Statistics(statis);   // v6.20: o que chega/sai de cada tela
    public void onSpeedTestResult(TRTCSpeedTestResult result) { }
    public void onAudioRouteChanged(TRTCAudioRoute newRoute, TRTCAudioRoute oldRoute) { }
    public void onUserVoiceVolume(TRTCVolumeInfo[] userVolumes, uint userVolumesCount, uint totalVolume) { if (userVolumes != null) f?.VoiceVolumes(userVolumes, userVolumesCount); }
    public void onDeviceChange(string deviceId, TRTCDeviceType type, TRTCDeviceState state) { }
    public void onAudioDeviceCaptureVolumeChanged(int volume, bool muted) { }
    public void onAudioDevicePlayoutVolumeChanged(int volume, bool muted) { }
    public void onTestMicVolume(int volume) => MicTestVolume?.Invoke(volume);
    public void onTestSpeakerVolume(int volume) { }
    public void onRecvCustomCmdMsg(string userId, int cmdID, int seq, byte[] message, int messageSize) { }
    public void onMissCustomCmdMsg(string userId, int cmdID, int errCode, int missed) { }
    public void onRecvSEIMsg(string userId, byte[] message, uint msgSize) { }
    public void onStartPublishing(int errCode, string errMsg) { }
    public void onStopPublishing(int errCode, string errMsg) { }
    public void onSetMixTranscodingConfig(int errCode, string errMsg) { }
    public void onStartPublishMediaStream(string taskID, int code, string message, string extraInfo) { }
    public void onUpdatePublishMediaStream(string taskID, int code, string message, string extraInfo) { }
    public void onStopPublishMediaStream(string taskID, int code, string message, string extraInfo) { }
    public void onCdnStreamStateChanged(string cdnURL, int status, int code, string message, string extraInfo) { }
    public void onScreenCaptureStarted() => f?.Log("Compartilhamento de tela iniciado.");
    public void onScreenCapturePaused(int reason) { }
    public void onScreenCaptureResumed(int reason) { }
    public void onScreenCaptureStoped(int reason) => f?.LocalScreenCaptureStopped(reason);   // v3.8: janela fechada, etc.
    public void onSnapshotComplete(string userId, TRTCVideoStreamType type, byte[] data, uint length, uint width, uint height, TRTCVideoPixelFormat format) { }
    public void onRenderVideoFrame(string userId, TRTCVideoStreamType streamType, TRTCVideoFrame frame) { }
    public void onGLContextCreated() { }
    public void onGLContextDestroy() { }
    public void onCapturedRawAudioFrame(TRTCAudioFrame frame) { }
    public void onLocalProcessedAudioFrame(TRTCAudioFrame frame) { }
    public void onPlayAudioFrame(TRTCAudioFrame frame, string userId) { }
    public void onMixedPlayAudioFrame(TRTCAudioFrame frame) { }
    public void onLog(string log, TRTCLogLevel level, string module) { }
}
