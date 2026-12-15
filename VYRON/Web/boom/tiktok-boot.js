/* Edição TikTok: liga o modo antes do jogo carregar (o Estúdio do VYRON abre esta página por dentro). */
window.BOOM_TIKTOK_EDITION = true;
// música do jogo pela mistura do Estúdio (quando aberto dentro dele)
window.__VYRON_AUDIO_ROUTE = function (el) { try { var b = window.parent !== window ? window.parent.__vyBoomAudio : null; if (b && b.media) b.media(el); } catch (e) {} };
// Dentro do Estúdio o quadro do jogo fica escondido (1 pixel) e o Estúdio copia o desenho: a largura do desenho vem em ?w=
(function () {
  var w = Number(new URLSearchParams(location.search).get('w'));
  window.__vySetWidth = function (px) {
    px = Math.round(Number(px));
    if (!(px >= 320 && px <= 4096)) return false;
    document.documentElement.style.setProperty('--vy-w', px + 'px');
    document.documentElement.classList.add('vy-studio');
    window.dispatchEvent(new Event('resize'));
    return true;
  };
  if (w) {
    window.__vySetWidth(w);
    // O quadro escondido não recebe "requestAnimationFrame" do navegador: quem dá o ritmo é o Estúdio (a cada quadro
    // do vídeo ele chama __vyFrame). Quando o Estúdio atrasa, um relógio de reserva mantém ~30 passos por segundo.
    var queue = [], nextId = 1, last = 0;
    window.requestAnimationFrame = function (cb) { var id = nextId++; queue.push({ id: id, cb: cb }); return id; };
    window.cancelAnimationFrame = function (id) { queue = queue.filter(function (q) { return q.id !== id; }); };
    window.__vyFrame = function () {
      last = performance.now();
      var list = queue; queue = [];
      for (var i = 0; i < list.length; i++) { try { list[i].cb(last); } catch (e) { console.error(e); } }
    };
    setInterval(function () { if (performance.now() - last > 45) window.__vyFrame(); }, 33);
  }
})();
