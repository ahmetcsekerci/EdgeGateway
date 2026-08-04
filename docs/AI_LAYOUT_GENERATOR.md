# EdgeGateway — AI Layout Generator

"Create SCADA with AI" / "Create Dashboard with AI": generates multi-page,
tag-bound operator screens from the live tag topology. DeepSeek when configured,
a deterministic rule-based engine otherwise.

---

## 1. Acceptance results

| # | Criterion | Result |
|---|---|---|
| 1 | Builds | `dotnet build`, `tsc -b`, `npm run build` — 0 errors, lint clean |
| 2 | AI SCADA generation | modal → Launch → **3 pages / 7 widgets**; tank + valve + gauge in left-to-right flow, bound to real NodeIds; canvas hydrated and **Boiler Tank Level live at 924.0 L** |
| 3 | AI Dashboard generation | **2 pages / 10 widgets**: 4 KPI cards (calculated tag first), alarm badge, 4-tag trend, 7-tag status matrix, dial page |
| 4 | Runtime | AI pages render in kiosk runtime with live SignalR telemetry |
| 5 | Restart persistence | 5 AI pages intact after `docker compose restart`, all bindings preserved |

Additional checks: focus modes filter correctly (13/8/6 tags), page targets behave
(`single`=1 page, `auto`=[9,4], `multi`=[5,5,3]), invalid input → 400,
and **zero overlapping widgets / zero out-of-canvas** across generated pages.

---

## 2. How it works

```
tags → TagClassifier → focus filter → ┬→ DeepSeek → AiLayoutValidator ─┐
                                      │                                 ├→ pages → scada_layouts
                                      └────────→ HeuristicGenerator ────┘   (one row per page)
```

`POST /api/ai/generate-scada` · `POST /api/ai/generate-dashboard` · `GET /api/ai/status`

Config: `DeepSeek__ApiKey` (or `DEEPSEEK_API_KEY`), `DeepSeek__BaseUrl`
(default `https://api.deepseek.com`), `DeepSeek__Model` (default `deepseek-chat`).

---

## 3. Security decisions

These mattered more than usual here, because **tag names and descriptions come
from the OPC UA server** — external data — and they flow into an LLM prompt.

**Model output is untrusted.** `AiLayoutValidator` runs on every response:
unknown widget types are dropped, bindings that don't resolve to a real tagId
are dropped (the model cannot invent a tag), colours must match `#rgb`/`#rrggbb`,
geometry is clamped to the canvas and snapped, and overlaps are resolved by
displacement. Worst case for a hostile or broken response is a *sparser* layout,
never invalid persisted state.

**Prompt injection is contained, not prevented.** A malicious tag description
could try to steer the model. Tag data is delimited and labelled as untrusted in
the prompt, newlines/quotes are stripped, and fields are length-capped — but the
real defence is that the output is schema-validated regardless. There is no path
from tag text to code execution or data exfiltration.

**The API key never leaves the server.** It is used only in the `Authorization`
header; `GET /api/ai/status` returns `llmConfigured` and the model name but never
the key. Provider error bodies are echoed to the UI, so they are run through a
redaction pass first — DeepSeek masks the key itself, but another OpenAI-compatible
provider might not.

**No NCalc-style dependency.** As with the expression evaluator, the layout
engine is hand-written so the Native AOT publish stays intact.

---

## 4. Honest notes on quality

**The LLM path is real and reachable.** Testing with a deliberately invalid key
produced a genuine `HTTP 401` from `api.deepseek.com` — so with a valid key the
model path executes for real. It has **not** been exercised with a valid key
(none available here), so the quality of DeepSeek's layouts versus the rule-based
engine is unmeasured. The fallback path is what all the numbers above reflect.

**Rule-based quality depends entirely on tag naming.** This is the most important
practical caveat. With raw simulator names (`ns=3;s=FastUInt1`, no unit) the
classifier has no semantic signal and everything becomes a generic `valueLabel` —
observed directly: the first container run produced one page of 7 value labels.
After renaming tags to plant-realistic names with units (`Boiler Tank Level [L]`,
`Discharge Valve Position [%]`), the same engine produced a proper tank → valve →
gauge process flow. Sites with disciplined tag naming will get good output; sites
with opaque PLC addresses will not, and should either rename tags or configure
DeepSeek, which can infer more from context.

**Unit beats name in classification.** An early version classified
`Motor Power Draw [kW]` as a *pump* because "motor" matched first. Units are far
less ambiguous than names, so strong units (`kW`, `bar`, `°C`, `rpm`) now decide
the role before name keywords. Level units (`L`, `m³`) only imply a tank when the
name also suggests level — `%` alone could be a valve position.

---

## 5. Remaining work

- **The endpoints are unauthenticated**, like the tag-write path. Generation
  replaces existing AI pages, so an unauthenticated caller can wipe and rewrite
  operator screens. Should move under `/api/private/`.
- **No cost/rate control.** Every click is a full LLM call with the whole tag
  list inline; a 500-tag plant produces a very large prompt. Needs a token
  budget, tag cap, and per-user rate limit before exposure to real users.
- **`replaceExisting` deletes by name prefix** (`AI · Page `). A manually renamed
  AI page is orphaned rather than replaced; a generation-id column would be cleaner.
- **No preview-before-apply.** Generation persists immediately. `persist: false`
  exists on the API but the UI does not use it — a "preview then accept" step
  would be safer for screens already in production use.
- **Rule-based engine has no equipment-relationship inference.** It orders by
  role, not by actual process connectivity (which pump feeds which tank), because
  that information is not present in a flat tag list. An LLM can guess it from
  naming conventions; the heuristic deliberately does not pretend to.
