using System.IO;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v3.3 — Configurações locais do app (voz, push-to-talk, notificações e bandeja),
/// gravadas em %LocalAppData%\VYRON\settings.json.
/// </summary>
/// <remarks>v3.6: gravado em JSON — excluído da ofuscação.</remarks>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
internal sealed class AppSettings
{
    // ── voz e vídeo ────────────────────────────────────────────
    /// <summary>Id do microfone no TRTC ("" = padrão do Windows).</summary>
    public string MicDevice { get; set; } = "";
    /// <summary>Id do alto-falante/fone no TRTC ("" = padrão do Windows).</summary>
    public string SpeakerDevice { get; set; } = "";
    public int InputVolume { get; set; } = 100;     // 0–150
    public int OutputVolume { get; set; } = 100;    // 0–150
    /// <summary>v7.37: 1 = o volume de saída já está na barra nova (curva do ouvido).</summary>
    public int OutputVolumeCurve { get; set; }
    public bool PushToTalk { get; set; }
    /// <summary>Tecla do push-to-talk (System.Windows.Forms.Keys; aceita botões laterais do mouse).</summary>
    public int PushToTalkKey { get; set; } = (int)Keys.Oemtilde;
    public int PushToTalkReleaseMs { get; set; } = 200;
    public bool NoiseSuppression { get; set; } = true;
    public bool EchoCancellation { get; set; } = true;
    public bool AutoGain { get; set; } = true;
    /// <summary>v5.0: supressão de ruído com IA (RNNoise) nas salas do servidor próprio e nas DMs.</summary>
    public bool AiNoiseSuppression { get; set; } = true;
    // v4.2: corte de sons de fundo (como a "sensibilidade de entrada" do Discord): o microfone só transmite
    // quando o som passa do limite — o que toca no PC e vaza pelo alto-falante não vai para a chamada enquanto você está calado
    public bool NoiseGate { get; set; } = true;
    public bool NoiseGateAuto { get; set; } = true;
    public int NoiseGateDb { get; set; } = -50;      // -100 (tudo passa) a 0
    /// <summary>v4.2: ao compartilhar a tela, enviar também o som do computador (sem as vozes da chamada).</summary>
    public bool ShareScreenAudio { get; set; } = true;
    /// <summary>v5.6: qualidade do compartilhamento de tela (540p30, 720p15, 720p30, 1080p15, 1080p30; v6.9: 720p60, 1080p60).</summary>
    public string ScreenQuality { get; set; } = Vyron.ScreenQuality.DefaultId;
    /// <summary>v5.6: enviar relatórios de erro para o servidor VYRON (sem conteúdo de mensagens).</summary>
    public bool SendErrorReports { get; set; } = true;

    // ── notificações ───────────────────────────────────────────
    public bool DesktopNotifications { get; set; } = true;
    public bool NotificationSound { get; set; } = true;
    public bool TaskbarFlash { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    /// <summary>v7.42: abrir junto com o Windows, direto na bandeja (para tocar nas chamadas).</summary>
    public bool StartWithWindows { get; set; } = true;
    public bool TrayStartHintShown { get; set; }
    /// <summary>v5.1: mostrar para os outros o jogo que você está jogando.</summary>
    public bool ShowGameActivity { get; set; } = true;
    /// <summary>v5.3: som quando alguém entra ou sai da sua sala de voz (e quando você conecta/desconecta).</summary>
    public bool VoiceRoomSounds { get; set; } = true;
    // v7.37: som dos outros programas durante as chamadas
    /// <summary>"Abaixar os outros sons quando alguém falar" (do VYRON; desligado por padrão) e quanto abaixar (10–95%).</summary>
    public bool DuckOthers { get; set; }
    public bool ReduceMotion { get; set; }   // v7.91: Aparência → Reduzir animações
    /// <summary>v7.92: som das salas pelo motor nativo (Rust) — a página da sala só desenha. Ligado por padrão (sem o motor ao
    /// lado do app, nada muda). Câmera ou tela pelo navegador numa sala: volta sozinho para a voz pela página naquela sala.</summary>
    public bool NativeVoiceRooms { get; set; } = true;
    public int DuckOthersPct { get; set; } = 60;
    /// <summary>O que estava na opção "Comunicações" do Windows antes de o VYRON desligar (-1 = não mexeu).</summary>
    public int WindowsDuckingBefore { get; set; } = -1;
    public DateTime? WindowsDuckingWrittenUtc { get; set; }   // v7.93: quando o VYRON gravou a opção do Windows (o Windows pode só reler depois de reiniciar)
    /// <summary>Já avisou (uma vez) que o Windows abaixa os outros sons nas chamadas.</summary>
    public bool DuckingAsked { get; set; }
    /// <summary>v7.37: tirar do microfone o som do PC que vaza (jogo, música, vídeo) usando o som do PC como referência.</summary>
    public bool PcEchoCancel { get; set; } = true;
    /// <summary>v7.37: supressão de ruído "forte" (DeepFilterNet) em vez da leve (RNNoise), quando o arquivo dela estiver instalado.</summary>
    public bool StrongNoiseSuppression { get; set; }
    /// <summary>v5.5: suas mensagens somem sozinhas depois de X minutos (0 = nunca; 60 = 1 hora; 1440 = 1 dia; 10080 = 1 semana).</summary>
    public int ExpireChannelMinutes { get; set; }
    public int ExpireDmMinutes { get; set; }
    /// <summary>v5.2: chamadas de DM sempre pelo servidor (seu IP nunca aparece para o outro lado). Para quem não é amigo isso já é automático.</summary>
    public bool HideIpAlways { get; set; }
    public bool TrayHintShown { get; set; }

    // ── v3.9: aparência ────────────────────────────────────────
    /// <summary>Tema VYRON: red (padrão), blue, purple, cyan, green, gold.</summary>
    public string Theme { get; set; } = "abismo";   // v7.03: Mergulho Cósmico é o padrão
    /// <summary>v7.03: 703 = já passou pela troca do padrão para o tema Abismo.</summary>
    public int ThemeVersion { get; set; }
    /// <summary>v6.44: último codificador escolhido no laboratório da tela nativa.</summary>
    public string NativeLabEncoder { get; set; } = "";
    /// <summary>v6.55: como transmitir a tela na sala de voz: "" / "native" = tela nativa (placa de vídeo), "browser" = navegador interno.</summary>
    public string ScreenEngine { get; set; } = "";
    /// <summary>v6.56: mostrar o cursor do mouse na transmissão da tela.</summary>
    public bool ScreenShowCursor { get; set; } = true;
    /// <summary>v6.60 (Windows 10): transmitir janela recortada da tela inteira, sem a borda amarela.</summary>
    public bool ScreenWindowCrop { get; set; }
    /// <summary>v7.17: transmitir sempre mais leve (720p, 30 quadros/s) — além da detecção automática do PC fraco.</summary>
    public bool ScreenLight { get; set; }
    /// <summary>v7.17: economizar com o VYRON minimizado ou atrás de um jogo (a voz não muda).</summary>
    public bool BackgroundSaver { get; set; } = true;
    /// <summary>v6.1: visual Premium em uso (JSON do servidor; null = nenhum). Aplicado ao abrir o app.</summary>
    public string? PremiumTheme { get; set; }

    // ── persistência ───────────────────────────────────────────
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static AppSettings? _current;

    public static string FilePath => Path.Combine(AppPaths.LocalAppData, "VYRON", "settings.json");

    public static AppSettings Current => _current ??= Load();

    /// <summary>Disparado depois de salvar (a sala de voz reaplica dispositivos e push-to-talk).</summary>
    public static event Action? Changed;

    static AppSettings Load()
    {
        try
        {
            // v4.0: a pasta mudou de TRTCChat para VYRON — traz as configurações antigas na primeira vez
            var old = Path.Combine(AppPaths.LocalAppData, "TRTCChat", "settings.json");
            if (!File.Exists(FilePath) && File.Exists(old))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(old, FilePath);
            }
        }
        catch { }
        try
        {
            if (File.Exists(FilePath))
                return Normalize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings());
        }
        catch { /* arquivo corrompido: volta ao padrão */ }
        return new AppSettings();
    }

    static AppSettings Normalize(AppSettings s)
    {
        s.MicDevice ??= ""; s.SpeakerDevice ??= "";
        if (s.ThemeVersion < 703) { if (s.Theme is null or "" or "red") s.Theme = "abismo"; s.ThemeVersion = 703; }   // v7.03: o padrão antigo (vermelho) vira o Abismo; quem quiser escolhe "Clássico"
        s.Theme = ModernTheme.ThemeOf(s.Theme).Id;
        s.ScreenQuality = Vyron.ScreenQuality.Normalize(s.ScreenQuality);
        s.InputVolume = Math.Clamp(s.InputVolume, 0, 150);
        s.OutputVolume = Math.Clamp(s.OutputVolume, 0, 150);
        if (s.OutputVolumeCurve == 0) { s.OutputVolume = VolumeCurve.FromOldLinear(s.OutputVolume); s.OutputVolumeCurve = 1; }   // v7.37: mesmo som na barra nova
        s.PushToTalkReleaseMs = Math.Clamp(s.PushToTalkReleaseMs, 0, 2000);
        s.NoiseGateDb = Math.Clamp(s.NoiseGateDb, -100, 0);
        if (s.PushToTalkKey <= 0) s.PushToTalkKey = (int)Keys.Oemtilde;
        if (s.ExpireChannelMinutes is not (0 or 60 or 1440 or 10080)) s.ExpireChannelMinutes = 0;
        if (s.ExpireDmMinutes is not (0 or 60 or 1440 or 10080)) s.ExpireDmMinutes = 0;
        return s;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public static void Save(AppSettings s)
    {
        _current = Normalize(s);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_current, Json));
        }
        catch { /* sem permissão de escrita: mantém só na memória */ }
        Changed?.Invoke();
    }

    /// <summary>Nome amigável da tecla (inclui botões do mouse).</summary>
    public static string KeyName(int key) => (Keys)key switch
    {
        Keys.XButton1 => "Botão lateral 4 do mouse",
        Keys.XButton2 => "Botão lateral 5 do mouse",
        Keys.MButton => "Botão do meio do mouse",
        Keys.Oemtilde => "' (aspas / til)",
        Keys.Space => "Espaço",
        Keys.CapsLock => "Caps Lock",
        Keys.ControlKey or Keys.LControlKey => "Ctrl esquerdo",
        Keys.RControlKey => "Ctrl direito",
        Keys.ShiftKey or Keys.LShiftKey => "Shift esquerdo",
        Keys.RShiftKey => "Shift direito",
        Keys.Menu or Keys.LMenu => "Alt esquerdo",
        Keys.RMenu => "Alt direito (AltGr)",
        var k => k.ToString()
    };
}
