"""Wingmate's natural voices. Wingmate starts this program itself: one JSON line in, one JSON line and raw sound out. It never opens the network.

It speaks Indonesian and English with Supertonic 3. The voices are F1 to F5 (women) and M1 to M5 (men).
"""
import json, os, re, sys, time
N = os.environ.get("WINGMATE_VOICE_DIR") or os.path.dirname(os.path.abspath(__file__))
os.environ.update(HF_HUB_OFFLINE="1")
out = os.fdopen(os.dup(1), "wb"); os.dup2(2, 1)  # library messages must not mix with the sound
import numpy as np
from supertonic import TTS

STEPS = int(os.environ.get("WINGMATE_VOICE_STEPS", "8"))
VOICES = [g + n for g in "FM" for n in "12345"]
S = "nol satu dua tiga empat lima enam tujuh delapan sembilan sepuluh sebelas".split()

def words_id(n):
    if n < 12: return S[n]
    if n < 20: return S[n - 10] + " belas"
    for besar, nama, satu in ((10**12, "triliun", 0), (10**9, "miliar", 0), (10**6, "juta", 0), (1000, "ribu", 1), (100, "ratus", 1), (10, "puluh", 0)):
        if n >= besar:
            a, b = divmod(n, besar)
            return ("se" + nama if satu and a == 1 else words_id(a) + " " + nama) + (" " + words_id(b) if b else "")

def read_id(t):
    t = re.sub(r"https?://\S+", "tautan", t); t = re.sub(r"[*_`#\"“”]", "", t)
    t = re.sub(r"\bRp\.?\s*([\d.]+)", r"\1 rupiah", t); t = t.replace("%", " persen").replace("&", " dan ").replace("+", " tambah ").replace("=", " sama dengan ").replace("×", " kali ")
    t = re.sub(r"\b(\d{1,2})[:.](\d{2})\b(?!\.?\d)", lambda m: words_id(int(m[1])) + (" " + words_id(int(m[2])) if int(m[2]) else ""), t)
    t = re.sub(r"\d{1,3}(?:\.\d{3})+(?!\d)", lambda m: m[0].replace(".", ""), t)
    t = re.sub(r"(?<=\d)\.(?=\d)", " titik ", t)
    t = re.sub(r"(\d+),(\d+)", lambda m: words_id(int(m[1])) + " koma " + " ".join(S[int(c)] for c in m[2]), t)
    t = re.sub(r"\d+", lambda m: words_id(int(m[0])) if len(m[0]) < 14 and (m[0] == "0" or m[0][0] != "0") else " ".join(S[int(c)] for c in m[0]), t)
    return re.sub(r"\s+", " ", t).strip()

E1 = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".split()
E10 = "x x twenty thirty forty fifty sixty seventy eighty ninety".split()
def words_en(n):
    if n < 20: return E1[n]
    if n < 100: return E10[n // 10] + ("-" + E1[n % 10] if n % 10 else "")
    for big, name in ((10**12, "trillion"), (10**9, "billion"), (10**6, "million"), (1000, "thousand"), (100, "hundred")):
        if n >= big: return words_en(n // big) + " " + name + (" " + words_en(n % big) if n % big else "")
def read_en(t):
    t = re.sub(r"https?://\S+", "the link", t); t = re.sub(r"[*_`#\"“”]", "", t).replace("’", "'")
    t = re.sub(r"\$\s?([\d,.]*\d)", r"\1 dollars", t); t = t.replace("%", " percent").replace("&", " and ").replace("+", " plus ").replace("=", " equals ").replace("×", " times ")
    t = re.sub(r"\b(\d{1,2}):(\d{2})\b", lambda m: words_en(int(m[1])) + (" " + ("oh " if m[2][0] == "0" else "") + words_en(int(m[2])) if int(m[2]) else " o'clock"), t)
    t = re.sub(r"\d{1,3}(?:,\d{3})+(?!\d)", lambda m: m[0].replace(",", ""), t)
    t = re.sub(r"(\d+)\.(\d+)", lambda m: words_en(int(m[1])) + " point " + " ".join(E1[int(c)] for c in m[2]), t)
    t = re.sub(r"\b(19|20)([1-9]\d)\b", lambda m: words_en(int(m[1])) + " " + words_en(int(m[2])), t)
    t = re.sub(r"\d+", lambda m: words_en(int(m[0])) if len(m[0]) < 14 and (m[0] == "0" or m[0][0] != "0") else " ".join(E1[int(c)] for c in m[0]), t)
    return re.sub(r"\s+", " ", t).strip()

EN = set("the a an is are was were i i'm i'll i've you your it it's this that to of for and with on in at have has done which what do does did not don't can could would there here okay opened open opening found ready".split())
ID = set("yang dan di ke dari saya anda kakak ini itu ada tidak bisa sudah belum mau untuk dengan akan apa oke halo juga atau lalu sedang buka tekan coba silakan maaf baik karena kalau tapi dulu sekarang hasilnya jadi".split())
latest = "id"
def language(t):
    """"id", "en", or None for writing neither voice can read."""
    global latest
    if re.search(r"[^\W\d_a-zA-ZÀ-ÿ]", t): return None
    k = re.findall(r"[a-z']+", t.lower().replace("’", "'")); e, i = sum(x in EN for x in k), sum(x in ID for x in k)
    if e != i: latest = "en" if e > i else "id"
    return latest

READ = {"id": read_id, "en": read_en}
HELLO = {"id": "Halo, saya siap. Mau dibantu apa?", "en": "Hi, I'm ready. What can I do for you?"}
# More threads make it slower: this model is small.
tts = TTS(model_dir=N + "/model", auto_download=False, intra_op_num_threads=2, inter_op_num_threads=1)
styles, cache = {}, {}
def make(t, b=None, voice=None):
    """The sound of one sentence, as 16-bit mono."""
    b = b or language(t)
    if b not in READ: raise ValueError("no voice for this language")
    voice = voice if voice in VOICES else VOICES[0]
    t = re.sub(r"[<>]", " ", READ[b](t))
    unknown = set(tts.model.text_processor.validate_text(t)[1])
    t = "".join(c for c in t if c not in unknown).strip()
    if not re.search(r"\w", t): return b""
    k = (voice, b, t)
    if k in cache: return cache[k]
    if voice not in styles: styles[voice] = tts.get_voice_style(voice)
    np.random.seed(7)  # the same sentence always sounds the same
    x = tts.synthesize(t, voice_style=styles[voice], total_steps=STEPS, lang=b)[0][0]
    if not np.isfinite(x).all(): raise ValueError("broken sound")
    # About as loud as the computer's own voice.
    x = x * min(0.12 / max(float(np.sqrt((x ** 2).mean())), 1e-4), 0.95 / max(float(abs(x).max()), 1e-4))
    if len(cache) > 40: cache.pop(next(iter(cache)))
    cache[k] = (x * 32767).astype("<i2").tobytes()
    return cache[k]

def send(h, b=b""): out.write(json.dumps({**h, "bytes": len(b)}).encode() + b"\n" + b); out.flush()
if __name__ == "__main__":
    if "--try" in sys.argv: sys.exit(0 if all(make(HELLO[b], b) for b in READ) else 1)
    if "--sample" in sys.argv:  # --sample <voice> <language> <file.wav>
        import wave
        v, b, f = sys.argv[sys.argv.index("--sample") + 1:][:3]
        with wave.open(f, "wb") as w: w.setnchannels(1); w.setsampwidth(2); w.setframerate(tts.sample_rate); w.writeframes(make(HELLO[b], b, v))
        sys.exit(0)
    make(HELLO["id"], "id")
    send({"ready": True, "rate": tts.sample_rate})
    import queue, threading
    queue_ = queue.Queue(); cancelled = [0]
    def listen():
        for line in sys.stdin:
            try: d = json.loads(line)
            except ValueError: continue
            if "cancel" in d: cancelled[0] = max(cancelled[0], int(d["cancel"]))
            else: queue_.put(d)
        os._exit(0)  # Wingmate is gone
    threading.Thread(target=listen, daemon=True).start()
    while True:
        d = queue_.get()
        if d.get("id", 0) <= cancelled[0]: continue
        t0 = time.time()
        try: b = make(str(d.get("text", ""))[:600], d.get("language"), d.get("voice")); send({"id": d.get("id"), "seconds": round(time.time() - t0, 2)}, b)
        except Exception as e: send({"id": d.get("id"), "error": str(e)[:200]})
