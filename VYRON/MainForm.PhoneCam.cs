using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using trtc;

namespace Vyron;

/// <summary>
/// v6.31 — Celular como câmera na sala do Tencent. O SDK do Tencent só pega a câmera do PC, então a imagem do celular
/// chega por WebRTC numa página (Web/phonecam.html) dentro da sua telinha da sala; a página entrega cada quadro em I420
/// numa memória compartilhada e aqui ele vai para o Tencent pela captura personalizada (enableCustomVideoCapture).
/// </summary>
public sealed partial class MainForm
{
    const string PhoneHost = "phonecam.vyron.example";
    const int PhoneW = 1280, PhoneH = 720, PhoneFrameBytes = PhoneW * PhoneH * 3 / 2;
    WebView2? _phoneWeb;
    CoreWebView2SharedBuffer? _phoneBuf;
    bool _phoneCam, _phoneReady, _phoneIniting;
    readonly Queue<string> _phonePending = new();

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr count);

    string? IPhoneCamTarget.PhoneCamCheck()
    {
        if (_trtc == null || !_inRoom || _localTile == null) return "Entre numa sala de voz primeiro.";
        if (BlockMedia) return "Na sala Ausente não dá para ligar a câmera.";
        if (!_phoneCam && PlanBlocks("camera")) return "";
        return null;
    }

    void IPhoneCamTarget.PhoneCamPost(object message)
    {
        var json = JsonSerializer.Serialize(message);
        UI(() =>
        {
            if (_phoneReady && _phoneWeb?.CoreWebView2 != null) { try { _phoneWeb.CoreWebView2.PostWebMessageAsJson(json); } catch { } }
            else { _phonePending.Enqueue(json); _ = EnsurePhoneWebAsync(); }
        });
    }

    static string PhoneDir()
    {
        var dir = MessageView.WebDir();
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("phonecam.html")
            ?? throw new InvalidOperationException("Recurso phonecam.html não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var html = MessageView.WithPhoneCam(r.ReadToEnd());
        var path = Path.Combine(dir, "phonecam.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { }
        return dir;
    }

    async Task EnsurePhoneWebAsync()
    {
        if (_phoneWeb != null || _phoneIniting || _localTile == null) return;
        _phoneIniting = true;
        try
        {
            var web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black, Visible = false };
            _localTile.Surface.Controls.Add(web);
            _phoneWeb = web;
            var env = await MessageView.SharedEnvironment();
            await web.EnsureCoreWebView2Async(env);
            if (IsDisposed || web.IsDisposed) return;
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping(PhoneHost, PhoneDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.PermissionRequested += (_, e) => { e.State = e.PermissionKind == CoreWebView2PermissionKind.Autoplay ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; e.Handled = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith($"https://{PhoneHost}/", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank") e.Cancel = true; };
            core.WebMessageReceived += OnPhoneWebMessage;
            core.Navigate($"https://{PhoneHost}/phonecam.html");
        }
        catch (Exception ex)
        {
            Log("Câmera do celular: " + ex.Message);
            ErrorReporter.Capture("erro", "sala:celular", ex);
            ClosePhoneWeb();
        }
        finally { _phoneIniting = false; }
    }

    void OnPhoneWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? d;
        try { d = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        var core = _phoneWeb?.CoreWebView2;
        if (core == null || d == null) return;
        switch ((string?)d["type"])
        {
            case "ready":
                try
                {
                    _phoneBuf?.Dispose();
                    _phoneBuf = core.Environment.CreateSharedBuffer((ulong)PhoneFrameBytes);
                    core.PostSharedBufferToScript(_phoneBuf, CoreWebView2SharedBufferAccess.ReadWrite, "{\"type\":\"frameBuf\"}");
                }
                catch (Exception ex) { Log("Câmera do celular: memória compartilhada indisponível (" + ex.Message + ")."); }
                _phoneReady = true;
                while (_phonePending.Count > 0) { try { core.PostWebMessageAsJson(_phonePending.Dequeue()); } catch { } }
                break;
            case "phoneAnswer": case "phoneState": PhoneCamDialog.FromPage(this, d); break;
            case "phoneTrack": if ((bool?)d["on"] == true) StartPhoneVideo(); else StopPhoneVideo(); break;
            case "frame": SendPhoneFrame(); try { core.PostWebMessageAsJson("{\"type\":\"frameAck\"}"); } catch { } break;
            case "log": ErrorReporter.Crumb("sala", "celular: " + (string?)d["text"]); break;
        }
    }

    void StartPhoneVideo()
    {
        if (_trtc == null || !_inRoom || _localTile == null || _phoneWeb == null) return;
        if (_cameraOn && !_phoneCam) _trtc.stopLocalPreview();   // a câmera do PC sai; entra a do celular
        try { _trtc.enableCustomVideoCapture(TRTCVideoStreamType.TRTCVideoStreamTypeBig, true); }
        catch (Exception ex) { Log("Câmera do celular: " + ex.Message); return; }
        _phoneCam = true; _cameraOn = true;
        _localTile.VideoOn = true; _phoneWeb.Visible = true; _phoneWeb.BringToFront();
        btnCam.Active = true; btnCam.Enabled = true; btnCam.SetTooltip("Desligar a câmera do celular");
        Log("Câmera do celular ligada.");
        MediaStateChanged?.Invoke(_cameraOn, _screenOn);
    }

    void StopPhoneVideo()
    {
        if (!_phoneCam) return;
        _phoneCam = false;
        try { _trtc?.enableCustomVideoCapture(TRTCVideoStreamType.TRTCVideoStreamTypeBig, false); } catch { }
        if (_phoneWeb != null) _phoneWeb.Visible = false;
        _cameraOn = false;
        if (_localTile != null) _localTile.VideoOn = false;
        btnCam.Active = false; btnCam.SetTooltip("Ligar câmera");
        SetControls(_inRoom);
        Log("Câmera do celular desligada.");
        MediaStateChanged?.Invoke(_cameraOn, _screenOn);
    }

    void SendPhoneFrame()
    {
        if (!_phoneCam || _trtc == null || _phoneBuf == null) return;
        IntPtr p = IntPtr.Zero;
        try
        {
            p = Marshal.AllocHGlobal(PhoneFrameBytes);
            CopyMemory(p, _phoneBuf.Buffer, (UIntPtr)PhoneFrameBytes);
            var f = new TRTCVideoFrame
            {
                videoFormat = TRTCVideoPixelFormat.TRTCVideoPixelFormat_I420,
                bufferType = TRTCVideoBufferType.TRTCVideoBufferType_Buffer,
                data = p, length = PhoneFrameBytes, width = PhoneW, height = PhoneH,
                timestamp = 0, rotation = TRTCVideoRotation.TRTCVideoRotation0,
            };
            p = IntPtr.Zero;   // o SDK libera a memória depois de copiar o quadro
            _trtc.sendCustomVideoData(TRTCVideoStreamType.TRTCVideoStreamTypeBig, f);
        }
        catch (Exception ex) { ErrorReporter.Crumb("sala", "celular: quadro " + ex.Message); }
        finally { if (p != IntPtr.Zero) Marshal.FreeHGlobal(p); }
    }

    /// <summary>Clicou na câmera com o celular ligado: desliga o celular.</summary>
    bool StopPhoneIfOn()
    {
        if (!_phoneCam && !PhoneCamDialog.ActiveFor(this)) return false;
        PhoneCamDialog.StopFor(this);
        StopPhoneVideo();
        return _phoneCam == false;
    }

    /// <summary>Saiu da sala: desliga tudo do celular.</summary>
    void ClosePhone()
    {
        PhoneCamDialog.TargetGone(this);
        StopPhoneVideo();
        ClosePhoneWeb();
    }

    void ClosePhoneWeb()
    {
        _phoneReady = false; _phonePending.Clear();
        try { _phoneBuf?.Dispose(); } catch { }
        _phoneBuf = null;
        var w = _phoneWeb; _phoneWeb = null;
        if (w != null) { try { w.Parent?.Controls.Remove(w); w.Dispose(); } catch { } }
    }
}
