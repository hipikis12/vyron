#!/usr/bin/env python3
"""v7.57 — R2/S3 de mentira para o teste do servidor: guarda objetos na memória e CONFERE a assinatura AWS V4 (implementação
independente da do servidor, em Python), tanto nos pedidos com cabeçalho quanto nos links assinados.
Uso: python3 fake_s3.py <porta> <bucket> <accessKey> <secretKey>     (GET /_state devolve as chaves guardadas)"""
import sys, hmac, hashlib, json, time, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
PORT, BUCKET, AK, SK = int(sys.argv[1]), sys.argv[2], sys.argv[3], sys.argv[4]
OBJ = {}   # chave -> (bytes, contentType, tempo)
MP = {}    # uploadId -> {"key", "ct", "parts": {n: bytes}}   (envio em partes)
import re, uuid
def h(k, d): return hmac.new(k, d.encode(), hashlib.sha256).digest()
def enc(s, slash=False): return urllib.parse.quote(s, safe="-_.~/" if slash else "-_.~")
def skey(date): return h(h(h(h(("AWS4" + SK).encode(), date), "auto"), "s3"), "aws4_request")
def sign(method, path, query, headers, signed, payload, amz):
    cq = "&".join(f"{enc(k)}={enc(v)}" for k, v in sorted(query))
    ch = "".join(f"{n}:{headers[n]}\n" for n in signed.split(";"))
    canon = f"{method}\n{path}\n{cq}\n{ch}\n{signed}\n{payload}"
    scope = amz[:8] + "/auto/s3/aws4_request"
    sts = f"AWS4-HMAC-SHA256\n{amz}\n{scope}\n{hashlib.sha256(canon.encode()).hexdigest()}"
    return hmac.new(skey(amz[:8]), sts.encode(), hashlib.sha256).hexdigest()
class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def reply(self, code, body=b"", headers=None):
        self.send_response(code); self.send_header("Content-Length", str(len(body)))
        for k, v in (headers or {}).items(): self.send_header(k, v)
        self.end_headers()
        if self.command != "HEAD": self.wfile.write(body)
    def ok_sig(self):
        u = urllib.parse.urlsplit(self.path); raw = u.path; q = urllib.parse.parse_qsl(u.query, keep_blank_values=True)
        host = self.headers["Host"]; qd = dict(q)
        if "X-Amz-Signature" in qd:   # link assinado
            if qd.get("X-Amz-SignedHeaders") != "host": return False
            amz = qd["X-Amz-Date"]; exp = int(qd["X-Amz-Expires"])
            t = time.mktime(time.strptime(amz, "%Y%m%dT%H%M%SZ")) - time.timezone
            if time.time() > t + exp or qd["X-Amz-Credential"].split("/")[0] != AK: return False
            q2 = [(k, v) for k, v in q if k != "X-Amz-Signature"]
            return hmac.compare_digest(sign(self.command, raw, q2, {"host": host}, "host", "UNSIGNED-PAYLOAD", amz), qd["X-Amz-Signature"])
        a = self.headers.get("Authorization", "")
        if not a.startswith("AWS4-HMAC-SHA256 "): return False
        parts = dict(x.strip().split("=", 1) for x in a[len("AWS4-HMAC-SHA256 "):].split(","))
        if parts["Credential"].split("/")[0] != AK: return False
        signed = parts["SignedHeaders"]; hd = {n: self.headers[n] for n in signed.split(";")}
        return hmac.compare_digest(sign(self.command, raw, q, hd, signed, self.headers.get("x-amz-content-sha256", ""), self.headers["x-amz-date"]), parts["Signature"])
    def key(self):
        p = urllib.parse.unquote(urllib.parse.urlsplit(self.path).path)
        return p[len("/" + BUCKET + "/"):] if p.startswith("/" + BUCKET + "/") else None
    def do_PUT(self):
        n = int(self.headers.get("Content-Length", "0")); data = self.rfile.read(n)
        if self.path.startswith("/_orphan/"):   # teste: objeto velho sem mensagem
            OBJ[self.path.split("/")[-1]] = (data, "application/octet-stream", time.time() - 3 * 86400); return self.reply(200)
        if not self.ok_sig(): return self.reply(403, b"<Error><Code>SignatureDoesNotMatch</Code></Error>")
        k = self.key()
        if not k: return self.reply(404)
        qd = dict(urllib.parse.parse_qsl(urllib.parse.urlsplit(self.path).query))
        if "uploadId" in qd:   # uma parte do envio em partes
            up = MP.get(qd["uploadId"])
            if not up or up["key"] != k: return self.reply(404, b"<Error><Code>NoSuchUpload</Code></Error>")
            up["parts"][int(qd["partNumber"])] = data
            return self.reply(200, b"", {"ETag": '"' + hashlib.md5(data).hexdigest() + '"', "Access-Control-Allow-Origin": "*", "Access-Control-Expose-Headers": "ETag"})
        OBJ[k] = (data, self.headers.get("Content-Type", ""), time.time()); self.reply(200)
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0")); data = self.rfile.read(n)
        if not self.ok_sig(): return self.reply(403, b"<Error><Code>SignatureDoesNotMatch</Code></Error>")
        k = self.key(); qd = dict(urllib.parse.parse_qsl(urllib.parse.urlsplit(self.path).query, keep_blank_values=True))
        if "uploads" in qd:
            uid = uuid.uuid4().hex; MP[uid] = {"key": k, "ct": self.headers.get("Content-Type", ""), "parts": {}}
            return self.reply(200, f"<InitiateMultipartUploadResult><Bucket>{BUCKET}</Bucket><Key>{k}</Key><UploadId>{uid}</UploadId></InitiateMultipartUploadResult>".encode(), {"Content-Type": "application/xml"})
        if "uploadId" in qd:
            up = MP.get(qd["uploadId"])
            if not up: return self.reply(404, b"<Error><Code>NoSuchUpload</Code></Error>")
            nums = [int(x) for x in re.findall(rb"<PartNumber>(\d+)</PartNumber>", data)]
            if not nums or any(x not in up["parts"] for x in nums) or nums != sorted(nums): return self.reply(400, b"<Error><Code>InvalidPart</Code></Error>")
            OBJ[k] = (b"".join(up["parts"][x] for x in nums), up["ct"], time.time()); del MP[qd["uploadId"]]
            return self.reply(200, b"<CompleteMultipartUploadResult/>", {"Content-Type": "application/xml"})
        self.reply(400)
    def do_GET(self):
        u = urllib.parse.urlsplit(self.path)
        if u.path == "/_state": return self.reply(200, json.dumps(sorted(OBJ)).encode(), {"Content-Type": "application/json"})
        if u.path == "/_mp": return self.reply(200, json.dumps(len(MP)).encode(), {"Content-Type": "application/json"})
        if not self.ok_sig(): return self.reply(403, b"<Error><Code>SignatureDoesNotMatch</Code></Error>")
        if u.path == "/" + BUCKET:
            items = "".join(f"<Contents><Key>{k}</Key><LastModified>{time.strftime('%Y-%m-%dT%H:%M:%S.000Z', time.gmtime(v[2]))}</LastModified><Size>{len(v[0])}</Size></Contents>" for k, v in sorted(OBJ.items()))
            return self.reply(200, f'<?xml version="1.0"?><ListBucketResult xmlns="http://s3.amazonaws.com/doc/2006-03-01/"><IsTruncated>false</IsTruncated>{items}</ListBucketResult>'.encode(), {"Content-Type": "application/xml"})
        k = self.key()
        qd = dict(urllib.parse.parse_qsl(u.query))
        if "uploadId" in qd and "X-Amz-Signature" not in qd:   # ListParts
            up = MP.get(qd["uploadId"])
            if not up: return self.reply(404, b"<Error><Code>NoSuchUpload</Code></Error>")
            items = "".join(f'<Part><PartNumber>{n}</PartNumber><Size>{len(b)}</Size><ETag>"{hashlib.md5(b).hexdigest()}"</ETag></Part>' for n, b in sorted(up["parts"].items()))
            return self.reply(200, f"<ListPartsResult><IsTruncated>false</IsTruncated>{items}</ListPartsResult>".encode(), {"Content-Type": "application/xml"})
        if k not in OBJ: return self.reply(404, b"<Error><Code>NoSuchKey</Code></Error>")
        hd = {"Content-Type": qd.get("response-content-type", OBJ[k][1] or "application/octet-stream"), "Access-Control-Allow-Origin": "*"}
        if "response-content-disposition" in qd: hd["Content-Disposition"] = qd["response-content-disposition"]
        self.reply(200, OBJ[k][0], hd)
    do_HEAD = do_GET
    def do_DELETE(self):
        if not self.ok_sig(): return self.reply(403)
        qd = dict(urllib.parse.parse_qsl(urllib.parse.urlsplit(self.path).query))
        if "uploadId" in qd: MP.pop(qd["uploadId"], None); return self.reply(204)
        OBJ.pop(self.key() or "", None); self.reply(204)
    def do_OPTIONS(self):   # CORS: o navegador pergunta antes de enviar a parte
        self.reply(200, b"", {"Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "GET, PUT, HEAD", "Access-Control-Allow-Headers": "*"})
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
