import os, sys, tempfile, threading, time, unittest
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
from wingmate import brain, minds
from wingmate.core import *


class Core(unittest.TestCase):
    def test_chat(self):
        self.assertEqual(spoken("<think>hmm</think>\nHalo"), "Halo"); self.assertEqual(spoken("x</think>Halo"), "Halo"); self.assertEqual(spoken("<think>open"), "")
        self.assertEqual(arguments(""), {}); self.assertEqual(arguments('{"steps":"[{\\"do\\":\\"wait\\"}]"}')["steps"], [{"do": "wait"}])
        for bad in ("{oops", "[1]"): self.assertRaises(KError, arguments, bad)
        big, m = "x" * 3000, [{"role": "system", "content": "s"}]
        for i in range(4): m += [{"role": "user", "content": f"q{i}"}, {"role": "assistant", "content": "", "tool_calls": [{"id": str(i)}]}, {"role": "tool", "tool_call_id": str(i), "content": big}]
        n = trimmed([m[0], {"role": "user", "content": "x" * 900}, {"role": "assistant", "content": "y"}, {"role": "user", "content": "tulis"}, {"role": "user", "content": ["z"]}], 300)
        self.assertEqual([x["content"] for x in n[1:]], ["tulis", ["z"]])
        t = trimmed(m, 3600)
        self.assertEqual((t[0]["role"], t[1]["role"], t[-1]["content"]), ("system", "user", big)); self.assertEqual(len(trimmed(m, 10**6)), len(m)); self.assertEqual(m[3]["content"], big)
    def test_risky(self):
        for s in ("Send", "Kirim pesan", "Delete…", "Don’t Save", "Bayar Rp50.000", "_Delete", "Close _without Saving"): self.assertTrue(risky_label(s), s)
        for s in ("Sender name", "Postcode", "Cancel", "Batal", "Search"): self.assertFalse(risky_label(s), s)
    def test_apps(self):
        p = Policy()
        self.assertFalse(p.can_read({"KeePassXC"})); self.assertTrue(p.can_read({"xterm"})); self.assertFalse(p.can_act({"xterm"})); self.assertTrue(p.can_act({"gedit"}))
        self.assertTrue(Policy(allow=["Code"]).can_act({"code"})); self.assertFalse(Policy(allow=["wingmate"]).can_act({"wingmate"}))
    def test_keys(self):
        k = Chord("Cmd+Shift+T"); self.assertEqual((k.key, k.ctrl, k.shift, k.alt), ("t", True, True, False)); self.assertEqual(Chord("ctrl++").key, "+")
        for bad in ("hyper+t", "cmd+nope", "super+r", "alt+f2", "ctrl+alt+t", ""): self.assertRaises(KError, Chord, bad)
        r = Chord("return")
        self.assertTrue(risky_key(r, {"slack"}, [])); self.assertFalse(risky_key(r, {"gedit"}, ["Body"])); self.assertTrue(risky_key(r, {"firefox"}, ["Pay now"])); self.assertTrue(risky_key(Chord("cmd+backspace"), {"nautilus"}, []))
        self.assertTrue(risky_key(Chord("shift+forwarddelete"), {"nautilus"}, []))
    def test_diff(self):
        a = [(1, "a"), (2, "b")]; self.assertEqual(diff_lines(a, a), "(no visible change)"); self.assertEqual(diff_lines(a, [(1, "A"), (3, "c")]), "~ A\n+ c\n- gone: [2]")
    def test_config(self):
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, "c.json"); self.assertTrue(Policy.load(p).can_act({"gedit"}))
            for bad in ("{oops", "[]", '{"confirm":"never"}', '{"blockReading":"x"}'):
                with open(p, "w") as f: f.write(bad)
                self.assertRaises(KError, Policy.load, p)
    def test_routine(self):
        r = Routine("greet", "", "gedit", [{"do": "type", "text": "Hi {{who}}, {{msg}}", "count": 2}])
        self.assertEqual(r.params, ["who", "msg"]); s = r.filled({"who": "{{msg}}", "msg": "ok"})[1][0]; self.assertEqual((s["text"], s["count"]), ("Hi {{msg}}, ok", 2))
        for v in ({"who": "a"}, {"who": "a", "msg": "b", "x": "c"}): self.assertRaises(KError, r.filled, v)
        for n, s in (("a", {"do": "click", "id": 3}), ("../x", {"do": "wait"}), ("a", {"do": "watch", "rules": [{"when": "x", "steps": [{"do": "click", "id": 1}]}]})): self.assertRaises(KError, Routine, n, "", None, [s])
        with tempfile.TemporaryDirectory() as d:
            st = RoutineStore(d); st.save(r, False); self.assertRaises(KError, st.save, r, False); st.save(r, True)
            self.assertEqual(st.load("greet").app, "gedit"); self.assertEqual(st.list(), "greet (who, msg)"); self.assertRaises(KError, st.load, "../greet")
    def test_match(self):
        l = [("Button", "Save"), ("Button", "Save As"), ("Link", "Save As")]
        self.assertEqual([match_label("save", None, l), match_label("save as", None, l), match_label("save as", "Link", l), match_label("open", None, l)], [[0], [1, 2], [2], []])
    def test_watch(self):
        w = Watch({"rules": [{"when": "Ready", "steps": [{"do": "wait"}], "times": 2}]}, ["[1] ready"])
        self.assertEqual(w.fire(["[1] ready"]), []); self.assertEqual(w.fire(["[1] ready", "[2] Ready now"]), [0]); self.assertEqual(w.fire(["[1] ready", "[2] Ready now"]), []); self.assertFalse(w.finished([]))
        self.assertEqual(w.fire([]), []); self.assertEqual(w.fire(["[1] ready"]), [0]); self.assertTrue(w.finished([]))
        w = Watch({"rules": [{"when": "ready", "steps": [{"do": "wait"}]}]}, ["[1] ready"]); self.assertEqual(w.fire([], False), []); self.assertEqual(w.fire(["[1] ready"]), [])
        for bad in ({}, {"rules": [{"when": "a", "steps": [{"do": "watch"}]}]}): self.assertRaises(KError, Watch, bad, [])
    def test_pick(self):
        self.assertEqual(parse_pick("lmstudio/qwen/qwen3-30b"), ("lmstudio", "qwen/qwen3-30b")); self.assertEqual(parse_pick("codex/"), ("codex", "")); self.assertEqual(pick_id(("ollama", "a:1")), "ollama/a:1")
        for bad in ("codex", "nope/x", "", None, 3): self.assertIsNone(parse_pick(bad))
        self.assertEqual(chat_models('{"data":[{"id":"qwen3"},{"id":"nomic-embed-text"},{"id":"bge-m3"},{"id":"a"}]}'), ["a", "qwen3"]); self.assertIsNone(chat_models("<html>")); self.assertIsNone(chat_models("[]"))
        self.assertEqual([agent_name(n) for n in ("codex-mcp-client", "claude-code", "lm_studio", "zed", "")], ["Codex", "Claude", "LM Studio", "zed", "AI"])
    def test_brains(self):
        s = brain.Settings({"brain": "ollama/qwen3", "api": "https://example.invalid/v1", "model": "m", "apiKeyFile": "/k", "vision": True, "language": "en-US"})
        b = brain.make(s, "", None); self.assertEqual((b.s.api, b.s.model, b.s.key_file, b.s.vision), (ADDRESSES["ollama"], "qwen3", None, False)); self.assertEqual((s.api, s.key_file), ("https://example.invalid/v1", "/k"))
        s.choose(("own", "")); b = brain.make(s, "", None); self.assertEqual((s.pick, b.s.key_file), (("own", "m"), "/k"))
        ask = lambda n: minds._permission({"method": "session/request_permission", "params": {"toolCall": {"_meta": {"toolName": n}}, "options": [{"kind": "allow_once", "optionId": "y"}, {"kind": "reject_once", "optionId": "n"}]}})["outcome"]["optionId"]
        self.assertEqual([ask(n) for n in ("mcp__wingmate__act", "mcp_wingmate_look", "run_shell_command", "mcp__other__act", "")], ["y", "y", "n", "n", "n"]); self.assertIsNone(minds._permission({"method": "fs/read_text_file"}))
    def test_late_end(self):
        """The news that a program ended may arrive after the next request was made; it must not end that one."""
        class Fake:
            alive = True
            def quit(self): pass
        class M(minds.Mind):
            title = "T"
            def _open(self): return Fake()
            def _ask(self, t): self._live(); self.jobs.put(lambda: self._finish("failed" if t == "crash" else "done", t))
        for _ in range(10):
            got, two = [], threading.Event(); m = M("", "", lambda k, t: (got.append((k, t)), len(got) == 2 and two.set())); m.ask("crash")
            while m.busy: time.sleep(.001)
            m.busy = True; m.count += 1; m.rpc.ended("gone"); m.jobs.put(lambda: m._begin("next")); two.wait(2); self.assertEqual((got, m.busy), ([("failed", "crash"), ("done", "next")], False)); m.quit()
    def test_save(self):
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, "x", "c.json"); save_config(p, brain="codex/a"); save_config(p, language="id-ID"); self.assertEqual(load_config(p), {"brain": "codex/a", "language": "id-ID"}); save_config(p, brain=None); self.assertEqual(load_config(p), {"language": "id-ID"})
            with open(p, "w") as f: f.write("{oops")
            self.assertRaises(KError, save_config, p, brain="codex/a")
            with open(p) as f: self.assertEqual(f.read(), "{oops")
    def test_activity(self):
        with tempfile.TemporaryDirectory() as d:
            l = ActivityLog(os.path.join(d, "a.log")); self.assertEqual(l.last(5), []); l.add("Codex", "gedit", "typed 5 characters"); self.assertEqual(os.stat(l.path).st_mode & 0o777, 0o600)
            with open(l.path, "a") as f: f.write('{"broken\n[1]\n')
            for i in range(9): l.add("AI", "", f"n{i}", i % 2 == 0)
            self.assertEqual((l.last(99)[0]["what"], len(l.last(99))), ("Typed 5 characters", 10)); l.trim(4); self.assertEqual([a["what"] for a in l.last(99)], ["N5", "N6", "N7", "N8"]); l.clear(); self.assertEqual(l.changed(), 0)
        self.assertNotIn("secret", why_stopped('the user declined: Ketik / Type "secret words" — gedit. Do not', {"do": "type", "text": "secret words"})); self.assertIn("not running", why_stopped("gedit is not running", {"do": "type", "text": "secret"}))
        self.assertNotIn("secret", why_stopped('declined: "secret"', {"do": "watch", "rules": [{"when": "x", "steps": [{"do": "type", "text": "secret"}]}]}))
    def test_loudness(self): self.assertEqual(loudness(b"\0" * 200), 0); self.assertGreater(loudness(b"\xff\x3f" * 100), 0.9)


if __name__ == "__main__": unittest.main()
