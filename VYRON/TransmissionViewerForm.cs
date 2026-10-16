namespace Vyron;

public sealed class TransmissionViewerForm : Form
{
    public Panel Surface { get; } = new() { Dock=DockStyle.Fill, BackColor=Color.Black };
    private readonly ModernButton btnAudio = new("Silenciar áudio") { AutoSize=true, Margin=new Padding(0,0,8,0) };
    private readonly ModernButton btnVideo = new("Ocultar vídeo") { AutoSize=true, Margin=new Padding(0,0,8,0) };
    private readonly ModernButton btnFull = new("Tela cheia") { AutoSize=true, Margin=new Padding(0,0,8,0) };
    private readonly ModernButton btnExit = new("Sair da transmissão", ButtonKind.Danger) { AutoSize=true, Margin=new Padding(0,0,8,0) };
    private bool audioMuted, videoMuted, full;
    public event Action<bool>? AudioMuteChanged;
    /// <summary>v5.2: estado inicial do botão de som (sem avisar).</summary>
    public void SetAudioMuted(bool muted) { audioMuted = muted; btnAudio.Text = muted ? "Reativar áudio" : "Silenciar áudio"; btnAudio.Kind = muted ? ButtonKind.Danger : ButtonKind.Secondary; }
    public event Action<bool>? VideoMuteChanged;

    public TransmissionViewerForm(string userId, bool screenShare)
    {
        Text=$"{(screenShare?"Compartilhamento":"Vídeo")} • {userId}"; Width=1000;Height=650;MinimumSize=new Size(640,420);
        BackColor=Color.Black;ForeColor=ModernTheme.TextNormal;Font=ModernTheme.F(10f);StartPosition=FormStartPosition.CenterParent;DarkWindow.Apply(this);
        var title=new Label{Text=screenShare?$"{userId} está compartilhando a tela":$"Câmera de {userId}",Dock=DockStyle.Top,Height=44,Padding=new Padding(16,0,0,0),TextAlign=ContentAlignment.MiddleLeft,Font=ModernTheme.Semibold(11f),ForeColor=ModernTheme.Text,BackColor=ModernTheme.Bg};
        var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=62,Padding=new Padding(16,12,16,12),BackColor=ModernTheme.UserBar,FlowDirection=FlowDirection.LeftToRight};
        bar.Controls.AddRange(new Control[]{btnAudio,btnVideo,btnFull,btnExit});Controls.Add(Surface);Controls.Add(bar);Controls.Add(title);
        btnAudio.Click+=(_,_)=>{audioMuted=!audioMuted;btnAudio.Text=audioMuted?"Reativar áudio":"Silenciar áudio";btnAudio.Kind=audioMuted?ButtonKind.Danger:ButtonKind.Secondary;AudioMuteChanged?.Invoke(audioMuted);};
        btnVideo.Click+=(_,_)=>{videoMuted=!videoMuted;btnVideo.Text=videoMuted?"Mostrar vídeo":"Ocultar vídeo";Surface.Visible=!videoMuted;VideoMuteChanged?.Invoke(videoMuted);};
        btnFull.Click+=(_,_)=>ToggleFull();btnExit.Click+=(_,_)=>Close();
    }
    private void ToggleFull(){full=!full;WindowState=full?FormWindowState.Maximized:FormWindowState.Normal;FormBorderStyle=full?FormBorderStyle.None:FormBorderStyle.Sizable;btnFull.Text=full?"Restaurar":"Tela cheia";}
}
