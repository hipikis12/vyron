using System.IO;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Lê um fluxo H.264 "Annex B" (o que o FFmpeg/codificador da placa entrega) e devolve um quadro inteiro por vez
/// ("access unit"), que é o que o LiveKit pede no vídeo pré-codificado. Um quadro novo começa num AUD, SPS, PPS ou SEI,
/// ou numa fatia com first_mb_in_slice = 0 — sempre que o quadro atual já tem uma fatia (NAL 1 ou 5).
/// Também lê largura/altura do SPS (com o recorte).
/// </summary>
internal sealed class H264Stream
{
    byte[] _buf = new byte[1 << 20];
    int _len;          // bytes guardados
    int _auStart = -1; // início do quadro atual
    int _scan;         // até onde já procurou início de NAL
    bool _hasVcl, _hasIdr;
    long _total;

    public readonly record struct AccessUnit(byte[] Data, bool Key);

    /// <summary>Total de bytes de vídeo recebidos.</summary>
    public long Total => _total;

    /// <summary>Junta mais bytes e devolve os quadros que ficaram completos.</summary>
    public List<AccessUnit> Feed(ReadOnlySpan<byte> data)
    {
        _total += data.Length;
        if (_len + data.Length > _buf.Length)
        {
            Compact();
            if (_len + data.Length > _buf.Length)
            {
                if (_len + data.Length > 64 << 20) throw new InvalidDataException("Quadro de vídeo grande demais (mais de 64 MB).");
                Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + data.Length));
            }
        }
        data.CopyTo(_buf.AsSpan(_len));
        _len += data.Length;
        return Scan(false);
    }

    /// <summary>Fim do fluxo: devolve o último quadro.</summary>
    public List<AccessUnit> Flush() => Scan(true);

    List<AccessUnit> Scan(bool end)
    {
        var outList = new List<AccessUnit>();
        int i = _scan;
        // precisa de 3 bytes do início + 2 do cabeçalho (tipo + primeiro byte da fatia)
        while (i + 5 <= _len)
        {
            if (_buf[i] != 0 || _buf[i + 1] != 0 || _buf[i + 2] != 1) { i++; continue; }
            int start = i > 0 && _buf[i - 1] == 0 && (_auStart < 0 || i - 1 >= _auStart) ? i - 1 : i;   // início de 4 bytes (00 00 00 01)
            int p = i + 3;
            int type = _buf[p] & 0x1F;
            bool vcl = type is 1 or 5;
            bool firstMb0 = vcl && (_buf[p + 1] & 0x80) != 0;
            if (_auStart < 0) _auStart = start;
            else if (_hasVcl && (type is 6 or 7 or 8 or 9 || firstMb0))
            {
                outList.Add(new AccessUnit(_buf.AsSpan(_auStart, start - _auStart).ToArray(), _hasIdr));
                _auStart = start; _hasVcl = false; _hasIdr = false;
            }
            if (vcl) _hasVcl = true;
            if (type == 5) _hasIdr = true;
            i = p + 1;
        }
        _scan = i;
        if (end && _auStart >= 0 && _hasVcl)
        {
            outList.Add(new AccessUnit(_buf.AsSpan(_auStart, _len - _auStart).ToArray(), _hasIdr));
            _auStart = -1; _hasVcl = false; _hasIdr = false; _len = 0; _scan = 0;
        }
        return outList;
    }

    void Compact()
    {
        int keep = _auStart >= 0 ? _auStart : Math.Max(0, _scan - 3);
        if (keep <= 0) return;
        Buffer.BlockCopy(_buf, keep, _buf, 0, _len - keep);
        _len -= keep; _scan -= keep;
        if (_auStart >= 0) _auStart -= keep;
    }

    /// <summary>
    /// v6.45 — Guarda o último SPS/PPS e coloca de novo antes de toda imagem completa (IDR) que vier sem eles.
    /// O AMF só manda SPS/PPS no começo; sem eles, quem entra depois não consegue começar a mostrar o vídeo.
    /// Fica logo depois do AUD (o AUD precisa ser o primeiro do quadro).
    /// </summary>
    internal sealed class ParameterSets
    {
        byte[]? _sps, _pps;
        static readonly byte[] Start = { 0, 0, 0, 1 };

        public AccessUnit Fix(AccessUnit au)
        {
            var nals = Nals(au.Data);
            bool hasSps = false, hasPps = false;
            foreach (var (s, p, e) in nals)
            {
                int t = au.Data[p] & 0x1F;
                if (t == 7) { hasSps = true; _sps = au.Data.AsSpan(p, Trim(au.Data, p, e) - p).ToArray(); }
                else if (t == 8) { hasPps = true; _pps = au.Data.AsSpan(p, Trim(au.Data, p, e) - p).ToArray(); }
            }
            if (!au.Key || (hasSps && hasPps) || _sps == null || _pps == null) return au;
            int at = nals.Count > 0 && (au.Data[nals[0].P] & 0x1F) == 9 ? nals[0].E : 0;   // depois do AUD
            var o = new byte[au.Data.Length + (hasSps ? 0 : 4 + _sps.Length) + (hasPps ? 0 : 4 + _pps.Length)];
            int w = 0;
            Buffer.BlockCopy(au.Data, 0, o, 0, at); w = at;
            if (!hasSps) { Start.CopyTo(o, w); w += 4; _sps.CopyTo(o, w); w += _sps.Length; }
            if (!hasPps) { Start.CopyTo(o, w); w += 4; _pps.CopyTo(o, w); w += _pps.Length; }
            Buffer.BlockCopy(au.Data, at, o, w, au.Data.Length - at);
            return new AccessUnit(o, true);
        }

        // sem os zeros que sobram no fim de uma NAL (fazem parte do início de código seguinte)
        static int Trim(byte[] b, int p, int e) { while (e > p + 1 && b[e - 1] == 0) e--; return e; }
    }

    /// <summary>NALs de um quadro: (início do código, início da NAL, fim).</summary>
    public static List<(int S, int P, int E)> Nals(byte[] b)
    {
        var starts = new List<(int, int)>();
        for (int i = 0; i + 3 <= b.Length;)
        {
            if (b[i] == 0 && b[i + 1] == 0 && b[i + 2] == 1) { starts.Add((i > 0 && b[i - 1] == 0 ? i - 1 : i, i + 3)); i += 3; }
            else i++;
        }
        var list = new List<(int, int, int)>(starts.Count);
        for (int k = 0; k < starts.Count; k++) list.Add((starts[k].Item1, starts[k].Item2, k + 1 < starts.Count ? starts[k + 1].Item1 : b.Length));
        return list;
    }

    // ── SPS ─────────────────────────────────────────────────
    /// <summary>Largura e altura do vídeo, lidas do SPS do quadro (null se o quadro não tem SPS).</summary>
    public static (int Width, int Height)? SizeOf(byte[] au)
    {
        for (int i = 0; i + 4 < au.Length; i++)
        {
            if (au[i] != 0 || au[i + 1] != 0 || au[i + 2] != 1) continue;
            int p = i + 3;
            if ((au[p] & 0x1F) != 7) { i = p; continue; }
            int e = p + 1;
            while (e + 2 < au.Length && !(au[e] == 0 && au[e + 1] == 0 && (au[e + 2] == 1 || (au[e + 2] == 0 && e + 3 < au.Length && au[e + 3] == 1)))) e++;
            if (e + 2 >= au.Length) e = au.Length;
            try { return ParseSps(Unescape(au.AsSpan(p + 1, e - p - 1))); } catch { return null; }
        }
        return null;
    }

    static byte[] Unescape(ReadOnlySpan<byte> b)
    {
        var o = new List<byte>(b.Length); int z = 0;
        foreach (var x in b)
        {
            if (z >= 2 && x == 3) { z = 0; continue; }
            o.Add(x); z = x == 0 ? z + 1 : 0;
        }
        return o.ToArray();
    }

    sealed class Bits(byte[] b)
    {
        int _i;
        public int U(int n) { int v = 0; for (int k = 0; k < n; k++) { v = (v << 1) | ((b[_i >> 3] >> (7 - (_i & 7))) & 1); _i++; } return v; }
        public int Ue() { int z = 0; while (U(1) == 0) { if (++z > 31) throw new InvalidDataException(); } return (1 << z) - 1 + U(z); }
        public int Se() { int k = Ue(); return (k & 1) != 0 ? (k + 1) / 2 : -(k / 2); }
    }

    static (int, int) ParseSps(byte[] rbsp)
    {
        var r = new Bits(rbsp);
        int profile = r.U(8); r.U(16); r.Ue();
        int cf = 1;
        if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
        {
            cf = r.Ue();
            if (cf == 3) r.U(1);
            r.Ue(); r.Ue(); r.U(1);
            if (r.U(1) != 0)
                for (int k = 0; k < (cf != 3 ? 8 : 12); k++)
                    if (r.U(1) != 0)
                    {
                        int last = 8, next = 8;
                        for (int j = 0; j < (k < 6 ? 16 : 64); j++)
                        {
                            if (next != 0) next = (last + r.Se() + 256) % 256;
                            last = next != 0 ? next : last;
                        }
                    }
        }
        r.Ue();
        int poc = r.Ue();
        if (poc == 0) r.Ue();
        else if (poc == 1) { r.U(1); r.Se(); r.Se(); int n = r.Ue(); for (int k = 0; k < n; k++) r.Se(); }
        r.Ue(); r.U(1);
        int wmb = r.Ue() + 1, hmu = r.Ue() + 1;
        int frameMbsOnly = r.U(1);
        if (frameMbsOnly == 0) r.U(1);
        r.U(1);
        int w = wmb * 16, h = hmu * 16 * (2 - frameMbsOnly);
        if (r.U(1) != 0)
        {
            int cl = r.Ue(), cr = r.Ue(), ct = r.Ue(), cb = r.Ue();
            int sx, sy;
            if (cf == 0) { sx = 1; sy = 2 - frameMbsOnly; }
            else { sx = cf == 3 ? 1 : 2; sy = (cf == 1 ? 2 : 1) * (2 - frameMbsOnly); }
            w -= (cl + cr) * sx; h -= (ct + cb) * sy;
        }
        return (w, h);
    }
}
